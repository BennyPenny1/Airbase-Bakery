using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Services;
using AirbaseBakery.UI.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.UI.Pages.Owner;

public class PickupDatesModel(
    StoreDbContext db,
    StoreCalendar calendar,
    PickupScheduleService schedule,
    OrderNotifications notifications) : PageModel
{
    public DateOnly Today { get; private set; }
    public List<PickupDaySnapshot> Upcoming { get; private set; } = [];
    public List<PickupDaySnapshot> Past { get; private set; } = [];
    public int SubscriberCount { get; private set; }
    public int NextOrderTallyCount { get; private set; }
    public List<(string ProductName, int TotalRolls, int RequesterCount)> DemandSummary { get; private set; } = [];

    public async Task OnGetAsync()
    {
        Today = calendar.Today;
        List<PickupDaySnapshot> all = await schedule.GetAllPickupDaysAsync();
        Upcoming = all.Where(d => d.PickupDay.Date >= Today).OrderBy(d => d.PickupDay.Date).ToList();
        Past = all.Where(d => d.PickupDay.Date < Today).OrderByDescending(d => d.PickupDay.Date).ToList();
        SubscriberCount = await db.PickupSubscribers.CountAsync(s => s.IsSubscribed);

        List<NextOrderRequest> tally = await db.NextOrderRequests.AsNoTracking()
            .Include(r => r.Items)
            .ThenInclude(i => i.Product)
            .Where(r => r.ArchivedAt == null && r.TargetPickupDayId == null)
            .ToListAsync();
        NextOrderTallyCount = tally.Count;
        DemandSummary = tally.SelectMany(r => r.Items)
            .GroupBy(i => i.Product.Name)
            .Select(g => (ProductName: g.Key, TotalRolls: g.Sum(x => x.Quantity), RequesterCount: g.Select(x => x.NextOrderRequestId).Distinct().Count()))
            .OrderByDescending(x => x.TotalRolls)
            .ThenBy(x => x.ProductName)
            .ToList();
    }

    public async Task<IActionResult> OnPostToggleOrdersClosedAsync(int id)
    {
        PickupDay? day = await db.PickupDays.FindAsync(id);
        if (day is null)
        {
            return NotFound();
        }

        day.OrdersClosedManually = !day.OrdersClosedManually;
        await db.SaveChangesAsync();

        if (day.OrdersClosedManually)
        {
            string? plannerPath = Url.Page("/Owner/Planner", new { pickupDayId = day.Id });
            string? plannerUrl = string.IsNullOrWhiteSpace(plannerPath)
                ? null
                : $"{Request.Scheme}://{Request.Host}{plannerPath}";
            bool summarySent = await notifications.SendPickupCutoffSummaryAsync(day.Id, plannerUrl);
            TempData.Success(summarySent
                ? $"Orders stopped for {Format.LongDate(day.Date)} — final bake counts are locked and your summary email has been sent."
                : $"Orders stopped for {Format.LongDate(day.Date)} — final bake counts are ready in the Bake Planner.");
        }
        else
        {
            bool cutoffAlreadyPassed = day.OrderCutoffDate is { } cutoff && calendar.Today > cutoff;
            TempData.Success(cutoffAlreadyPassed
                ? $"Manual stop cleared for {Format.LongDate(day.Date)}. Note: the scheduled cutoff date ({Format.Date(day.OrderCutoffDate!.Value)}) has already passed — edit the pickup date to extend ordering."
                : $"Orders reopened for {Format.LongDate(day.Date)}.");
        }

        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostTogglePublishAsync(int id)
    {
        PickupDay? day = await db.PickupDays.FindAsync(id);
        if (day is null)
        {
            return NotFound();
        }

        day.IsPublished = !day.IsPublished;
        await db.SaveChangesAsync();
        TempData.Success(day.IsPublished
            ? $"{Format.LongDate(day.Date)} is now live in the storefront."
            : $"{Format.LongDate(day.Date)} moved to draft (hidden from storefront).");
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostDeleteAsync(int id)
    {
        PickupDay? day = await db.PickupDays.Include(d => d.Items).FirstOrDefaultAsync(d => d.Id == id);
        if (day is null)
        {
            return NotFound();
        }

        bool hasPaidOrders = await db.Orders.AnyAsync(o =>
            o.PickupDate == day.Date && o.PaymentStatus == PaymentStatuses.Paid);
        if (hasPaidOrders)
        {
            TempData.Error($"Cannot delete {Format.LongDate(day.Date)} because paid orders already exist for that date. Unpublish it instead.");
            return RedirectToPage();
        }

        db.PickupDays.Remove(day);
        await db.SaveChangesAsync();
        TempData.Success($"Deleted pickup date {Format.LongDate(day.Date)}.");
        return RedirectToPage();
    }
}
