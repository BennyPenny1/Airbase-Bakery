using System.Security.Claims;
using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Options;
using AirbaseBakery.Core.Security;
using AirbaseBakery.Core.Services;
using AirbaseBakery.UI.Controllers;
using AirbaseBakery.UI.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AirbaseBakery.UI.Pages;

/// <summary>
/// Customer-facing private quote review, in-site Stripe Payment Element checkout, and decline flow
/// for an approved Custom Bake or Custom Pickup Date request.
/// </summary>
public class CustomOrderModel(
    StoreDbContext db,
    StoreCalendar calendar,
    StripePaymentIntents stripe,
    IOptions<StripeOptions> stripeOptions,
    OrderConfirmationService confirmations,
    OrderNotifications notifications,
    Conversations conversations,
    TimeProvider clock,
    PickupPlaces places,
    StoreConfigReader store,
    StripeWebhook payments,
    CustomRequestExpiry quotes,
    ILogger<CustomOrderModel> logger) : PageModel
{
    public string Token { get; private set; } = string.Empty;
    public CustomRequest CustomRequest { get; private set; } = null!;
    public Order Order { get; private set; } = null!;
    public Dictionary<int, string?> ImagePaths { get; private set; } = [];

    public string PublishableKey { get; private set; } = string.Empty;
    public string ClientSecret { get; private set; } = string.Empty;
    public string ReturnUrl { get; private set; } = string.Empty;
    public string CustomerEmail { get; private set; } = string.Empty;
    public string? PaymentErrorMessage { get; private set; }

    public string? VerificationCode { get; private set; }
    public string? QrSvg { get; private set; }

    public bool JustPaid { get; private set; }
    public bool PaymentIntentProcessing { get; private set; }

    public bool IsPaid =>
        Order.PaymentStatus == PaymentStatuses.Paid;

    public bool IsRefunded => Order.PaymentStatus is PaymentStatuses.Refunded or PaymentStatuses.Refunding;

    public bool IsDeclinedByOwner => CustomRequest.Status == CustomRequestStatuses.Declined;

    public bool IsExpired => CustomRequest.Status == CustomRequestStatuses.Expired;

    public bool IsCancelled =>
        !IsPaid &&
        (CustomRequest.Status is CustomRequestStatuses.RejectedByCustomer or CustomRequestStatuses.Expired ||
         Order.PaymentStatus is PaymentStatuses.Expired || IsRefunded);

    public bool IsAwaitingPayment =>
        !IsPaid &&
        !IsDeclinedByOwner &&
        !IsCancelled &&
        CustomRequest.Status == CustomRequestStatuses.Quoted &&
        Order.PaymentStatus == PaymentStatuses.Pending;

    public bool IsProcessingPayment => 
        IsAwaitingPayment && (PaymentIntentProcessing || (JustPaid && string.IsNullOrEmpty(ClientSecret)));

    public bool CanPayNow =>
        IsAwaitingPayment &&
        !IsProcessingPayment &&
        string.IsNullOrWhiteSpace(PaymentErrorMessage) &&
        !string.IsNullOrWhiteSpace(ClientSecret);

    public async Task<IActionResult> OnGetAsync(
        string token,
        int? paid = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return NotFound();
        }

        await quotes.ExpirePastDueQuotesAsync(cancellationToken);

        CustomRequest? req = await db.CustomRequests
            .Include(r => r.Order)
            .ThenInclude(o => o!.Items)
            .FirstOrDefaultAsync(r => r.QuoteToken == token, cancellationToken);
        if (req?.Order is null)
        {
            return NotFound();
        }

        Token = token;
        CustomRequest = req;
        Order = req.Order;
        JustPaid = paid == 1;

        await TryLinkSignedInCustomerAsync(req, req.Order, cancellationToken);

        var productIds = Order.Items
            .Where(i => i.ProductId.HasValue)
            .Select(i => i.ProductId!.Value)
            .Distinct()
            .ToList();
        if (productIds.Count > 0)
        {
            ImagePaths = await db.Products.AsNoTracking()
                .Where(p => productIds.Contains(p.Id))
                .ToDictionaryAsync(p => p.Id, p => p.ImagePath, cancellationToken);
        }

        if (Order.PaymentStatus == PaymentStatuses.Paid)
        {
            VerificationCode = await confirmations.EnsureConfirmationCodeAsync(Order, cancellationToken);
            QrSvg = await confirmations.RenderQrSvgAsync(Order, SearchEngineController.Origin(Request), cancellationToken);
        }

        if (!IsAwaitingPayment)
        {
            return Page();
        }

        await MarkSeenAsync(token, cancellationToken);
        if (req.PaymentCutoffDate < calendar.Today)
        {
            PaymentErrorMessage = "The payment cutoff for this quote has passed. If you already paid, your confirmation will arrive shortly.";
            return Page();
        }

        await LoadStripePaymentIntentAsync(token, cancellationToken);
        return Page();
    }

    /// <summary>Closes the card that says it is approved, for this price and on every device.</summary>
    public async Task<IActionResult> OnPostSeenAsync(string token, string? returnUrl, CancellationToken cancellationToken = default) =>
        await MarkSeenAsync(token, cancellationToken) ? LocalRedirect(Url.IsLocalUrl(returnUrl) ? returnUrl : "~/") : NotFound();

    /// <returns>Whether it is this customer's. Someone else with the link, or the owner looking, doesn't count as them having seen it.</returns>
    private async Task<bool> MarkSeenAsync(string token, CancellationToken cancellationToken) =>
        !User.IsInRole(Roles.Owner) && User.FindFirstValue(ClaimTypes.NameIdentifier) is { } userId &&
        await db.CustomRequests.Where(r => r.QuoteToken == token && r.CustomerId == userId)
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.SeenQuoteToken, token), cancellationToken) > 0;

    /// <param name="ask">Asks Stripe, because its message is taking long.</param>
    public async Task<IActionResult> OnGetStatusAsync(string token, bool ask = false, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return NotFound();
        }

        if (ask && await db.CustomRequests.Where(r => r.QuoteToken == token).Select(r => r.OrderId).FirstOrDefaultAsync(cancellationToken) is { } orderId)
        {
            await payments.ConfirmMissedPaymentAsync(orderId, cancellationToken);
        }

        var row = await db.CustomRequests.AsNoTracking()
            .Where(r => r.QuoteToken == token && r.Order != null)
            .Select(r => new { RequestStatus = r.Status, PaymentStatus = r.Order!.PaymentStatus })
            .FirstOrDefaultAsync(cancellationToken);
        if (row is null)
        {
            return NotFound();
        }

        bool paid = row.PaymentStatus == PaymentStatuses.Paid;
        return new JsonResult(new { paid, status = row.PaymentStatus, requestStatus = row.RequestStatus });
    }

    public async Task<IActionResult> OnPostDeclineQuoteAsync(string token, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return NotFound();
        }

        await quotes.ExpirePastDueQuotesAsync(cancellationToken);

        CustomRequest? req = await db.CustomRequests.AsNoTracking()
            .Include(r => r.Order)
            .FirstOrDefaultAsync(r => r.QuoteToken == token, cancellationToken);
        if (req?.Order is null)
        {
            return NotFound();
        }

        if (req.Status != CustomRequestStatuses.Quoted || req.Order.PaymentStatus != PaymentStatuses.Pending)
        {
            TempData.Error("This quote can no longer be declined.");
            return RedirectToPage("/CustomOrder", new { token });
        }

        if (!await quotes.CancelUnpaidAsync(req, CustomRequestStatuses.RejectedByCustomer, CancellationToken.None)) // from here on it is finished, even if they leave
        {
            TempData.Error("A payment for this order is already going through, so it can't be declined here. Please message me for help.");
            return RedirectToPage("/CustomOrder", new { token });
        }

        DateTimeOffset now = clock.GetUtcNow();
        await db.CustomRequests.Where(r => r.Id == req.Id).ExecuteUpdateAsync(s => s.SetProperty(r => r.CustomerRespondedAt, now), CancellationToken.None);

        await notifications.TellOwnerAsync(
            OwnerNotices.CustomLost,
            new OwnerNews(
                $"{req.Name} said no to the price",
                $"{req.Name} ({req.Email}) turned down the price for {Format.WeekdayAndDay(req.Order.PickupDate)}. There's nothing to bake.",
                "/Owner/CustomRequests",
                "Open your requests"),
            CancellationToken.None);

        return RedirectToPage("/CustomOrder", new { token });
    }

    /// <summary>The pickup as a calendar entry, once it is paid.</summary>
    public async Task<IActionResult> OnGetCalendarAsync(string token, bool google = false, CancellationToken cancellationToken = default)
    {
        Order? order = await db.Orders.AsNoTracking().Include(o => o.Items)
            .FirstOrDefaultAsync(
                o => o.PaymentStatus == PaymentStatuses.Paid && db.CustomRequests.Any(r => r.OrderId == o.Id && r.QuoteToken == token),
                cancellationToken);
        if (order is null)
        {
            return NotFound();
        }

        PickupPlace place = await places.FindAsync(order, cancellationToken);
        string orderUrl = Url.EmailedLink("/CustomOrder", new { token }, stripeOptions.Value);
        if (google)
        {
            return Redirect(CalendarFeed.GooglePickupUrl(order, place, orderUrl, (await store.GetAsync()).TimeZoneId));
        }

        string ics = CalendarFeed.BuildPickup(order, place, orderUrl, clock.GetUtcNow());
        return File(System.Text.Encoding.UTF8.GetBytes(ics), "text/calendar; charset=utf-8", $"airbase-bakery-pickup-{order.Id}.ics");
    }

    /// <summary>Opens the conversation about this order. The link itself is what lets a guest in.</summary>
    public async Task<IActionResult> OnPostAskAsync(string token, CancellationToken cancellationToken = default)
    {
        int? requestId = await db.CustomRequests.Where(r => r.QuoteToken == token).Select(r => (int?)r.Id).FirstOrDefaultAsync(cancellationToken);
        return requestId is { } id && await conversations.AboutRequestAsync(id, cancellationToken) is { } conversation
            ? RedirectToPage("/Messages/Thread", new { token = conversation.Token })
            : NotFound();
    }

    private async Task TryLinkSignedInCustomerAsync(
        CustomRequest req,
        Order order,
        CancellationToken cancellationToken)
    {
        if (User.Identity?.IsAuthenticated != true)
        {
            return;
        }

        string? signedInUserId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(signedInUserId))
        {
            return;
        }

        // The link may have been forwarded, or the owner may be looking: only the address it was sent to gets the order.
        string? signedInEmail = User.Email();
        if (!string.Equals(signedInEmail?.Trim(), req.Email.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        await GuestOrders.JoinAsync(db, order, req, signedInUserId, clock.GetUtcNow(), cancellationToken);
    }

    private async Task LoadStripePaymentIntentAsync(string token, CancellationToken cancellationToken)
    {
        StripeOptions options = stripeOptions.Value;
        if (!options.IsConfigured)
        {
            logger.LogWarning("Stripe checkout unavailable for custom order {OrderId}", Order.Id);
            PaymentErrorMessage = "Secure online payment is temporarily unavailable. Please contact Airbase Bakery to complete your payment.";
            return;
        }

        PublishableKey = options.PublishableKey!;
        CustomerEmail = User.FindFirstValue(ClaimTypes.Email) ?? CustomRequest.Email;
        string origin = SearchEngineController.Origin(Request, options);
        ReturnUrl = $"{origin}{CustomRequest.PayPath(token)}?paid=1";

        try
        {
            Stripe.PaymentIntent paymentIntent;
            if (string.IsNullOrWhiteSpace(Order.StripePaymentIntentId))
            {
                paymentIntent = await stripe.CreateAsync(Order, cancellationToken);
                // The bakery may have changed the price while Stripe was answering. Then this payment must not be possible.
                int saved = await db.Orders.Where(o => o.Id == Order.Id && o.PaymentStatus == PaymentStatuses.Pending)
                    .ExecuteUpdateAsync(s => s.SetProperty(o => o.StripePaymentIntentId, paymentIntent.Id), cancellationToken);
                Order.StripePaymentIntentId = paymentIntent.Id;
                if (saved == 0)
                {
                    await stripe.TryCancelAsync(Order, cancellationToken);
                    PaymentErrorMessage = "The price was just changed. I'll email you a new link in a moment.";
                    return;
                }
            }
            else
            {
                paymentIntent = await stripe.GetAsync(Order.StripePaymentIntentId, cancellationToken);
            }

            if (paymentIntent.Status is "succeeded" or "processing")
            {
                PaymentIntentProcessing = true;
                return;
            }

            if (paymentIntent.Status == "canceled" || string.IsNullOrWhiteSpace(paymentIntent.ClientSecret))
            {
                PaymentErrorMessage = "This payment session is no longer active. Please reach out to Airbase Bakery for assistance.";
                return;
            }

            ClientSecret = paymentIntent.ClientSecret;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Could not create or load payment intent for custom order {OrderId}", Order.Id);
            PaymentErrorMessage = "Secure payment is temporarily unavailable. Please try again shortly or contact Airbase Bakery.";
        }
    }
}
