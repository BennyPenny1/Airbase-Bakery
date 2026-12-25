using AirbaseBakery.UI.Controllers;
using System.Security.Claims;
using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Security;
using AirbaseBakery.Core.Services;
using AirbaseBakery.UI.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.UI.Pages.Orders;

[Authorize]
public class ConfirmationModel(
    StoreDbContext db,
    OrderConfirmationService confirmations,
    PickupPlaces places) : PageModel
{
    public Order Order { get; private set; } = null!;
    public string VerificationCode { get; private set; } = string.Empty;
    public string QrSvg { get; private set; } = string.Empty;
    public string? CustomerName { get; private set; }
    public string? CustomerEmail { get; private set; }

    public async Task<IActionResult> OnGetAsync(int id, CancellationToken cancellationToken)
    {
        Order? order = await db.Orders
            .Include(o => o.Items)
            .FirstOrDefaultAsync(o => o.Id == id, cancellationToken);
        if (order is null)
        {
            return NotFound();
        }

        string? userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!string.Equals(order.CustomerId, userId, StringComparison.Ordinal))
        {
            return NotFound(); // the same answer as for an order that doesn't exist
        }

        if (order.PaymentStatus is not (PaymentStatuses.Paid or PaymentStatuses.Refunded))
        {
            return RedirectToPage("/Orders");
        }

        Order = order;
        VerificationCode = await confirmations.EnsureConfirmationCodeAsync(order, cancellationToken);
        string origin = SearchEngineController.Origin(Request);
        QrSvg = await confirmations.RenderQrSvgAsync(order, origin, cancellationToken);

        CustomerName = await db.CustomerProfiles.AsNoTracking()
            .Where(p => p.UserId == order.CustomerId)
            .Select(p => p.FullName)
            .FirstOrDefaultAsync(cancellationToken);
        CustomerEmail = await db.Users.AsNoTracking()
            .Where(u => u.Id == order.CustomerId)
            .Select(u => u.Email)
            .FirstOrDefaultAsync(cancellationToken);
        return Page();
    }

    public async Task<IActionResult> OnGetCalendarAsync(int id, CancellationToken cancellationToken)
    {
        string? userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        Order? order = await db.Orders
            .Include(o => o.Items)
            .FirstOrDefaultAsync(
                o => o.Id == id && o.CustomerId == userId && o.PaymentStatus == PaymentStatuses.Paid,
                cancellationToken);
        if (order is null)
        {
            return NotFound();
        }

        PickupPlace place = await places.FindAsync(order, cancellationToken);
        string code = await confirmations.EnsureConfirmationCodeAsync(order, cancellationToken);
        string ics = CalendarFeed.BuildPickup(order, place, code, DateTimeOffset.UtcNow);
        return File(System.Text.Encoding.UTF8.GetBytes(ics), "text/calendar; charset=utf-8", $"airbase-bakery-pickup-{order.Id}.ics");
    }
}
