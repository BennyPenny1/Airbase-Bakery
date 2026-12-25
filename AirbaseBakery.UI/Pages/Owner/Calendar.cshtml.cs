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

    /// <summary>Sent once the owner has seen that the days have paid orders on them.</summary>
    [BindProperty]
    public bool KeepOrders { get; set; }

    public int PaidOnThoseDays { get; private set; }

    /// <summary>Upcoming days off, with days in a row shown as one line.</summary>
    public List<DaysOffRange> TimeOff { get; private set; } = [];

    public sealed record DaysOffRange(DateOnly First, DateOnly Last, List<int> Ids)
    {
        public string Label => First == Last ? Format.ShortDate(First) : $"{Format.ShortDate(First)} – {Format.ShortDate(Last)}";
    }
    public DateOnly Today { get; private set; }
    public string FeedUrl { get; private set; } = string.Empty;

    public async Task OnGetAsync()
    {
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
                id = "closed-" + Format.Iso(d), title = "Off", start = Format.Iso(d), allDay = true,
                display = "background"
            });

        int? maxOrders = await calendar.GetMaxOrdersPerDayAsync();
        // Custom orders don't use up the day's limit in the shop.
        Dictionary<DateOnly, int> counted = await db.Orders.AsNoTracking()
            .Where(o => o.PaymentStatus == PaymentStatuses.Paid && !o.IsCustomOrder && o.PickupDate >= from && o.PickupDate < to)
            .GroupBy(o => o.PickupDate)
            .ToDictionaryAsync(g => g.Key, g => g.Count());
        Dictionary<DateOnly, int> orders = await db.Orders.AsNoTracking()
            .Where(o => o.PaymentStatus == PaymentStatuses.Paid && o.PickupDate >= from && o.PickupDate < to)
            .GroupBy(o => o.PickupDate)
            .ToDictionaryAsync(g => g.Key, g => g.Count());
        Dictionary<DateOnly, int> dates = await db.PickupDays.AsNoTracking()
            .Where(d => d.Date >= from && d.Date < to)
            .ToDictionaryAsync(d => d.Date, d => d.Id);
        var pickups = orders.Keys.Union(dates.Keys).Order().Select(day =>
        {
            int count = orders.GetValueOrDefault(day);
            string label = count == 1 ? "1 order" : $"{count} orders";
            return new
            {
                id = "pickups-" + Format.Iso(day),
                title = maxOrders is > 0 and var most && counted.GetValueOrDefault(day) >= most ? label + " (full)" : label,
                start = Format.Iso(day),
                allDay = true,
                url = Url.Page("/Owner/Orders", new { pickupDate = Format.Iso(day) }),
                orders = count,
                callOffUrl = day >= calendar.Today ? Url.Page("/Owner/PickupDates", new { callOff = Format.Iso(day) }) : null,
                editUrl = dates.TryGetValue(day, out int id) ? Url.Page("/Owner/PickupDateWizard", new { id }) : null
            };
        });

        return new JsonResult(new { closed, pickups, });
    }

    /// <summary>Calendar click: closes an open day, reopens a closed one.</summary>
    public async Task<IActionResult> OnPostToggleDayAsync(DateOnly date, bool? closed = null)
    {
        if (date < calendar.Today)
        {
            return BadRequest(new { error = "You can't change days in the past.", });
        }

        BlockedDate? existing = await db.BlockedDates.FirstOrDefaultAsync(d => d.Date == date);
        bool close = closed ?? existing is null;
        if (close && existing is null)
        {
            db.BlockedDates.Add(new BlockedDate { Date = date, });
        }
        else if (!close && existing is not null)
        {
            db.BlockedDates.Remove(existing);
        }

        await db.SaveChangesAsync();
        return new JsonResult(
            new
            {
                date = Format.Iso(date), closed = close,
                message = close
                    ? $"{Format.LongDate(date)} is off. Nobody can pick up that day."
                    : $"{Format.LongDate(date)} is a working day again."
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
        return new JsonResult(new { message = $"{count} day{(count == 1 ? string.Empty : "s")} taken off.", });
    }

    public async Task<IActionResult> OnPostRegenerateFeedAsync()
    {
        await calendar.GetOrCreateFeedTokenAsync(true);
        TempData.Success(
            "New calendar link created. The old link no longer works, so update the subscription in your calendar app.");
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostDailyLimitAsync()
    {
        ModelState.Remove(nameof(From));
        ModelState.Remove(nameof(To));
        ModelState.Remove(nameof(OrdersPaused));
        ModelState.Remove(nameof(OrdersPausedMessage));
        if (!ModelState.IsValid)
        {
            (OrdersPaused, OrdersPausedMessage) = await calendar.GetOrderPauseAsync();
            await LoadAsync();
            return Page();
        }

        await calendar.SetMaxOrdersPerDayAsync(MaxOrdersPerDay);
        TempData.Success(
            MaxOrdersPerDay is > 0
                ? $"Each day now stops at {MaxOrdersPerDay} order{(MaxOrdersPerDay == 1 ? string.Empty : "s")}."
                : "No limit on orders per day now.");
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostPauseAsync()
    {
        ModelState.Remove(nameof(From));
        ModelState.Remove(nameof(To));
        ModelState.Remove(nameof(MaxOrdersPerDay));
        if (!ModelState.IsValid)
        {
            MaxOrdersPerDay = await calendar.GetMaxOrdersPerDayAsync();
            await LoadAsync();
            return Page();
        }

        await calendar.SetOrderPauseAsync(OrdersPaused, OrdersPausedMessage);
        TempData.Success(OrdersPaused ? "Orders are paused. Nobody can order until you start again." : "You're taking orders again.");
        return RedirectToPage();
    }

    /// <summary>Form fallback for closing a range without JavaScript.</summary>
    public async Task<IActionResult> OnPostBlockAsync()
    {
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

        if (ModelState.IsValid && !KeepOrders)
        {
            PaidOnThoseDays = await db.Orders.CountAsync(o =>
                o.PaymentStatus == PaymentStatuses.Paid && o.PickupDate >= From!.Value && o.PickupDate <= to!.Value);
        }

        if (!ModelState.IsValid || PaidOnThoseDays > 0)
        {
            MaxOrdersPerDay = await calendar.GetMaxOrdersPerDayAsync();
            (OrdersPaused, OrdersPausedMessage) = await calendar.GetOrderPauseAsync();
            await LoadAsync();
            return Page();
        }

        int count = await CloseAsync(From!.Value, to!.Value);
        TempData.Success(
            count == 1 && From == to
                ? $"{Format.LongDate(From.Value)} is off."
                : $"{count} days taken off.");
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostReopenAsync(int[] id)
    {
        int reopened = await db.BlockedDates.Where(d => id.Contains(d.Id)).ExecuteDeleteAsync();
        if (reopened == 0)
        {
            return NotFound();
        }

        TempData.Success(reopened == 1 ? "That day is open again." : $"Those {reopened} days are open again.");
        return RedirectToPage();
    }

    private string? Validate(DateOnly from, DateOnly to)
    {
        if (to < from)
        {
            return "The last day must be on or after the first day.";
        }

        if (from < calendar.Today)
        {
            return "Pick days from today on.";
        }

        if (to.DayNumber - from.DayNumber >= MaxRangeDays)
        {
            return $"Take at most {MaxRangeDays} days off at a time.";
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
        TimeOff = [];
        foreach (BlockedDate day in await db.BlockedDates.AsNoTracking().Where(d => d.Date >= Today).OrderBy(d => d.Date).ToListAsync())
        {
            if (TimeOff.Count > 0 && TimeOff[^1].Last.AddDays(1) == day.Date)
            {
                TimeOff[^1] = TimeOff[^1] with { Last = day.Date, Ids = [.. TimeOff[^1].Ids, day.Id] };
            }
            else
            {
                TimeOff.Add(new DaysOffRange(day.Date, day.Date, [day.Id]));
            }
        }

        FeedUrl = CalendarFeedController.FeedUrl(Request, await calendar.GetOrCreateFeedTokenAsync());
    }
}