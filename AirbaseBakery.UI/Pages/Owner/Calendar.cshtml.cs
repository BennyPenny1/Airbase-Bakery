using System.ComponentModel.DataAnnotations;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Services;
using AirbaseBakery.UI.Controllers;
using AirbaseBakery.UI.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace AirbaseBakery.UI.Pages.Owner;

public class CalendarModel(StoreCalendar calendar, PickupRuns runs) : PageModel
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

    /// <summary>FullCalendar event source: each pickup in the visible range is one event.</summary>
    public async Task<IActionResult> OnGetEventsAsync(DateTimeOffset start, DateTimeOffset end)
    {
        DateOnly from = DateOnly.FromDateTime(start.Date), to = DateOnly.FromDateTime(end.Date);
        if (to.DayNumber - from.DayNumber > 62)
        {
            to = from.AddDays(62);
        }

        var pickups = (await runs.BetweenAsync(from, to)).Select(pickup =>
        {
            string day = Format.Iso(pickup.Date);
            (TimeOnly Start, TimeOnly End)? hours = PickupPlace.ReadHours(pickup.Hours);
            bool isPrivate = pickup.Customer is not null;
            return new
            {
                id = pickup.OrderId is { } order ? $"private-{order}" : $"lineup-{day}",
                title = pickup.Customer ?? "Lineup",
                start = hours is { } open ? $"{day}T{open.Start:HH:mm}" : day,
                end = hours is { } close ? $"{day}T{close.End:HH:mm}" : null,
                allDay = hours is null,
                day,
                isPrivate,
                hours = pickup.Hours,
                orders = isPrivate || pickup is { IsHidden: true, Orders: 0 } ? null : Format.Count(pickup.Orders, "order"),
                bakes = pickup.Bakes > 0 ? Format.Count(pickup.Bakes, "bake") : null,
                place = pickup.Where,
                hidden = pickup.IsHidden ? PickupDateStatus.Hidden : null,
                url = Url.Page("/Owner/Orders", null, new { pickupDate = day }, null, null, pickup.OrderId is { } row ? $"order-{row}" : null),
                callOffUrl = pickup.Date >= calendar.Today ? Url.Page("/Owner/PickupDates", new { callOff = day }) : null,
                editUrl = pickup.PickupDayId is { } id ? Url.Page("/Owner/PickupDateWizard", new { id }) : null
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