using System.Security.Claims;
using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using AirbaseBakery.UI.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.UI.Pages;

/// <summary>Stripe redirects here. The redirect itself never confirms payment; only the verified webhook does.</summary>
public class CheckoutResultModel(CartCookie cart, StoreDbContext db) : PageModel
{
    public bool Cancelled { get; private set; }
    public bool PaymentConfirmed { get; private set; }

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

        Order? order = await db.Orders.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == orderId && x.CustomerId == customerId, cancellationToken);
        if (order is null)
        {
            return NotFound();
        }

        PaymentConfirmed = order.PaymentStatus == PaymentStatuses.Paid;
        if (PaymentConfirmed)
        {
            cart.Clear();
        }

        return Page();
    }
}