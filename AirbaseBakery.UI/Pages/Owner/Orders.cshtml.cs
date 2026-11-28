using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Services;
using AirbaseBakery.UI.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.UI.Pages.Owner;

public class OrdersModel(StoreDbContext db, OrderNotifications notifications) : PageModel
{
    public const string ToPrepare = "prepare";
    public const string All = "all";

    [BindProperty(SupportsGet = true)] public string Tab { get; set; } = ToPrepare;
    public List<Order> Orders { get; private set; } = [];
    public Dictionary<string, string?> CustomerEmails { get; private set; } = [];

    public async Task OnGetAsync()
    {
        var query = db.Orders.AsNoTracking().Include(x => x.Items).AsQueryable();
        query = Tab == All
            ? query.OrderByDescending(x => x.Id)
            : query.Where(x => x.PaymentStatus == PaymentStatuses.Paid && x.FulfillmentStatus != FulfillmentStatuses.Collected)
                   .OrderBy(x => x.PickupDate).ThenBy(x => x.Id);
        Orders = await query.Take(200).ToListAsync();
        var ids = Orders.Select(x => x.CustomerId).Distinct().ToList();
        CustomerEmails = await db.Users.Where(x => ids.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.Email);
    }

    public async Task<IActionResult> OnPostStatusAsync(int id, string status)
    {
        if (!FulfillmentStatuses.All.Contains(status)) return BadRequest();
        var order = await db.Orders.FirstOrDefaultAsync(x => x.Id == id && x.PaymentStatus == PaymentStatuses.Paid);
        if (order is null) return NotFound();
        order.FulfillmentStatus = status;
        await db.SaveChangesAsync();
        TempData.Success($"Order #{id} marked as {status.ToLowerInvariant()}.");
        return RedirectToPage(new { tab = Tab });
    }

    public async Task<IActionResult> OnPostRetryAsync(int id)
    {
        if (!await db.Orders.AnyAsync(x => x.Id == id && x.PaymentStatus == PaymentStatuses.Paid)) return NotFound();
        await notifications.SendAsync(id);
        var sent = await db.Orders.AnyAsync(x => x.Id == id && x.NotificationSentAt != null);
        if (sent) TempData.Success($"Notification for order #{id} sent."); else TempData.Error($"Notification for order #{id} still couldn't be sent. Check the email settings.");
        return RedirectToPage(new { tab = Tab });
    }
}
