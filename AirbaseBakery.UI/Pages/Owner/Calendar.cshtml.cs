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
    [BindProperty]
    public bool OrdersPaused { get; set; }

    [BindProperty]
    [StringLength(400, ErrorMessage = "Pause message must be 400 characters or fewer.")]
    public string? OrdersPausedMessage { get; set; }

    public const int MaxPrivateMinimum = 500;

    /// <summary>Only posted by its own form.</summary>
    [BindProperty]
    [Range(1, MaxPrivateMinimum, ErrorMessage = "Enter a number from 1 to 500, or leave it blank for no minimum.")]
    public int? PrivateMinimum { get; set; }

    public DateOnly Today { get; private set; }
    public string FeedUrl { get; private set; } = string.Empty;

    public async Task OnGetAsync()
    {
        (OrdersPaused, OrdersPausedMessage) = await calendar.GetOrderPauseAsync();
        await LoadAsync();
    }

    /// <summary>FullCalendar event source: pickup dates and paid pickups, for the visible range.</summary>
    public async Task<IActionResult> OnGetEventsAsync(DateTimeOffset start, DateTimeOffset end)
    {
        DateOnly from = DateOnly.FromDateTime(start.Date), to = DateOnly.FromDateTime(end.Date);
        if (to.DayNumber - from.DayNumber > 62)
        {
            to = from.AddDays(62);
        }

        Dictionary<DateOnly, int> orders = (await Handover.DatesAsync(
                db.Orders.Where(o => o.PaymentStatus == PaymentStatuses.Paid && o.PickupDate >= from && o.PickupDate < to)))
            .CountBy(date => date)
            .ToDictionary();
        Dictionary<DateOnly, int> dates = await db.PickupDays.AsNoTracking()
            .Where(d => d.Date >= from && d.Date < to)
            .ToDictionaryAsync(d => d.Date, d => d.Id);
        var pickups = orders.Keys.Union(dates.Keys).Order().Select(day =>
        {
            int count = orders.GetValueOrDefault(day);
            return new
            {
                id = "pickups-" + Format.Iso(day),
                title = Format.Count(count, "order"),
                start = Format.Iso(day),
                allDay = true,
                url = Url.Page("/Owner/Orders", new { pickupDate = Format.Iso(day) }),
                callOffUrl = day >= calendar.Today ? Url.Page("/Owner/PickupDates", new { callOff = Format.Iso(day) }) : null,
                editUrl = dates.TryGetValue(day, out int id) ? Url.Page("/Owner/PickupDateWizard", new { id }) : null
            };
        });

        return new JsonResult(new { pickups });
    }

    public async Task<IActionResult> OnPostRegenerateFeedAsync()
    {
        await calendar.GetOrCreateFeedTokenAsync(true);
        TempData.Success(
            "New calendar link created. The old link no longer works, so update the subscription in your calendar app.");
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostPauseAsync()
    {
        if (!ModelState.IsValid)
        {
            await LoadAsync();
            return Page();
        }

        await calendar.SetOrderPauseAsync(OrdersPaused, OrdersPausedMessage);
        TempData.Success(OrdersPaused ? "Orders are paused. Prices you've sent can still be paid." : "You're taking orders again.");
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostPrivateMinimumAsync()
    {
        if (!ModelState.IsValid)
        {
            (OrdersPaused, OrdersPausedMessage) = await calendar.GetOrderPauseAsync();
            await LoadAsync();
            return Page();
        }

        await calendar.SetPrivateMinimumAsync(PrivateMinimum);
        TempData.Success(PrivateMinimum > 1
            ? $"Saved. A private pickup now needs at least {PrivateMinimum} bakes."
            : "Saved. Private pickups have no smallest order.");
        return RedirectToPage(null, null, null, "private-minimum");
    }

    private async Task LoadAsync()
    {
        Today = calendar.Today;
        if (!ModelState.ContainsKey(nameof(PrivateMinimum)) && await calendar.GetPrivateMinimumAsync() is > 1 and var minimum)
        {
            PrivateMinimum = minimum;
        }

        FeedUrl = CalendarFeedController.FeedUrl(Request, await calendar.GetOrCreateFeedTokenAsync());
    }
}