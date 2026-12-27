using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Services;
using AirbaseBakery.UI.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.UI.Pages;

/// <summary>Stripe redirects here. The redirect itself never confirms payment; only the verified webhook does.</summary>
public class CheckoutResultModel(
    CartCookie cart,
    StoreDbContext db,
    OrderConfirmationService confirmations,
    StripePaymentIntents stripe,
    GuestCustomer guest,
    StripeWebhook payments,
    ILogger<CheckoutResultModel> logger) : PageModel
{
    /// <summary>Other pickup dates they haven't checked out yet.</summary>
    public IReadOnlyList<DateOnly> StillInCart { get; private set; } = [];
    public bool PaymentConfirmed { get; private set; }

    /// <summary>"120 crumbs", when this order earned any.</summary>
    public string? Earned { get; private set; }

    /// <summary>The card was refused or the bank check failed, and the rolls are still held.</summary>
    public bool CanRetry { get; private set; }

    /// <summary>The hold ran out before they paid.</summary>
    public bool TimedOut { get; private set; }
    public bool Refunded { get; private set; }
    public bool Processing => !PaymentConfirmed && !CanRetry && !TimedOut && !Refunded;
    public Order Order { get; private set; } = null!;

    /// <summary>This order with what they ordered for the same date before it. Just this order when it's their first.</summary>
    public Order Whole { get; private set; } = null!;
    public bool WasAdded => Whole.Id != Order.Id;
    public string? VerificationCode { get; private set; }

    public async Task<IActionResult> OnGetAsync(
        int? orderId,
        CancellationToken cancellationToken = default)
    {
        if (orderId is null)
        {
            return RedirectToPage("/Orders");
        }

        List<string> ids = guest.Ids;
        if (ids.Count == 0)
        {
            return Challenge();
        }

        Order? order = await db.Orders
            .Include(x => x.Items)
            .SingleOrDefaultAsync(x => x.Id == orderId && ids.Contains(x.CustomerId), cancellationToken);
        if (order is null)
        {
            return NotFound();
        }

        Order = Whole = order;
        PaymentConfirmed = order.PaymentStatus == PaymentStatuses.Paid;
        if (PaymentConfirmed)
        {
            cart.ClearIfCheckedOutAs(order.Id);
            Earned = await Loyalty.EarnedAsync(db, order.Id, cancellationToken);
            StillInCart = cart.Dates;
            List<Order> together = await Handover.WithAsync(db, order, cancellationToken);
            Whole = Handover.Merge(together);
            VerificationCode = await confirmations.EnsureConfirmationCodeAsync(together[0], cancellationToken);
        }
        else if (order.PaymentStatus == PaymentStatuses.Pending)
        {
            await CheckPaymentAsync(order, cancellationToken);
        }
        else
        {
            Refunded = order.PaymentStatus is PaymentStatuses.Refunded or PaymentStatuses.Refunding;
            TimedOut = !Refunded;
        }

        return Page();
    }

    /// <summary>Only decides what to say. The order is still confirmed by the webhook alone.</summary>
    private async Task CheckPaymentAsync(Order order, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(order.StripePaymentIntentId))
        {
            return;
        }

        try
        {
            string status = (await stripe.GetAsync(order.StripePaymentIntentId, cancellationToken)).Status;
            CanRetry = status is "requires_payment_method" or "requires_confirmation" or "requires_action";
            TimedOut = status == "canceled";
            if (status is "succeeded" or "processing")
            {
                cart.ClearIfCheckedOutAs(order.Id); // paid for, so it can't be bought twice while the confirmation is on its way
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not check the payment for order {OrderId}", order.Id);
        }
    }

    /// <param name="ask">Asks Stripe, because its message is taking long.</param>
    public async Task<IActionResult> OnGetStatusAsync(int orderId, bool ask = false, CancellationToken cancellationToken = default)
    {
        List<string> ids = guest.Ids;
        if (ids.Count == 0)
        {
            return Unauthorized();
        }

        string? status = await db.Orders.AsNoTracking()
            .Where(x => x.Id == orderId && ids.Contains(x.CustomerId))
            .Select(x => x.PaymentStatus)
            .SingleOrDefaultAsync(cancellationToken);
        if (status is null)
        {
            return NotFound();
        }

        if (ask && status == PaymentStatuses.Pending)
        {
            await payments.ConfirmMissedPaymentAsync(orderId, cancellationToken);
            status = await db.Orders.Where(x => x.Id == orderId).Select(x => x.PaymentStatus).SingleAsync(cancellationToken);
        }

        return new JsonResult(new { paid = status == PaymentStatuses.Paid, status, });
    }
}