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
    OrderConfirmationService confirmations) : PageModel
{
    public bool Cancelled { get; private set; }
    public bool PaymentConfirmed { get; private set; }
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

        return Page();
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