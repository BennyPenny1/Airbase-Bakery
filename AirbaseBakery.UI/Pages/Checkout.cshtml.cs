using System.Security.Claims;
using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Options;
using AirbaseBakery.Core.Services;
using AirbaseBakery.UI.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AirbaseBakery.UI.Pages;

public class CheckoutModel(
    StoreDbContext db,
    StripePaymentIntents stripe,
    IOptions<StripeOptions> stripeOptions,
    GuestCustomer guest,
    CheckoutHolds holds,
    ILogger<CheckoutModel> logger) : PageModel
{
    public Order Order { get; private set; } = null!;
    public Dictionary<int, string?> ImagePaths { get; private set; } = [];
    public string PublishableKey { get; private set; } = string.Empty;
    public string ClientSecret { get; private set; } = string.Empty;
    public string ReturnUrl { get; private set; } = string.Empty;
    public string CustomerEmail { get; private set; } = string.Empty;
    public string? ErrorMessage { get; private set; }

    public async Task<IActionResult> OnGetAsync(int orderId, CancellationToken cancellationToken)
    {
        List<string> ids = guest.Ids;
        if (ids.Count == 0)
        {
            return Challenge();
        }

        Order? order = await db.Orders.AsNoTracking()
            .Include(x => x.Items)
            .SingleOrDefaultAsync(x => x.Id == orderId && ids.Contains(x.CustomerId), cancellationToken);
        if (order is null)
        {
            return NotFound();
        }

        if (order.PaymentStatus != PaymentStatuses.Pending)
        {
            return RedirectToPage("/CheckoutResult", new { orderId, });
        }

        if (!order.IsCustomOrder && holds.HasRunOut(order))
        {
            await holds.ReleaseAbandonedAsync(cancellationToken);
            return RedirectToPage("/CheckoutResult", new { orderId, });
        }

        Order = order;
        CustomerEmail = order.GuestEmail ?? User.FindFirstValue(ClaimTypes.Email) ?? User.Identity?.Name ?? string.Empty;
        var productIds = order.Items.Where(x => x.ProductId.HasValue).Select(x => x.ProductId!.Value).ToList();
        ImagePaths = await db.Products.AsNoTracking()
            .Where(x => productIds.Contains(x.Id))
            .ToDictionaryAsync(x => x.Id, x => x.ImagePath, cancellationToken);

        StripeOptions options = stripeOptions.Value;
        if (!options.IsConfigured)
        {
            logger.LogWarning(
                "Stripe checkout unavailable for order {OrderId}: SecretKeyPresent={HasSecret}, PublishableKeyPresent={HasPublishable}, WebhookSecretPresent={HasWebhook}, PublicOrigin={PublicOrigin}",
                order.Id,
                !string.IsNullOrWhiteSpace(options.SecretKey),
                !string.IsNullOrWhiteSpace(options.PublishableKey),
                !string.IsNullOrWhiteSpace(options.WebhookSecret),
                options.PublicOrigin);
            ErrorMessage = "Secure payment is temporarily unavailable. Please try again later.";
            return Page();
        }

        PublishableKey = options.PublishableKey!;
        ReturnUrl = options.PublicOrigin!.TrimEnd('/') + "/CheckoutResult?orderId=" + orderId;

        if (string.IsNullOrWhiteSpace(order.StripePaymentIntentId))
        {
            ErrorMessage = "The secure payment could not be loaded. Please return to your cart and try again.";
            return Page();
        }

        try
        {
            Stripe.PaymentIntent paymentIntent = await stripe.GetAsync(order.StripePaymentIntentId, cancellationToken);
            if (paymentIntent.Status is "succeeded" or "processing")
            {
                return RedirectToPage("/CheckoutResult", new { orderId, });
            }

            if (paymentIntent.Status == "canceled" || string.IsNullOrWhiteSpace(paymentIntent.ClientSecret))
            {
                ErrorMessage = "This payment is no longer available. Please return to your cart to start again.";
                return Page();
            }

            ClientSecret = paymentIntent.ClientSecret;
            return Page();
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Could not load payment intent for pickup order {OrderId}", order.Id);
            ErrorMessage = "Secure payment is temporarily unavailable. Please try again later.";
            return Page();
        }
    }
}