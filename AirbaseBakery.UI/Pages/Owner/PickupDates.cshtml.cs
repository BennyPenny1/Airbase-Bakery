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
    public int NextOrderTallyCount { get; private set; }
    public List<(string ProductName, int TotalRolls, int RequesterCount)> DemandSummary { get; private set; } = [];

    /// <summary>The one thing the owner needs to know about a date, and the pill that shows it.</summary>
    public (string Text, string Pill) StatusOf(PickupDaySnapshot day) => day switch
    {
        { PickupDay.IsPublished: false } => ("Hidden", "status-Draft"),
        { PickupDay.OrdersClosedManually: true } => ("You stopped orders", "status-SoldOut"),
        { IsOrderCutoffPassed: true } => ("Orders closed", "status-Collected"),
        { IsSoldOut: true } => ("Sold out", "status-SoldOut"),
        { IsAtOrderCapacity: true } => ("Full", "status-SoldOut"),
        _ => ("Taking orders", "status-Published")
    };

    public async Task OnGetAsync()
    {
        Today = calendar.Today;
        List<PickupDaySnapshot> all = await schedule.GetAllPickupDaysAsync();
        Upcoming = all.Where(d => d.PickupDay.Date >= Today).OrderBy(d => d.PickupDay.Date).ToList();
        Past = all.Where(d => d.PickupDay.Date < Today).OrderByDescending(d => d.PickupDay.Date).ToList();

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
                ? $"Orders stopped for {Format.LongDate(day.Date)}. Your baking list is in your email."
                : $"Orders stopped for {Format.LongDate(day.Date)}. The bake planner has your final list.");
        }
        else
        {
            bool cutoffAlreadyPassed = day.OrderCutoffDate is { } cutoff && calendar.Today > cutoff;
            TempData.Success(cutoffAlreadyPassed
                ? $"The last day to order for {Format.LongDate(day.Date)} was {Format.ShortDate(day.OrderCutoffDate!.Value)}, so it is still closed. Choose Edit, then More options, to give people longer."
                : $"You're taking orders for {Format.LongDate(day.Date)} again.");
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
            ? $"{Format.LongDate(day.Date)} is on the website now."
            : $"{Format.LongDate(day.Date)} is hidden from the website.");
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
            TempData.Error($"{Format.LongDate(day.Date)} has paid orders, so it can't be deleted. You can hide it instead.");
            return RedirectToPage();
        }

        db.PickupDays.Remove(day);
        await db.SaveChangesAsync();
        TempData.Success($"Deleted {Format.LongDate(day.Date)}.");
        return RedirectToPage();
    }
}
