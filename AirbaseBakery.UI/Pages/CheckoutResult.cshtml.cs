using System.Security.Claims;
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
    SiteCopyReader siteCopyReader,
    OrderConfirmationService confirmations,
    StripePaymentIntents stripe,
    ILogger<CheckoutResultModel> logger) : PageModel
{
    public bool Cancelled { get; private set; }
    public bool PaymentConfirmed { get; private set; }

    /// <summary>The card was refused or the bank check failed, and the rolls are still held.</summary>
    public bool CanRetry { get; private set; }

    /// <summary>The hold ran out before they paid.</summary>
    public bool TimedOut { get; private set; }
    public bool Refunded { get; private set; }
    public bool Processing => !Cancelled && !PaymentConfirmed && !CanRetry && !TimedOut && !Refunded && Order is not null;
    public Order? Order { get; private set; }
    public string? VerificationCode { get; private set; }
    public string? PickupInstructions { get; private set; }

    public async Task<IActionResult> OnGetAsync(
        int? orderId,
        bool cancelled = false,
        CancellationToken cancellationToken = default)
    {
        Cancelled = cancelled;
        if (orderId is null)
        {
            if (!cancelled)
            {
                cart.Clear();
            }

            return Page();
        }

        string? customerId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(customerId))
        {
            return Challenge();
        }

        Order? order = await db.Orders
            .Include(x => x.Items)
            .SingleOrDefaultAsync(x => x.Id == orderId && x.CustomerId == customerId, cancellationToken);
        if (order is null)
        {
            return NotFound();
        }

        Order = order;
        PaymentConfirmed = order.PaymentStatus == PaymentStatuses.Paid;
        if (PaymentConfirmed)
        {
            cart.Clear();
            VerificationCode = await confirmations.EnsureConfirmationCodeAsync(order, cancellationToken);
            PickupInstructions = (await siteCopyReader.GetAsync()).PickupInstructions;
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
                cart.Clear(); // paid for, so it can't be bought twice while the confirmation is on its way
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not check the payment for order {OrderId}", order.Id);
        }
    }

    public async Task<IActionResult> OnGetStatusAsync(int orderId, CancellationToken cancellationToken = default)
    {
        string? customerId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(customerId))
        {
            return Unauthorized();
        }

        string? status = await db.Orders.AsNoTracking()
            .Where(x => x.Id == orderId && x.CustomerId == customerId)
            .Select(x => x.PaymentStatus)
            .SingleOrDefaultAsync(cancellationToken);
        if (status is null)
        {
            return NotFound();
        }

        return new JsonResult(new { paid = status == PaymentStatuses.Paid, status, });
    }
}