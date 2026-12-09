using System.ComponentModel.DataAnnotations;
using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Services;
using AirbaseBakery.UI.Controllers;
using AirbaseBakery.UI.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.UI.Pages.Owner;

public class CalendarModel(StoreDbContext db, StoreCalendar calendar) : PageModel
{
    private const int MaxRangeDays = 120;

    [BindProperty]
    [Range(0, 365, ErrorMessage = "Notice must be between 0 and 365 days.")]
    public int NoticeDays { get; set; }

    [BindProperty]
    [Range(0, 500, ErrorMessage = "Daily order limit must be between 0 (unlimited) and 500.")]
    public int? MaxOrdersPerDay { get; set; }

    [BindProperty]
    public bool OrdersPaused { get; set; }

    [BindProperty]
    [StringLength(400, ErrorMessage = "Pause message must be 400 characters or fewer.")]
    public string? OrdersPausedMessage { get; set; }

    [BindProperty]
    public DateOnly? From { get; set; }

    [BindProperty]
    public DateOnly? To { get; set; }

    public List<BlockedDate> BlockedDates { get; private set; } = [];
    public DateOnly Today { get; private set; }
    public string FeedUrl { get; private set; } = string.Empty;

    public async Task OnGetAsync()
    {
        NoticeDays = await calendar.GetNoticeDaysAsync();
        MaxOrdersPerDay = await calendar.GetMaxOrdersPerDayAsync();
        (OrdersPaused, OrdersPausedMessage) = await calendar.GetOrderPauseAsync();
        await LoadAsync();
    }

    /// <summary>FullCalendar event source: closed days (background) and paid pickups, for the visible range.</summary>
    public async Task<IActionResult> OnGetEventsAsync(DateTimeOffset start, DateTimeOffset end)
    {
        DateOnly from = DateOnly.FromDateTime(start.Date), to = DateOnly.FromDateTime(end.Date);
        if (to.DayNumber - from.DayNumber > 62)
        {
            to = from.AddDays(62);
        }

        var closed =
            (await db.BlockedDates.AsNoTracking()
                .Where(d => d.Date >= from && d.Date < to)
                .Select(d => d.Date)
                .ToListAsync()).Select(d => new
            {
                id = "closed-" + Format.Iso(d), title = "Closed", start = Format.Iso(d), allDay = true,
                display = "background", classNames = new[] { "closed-day", }
            });

        int? maxOrders = await calendar.GetMaxOrdersPerDayAsync();
        var pickups = (await db.Orders.AsNoTracking()
            .Where(o => o.PaymentStatus == PaymentStatuses.Paid && o.PickupDate >= from && o.PickupDate < to)
            .GroupBy(o => o.PickupDate)
            .Select(g => new { Date = g.Key, Count = g.Count(), })
            .ToListAsync()).Select(p => new
        {
            id = "pickups-" + Format.Iso(p.Date),
            title = maxOrders is > 0
                ? $"{p.Count}/{maxOrders.Value} pickup{(maxOrders.Value == 1 ? string.Empty : "s")}{(p.Count >= maxOrders.Value ? " (full)" : string.Empty)}"
                : p.Count == 1 ? "1 pickup" : $"{p.Count} pickups",
            start = Format.Iso(p.Date), allDay = true, classNames = new[] { "pickup", },
            url = Url.Page("/Owner/Orders", new { pickupDate = Format.Iso(p.Date), })
        });

        return new JsonResult(new { closed, pickups, });
    }

    /// <summary>Calendar click: closes an open day, reopens a closed one.</summary>
    public async Task<IActionResult> OnPostToggleDayAsync(DateOnly date)
    {
        if (date < calendar.Today)
        {
            return BadRequest(new { error = "You can't change days in the past.", });
        }

        BlockedDate? existing = await db.BlockedDates.FirstOrDefaultAsync(d => d.Date == date);
        if (existing is null)
        {
            db.BlockedDates.Add(new BlockedDate { Date = date, });
        }
        else
        {
            db.BlockedDates.Remove(existing);
        }

        await db.SaveChangesAsync();
        return new JsonResult(
            new
            {
                date = Format.Iso(date), closed = existing is null,
                message = existing is null
                    ? $"{Format.LongDate(date)} is closed."
                    : $"{Format.LongDate(date)} is open again."
            });
    }

    /// <summary>Calendar drag-select: closes every day in the range (end inclusive).</summary>
    public async Task<IActionResult> OnPostCloseRangeAsync(DateOnly from, DateOnly to)
    {
        string? error = Validate(from, to);
        if (error is not null)
        {
            return BadRequest(new { error, });
        }

        int count = await CloseAsync(from, to);
        return new JsonResult(new { message = $"{count} day{(count == 1 ? string.Empty : "s")} closed.", });
    }

    public async Task<IActionResult> OnPostRegenerateFeedAsync()
    {
        await calendar.GetOrCreateFeedTokenAsync(true);
        TempData.Success(
            "New calendar link created. The old link no longer works, so update the subscription in your calendar app.");
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostNoticeAsync()
    {
        ModelState.Remove(nameof(From));
        ModelState.Remove(nameof(To));
        ModelState.Remove(nameof(MaxOrdersPerDay));
        ModelState.Remove(nameof(OrdersPaused));
        ModelState.Remove(nameof(OrdersPausedMessage));
        if (!ModelState.IsValid)
        {
            await LoadAsync();
            return Page();
        }

        await calendar.SetNoticeDaysAsync(NoticeDays);
        TempData.Success($"Customers now need to order at least {NoticeDays} days ahead.");
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostDailyLimitAsync()
    {
        ModelState.Remove(nameof(From));
        ModelState.Remove(nameof(To));
        ModelState.Remove(nameof(NoticeDays));
        ModelState.Remove(nameof(OrdersPaused));
        ModelState.Remove(nameof(OrdersPausedMessage));
        if (!ModelState.IsValid)
        {
            NoticeDays = await calendar.GetNoticeDaysAsync();
            (OrdersPaused, OrdersPausedMessage) = await calendar.GetOrderPauseAsync();
            await LoadAsync();
            return Page();
        }

        await calendar.SetMaxOrdersPerDayAsync(MaxOrdersPerDay);
        TempData.Success(
            MaxOrdersPerDay is > 0
                ? $"Daily pickup limit set to {MaxOrdersPerDay} order{(MaxOrdersPerDay == 1 ? string.Empty : "s")} per day."
                : "Daily pickup limit removed (unlimited orders per day).");
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostPauseAsync()
    {
        ModelState.Remove(nameof(From));
        ModelState.Remove(nameof(To));
        ModelState.Remove(nameof(NoticeDays));
        ModelState.Remove(nameof(MaxOrdersPerDay));
        if (!ModelState.IsValid)
        {
            NoticeDays = await calendar.GetNoticeDaysAsync();
            MaxOrdersPerDay = await calendar.GetMaxOrdersPerDayAsync();
            await LoadAsync();
            return Page();
        }

        await calendar.SetOrderPauseAsync(OrdersPaused, OrdersPausedMessage);
        TempData.Success(OrdersPaused ? "Online ordering is now paused." : "Online ordering is open again.");
        return RedirectToPage();
    }

    /// <summary>Form fallback for closing a range without JavaScript.</summary>
    public async Task<IActionResult> OnPostBlockAsync()
    {
        ModelState.Remove(nameof(NoticeDays));
        ModelState.Remove(nameof(MaxOrdersPerDay));
        ModelState.Remove(nameof(OrdersPaused));
        ModelState.Remove(nameof(OrdersPausedMessage));
        DateOnly? to = To ?? From;
        if (From is null)
        {
            ModelState.AddModelError(nameof(From), "Choose a date.");
        }
        else if (Validate(From.Value, to!.Value) is { } error)
        {
            ModelState.AddModelError(nameof(To), error);
        }

        if (!ModelState.IsValid)
        {
            NoticeDays = await calendar.GetNoticeDaysAsync();
            await LoadAsync();
            return Page();
        }

        int count = await CloseAsync(From!.Value, to!.Value);
        TempData.Success(
            count == 1 && From == to
                ? $"{Format.LongDate(From.Value)} is now closed for pickups."
                : $"{count} days closed for pickups.");
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostReopenAsync(int id)
    {
        BlockedDate? date = await db.BlockedDates.FindAsync(id);
        if (date is null)
        {
            return NotFound();
        }

        db.BlockedDates.Remove(date);
        await db.SaveChangesAsync();
        TempData.Success($"{Format.LongDate(date.Date)} is open for pickups again.");
        return RedirectToPage();
    }

    private string? Validate(DateOnly from, DateOnly to)
    {
        if (to < from)
        {
            return "The end date must be on or after the start date.";
        }

        if (from < calendar.Today)
        {
            return "You can't close days in the past.";
        }

        if (to.DayNumber - from.DayNumber >= MaxRangeDays)
        {
            return $"Close at most {MaxRangeDays} days at a time.";
        }

        return null;
    }

    private async Task<int> CloseAsync(DateOnly from, DateOnly to)
    {
        var days = Enumerable.Range(0, to.DayNumber - from.DayNumber + 1).Select(i => from.AddDays(i)).ToList();
        List<DateOnly> existing =
            await db.BlockedDates.Where(d => days.Contains(d.Date)).Select(d => d.Date).ToListAsync();
        db.BlockedDates.AddRange(days.Except(existing).Select(d => new BlockedDate { Date = d, }));
        await db.SaveChangesAsync();
        return days.Count;
    }

    private async Task LoadAsync()
    {
        Today = calendar.Today;
        BlockedDates = await db.BlockedDates.AsNoTracking()
            .Where(d => d.Date >= Today)
            .OrderBy(d => d.Date)
            .ToListAsync();
        FeedUrl = CalendarFeedController.FeedUrl(Request, await calendar.GetOrCreateFeedTokenAsync());
    }
}