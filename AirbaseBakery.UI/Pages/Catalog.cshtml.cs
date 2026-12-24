using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using AirbaseBakery.Core.Cart;
using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Services;
using AirbaseBakery.UI.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.UI.Pages;

public class CatalogModel(
    StoreDbContext db,
    StoreCalendar calendar,
    PickupScheduleService schedule,
    PickupBroadcastService broadcast,
    LiveCartService liveCart,
    SiteCopyReader copyReader) : PageModel
{
    public bool UsesScheduledPickups { get; private set; }
    public List<PickupDaySnapshot> UpcomingPickups { get; private set; } = [];
    public PickupDaySnapshot? SelectedPickup { get; private set; }
    public List<Product> Products { get; private set; } = [];
    public int NoticeDays { get; private set; }
    public bool OrdersPaused { get; private set; }
    public string? OrdersPausedMessage { get; private set; }
    public CartSummary CurrentCart { get; private set; } = new([], []);
    public DateOnly? CartPickupDate { get; private set; }
    public SiteCopy Copy { get; private set; } = new();

    [BindProperty]
    [Required(ErrorMessage = "Enter your email address.")]
    [EmailAddress(ErrorMessage = "Enter a valid email address.")]
    [StringLength(254)]
    public string? NotifyEmail { get; set; }

    public async Task OnGetAsync(DateOnly? date = null)
    {
        await LoadAsync(date);
    }

    public async Task<IActionResult> OnPostSubscribeAsync(DateOnly? date = null)
    {
        if (!ModelState.IsValid)
        {
            await LoadAsync(date);
            return Page();
        }

        string? userId = User.Identity?.IsAuthenticated == true ? User.FindFirstValue(ClaimTypes.NameIdentifier) : null;
        await broadcast.SubscribeAsync(NotifyEmail!, userId);
        TempData.Success("You're on the list! We'll email you as soon as new pickup dates open.");
        return RedirectToPage(new { date = date is { } d ? Format.Iso(d) : null });
    }

    private async Task LoadAsync(DateOnly? requestedDate)
    {
        DateOnly today = calendar.Today;
        Copy = await copyReader.GetAsync();
        NoticeDays = await calendar.GetNoticeDaysAsync();
        (OrdersPaused, OrdersPausedMessage) = await calendar.GetOrderPauseAsync();
        UsesScheduledPickups = await schedule.UsesScheduledPickupDaysAsync();

        // Always load active catalog products for request mode or unscheduled storefront.
        Products = (await db.Products.AsNoTracking()
                .Include(p => p.Images)
                .Where(p => p.IsAvailable && p.PriceCents > 0)
                .OrderBy(p => p.DisplayOrder ?? int.MaxValue)
                .ThenBy(p => p.Name)
                .ThenBy(p => p.Id)
                .ToListAsync())
            .Where(p => p.IsActiveInCatalog(today))
            .ToList();

        if (UsesScheduledPickups)
        {
            List<PickupDaySnapshot> allUpcoming = await schedule.GetUpcomingPickupDaysAsync(includeUnpublished: false);
            // Roll forward past closed/cutoff pickup dates so customers always see orderable upcoming dates.
            UpcomingPickups = allUpcoming.Where(p => !p.IsOrderCutoffPassed).ToList();
            if (requestedDate.HasValue)
            {
                SelectedPickup = UpcomingPickups.FirstOrDefault(p => p.PickupDay.Date == requestedDate.Value);
            }

            SelectedPickup ??= UpcomingPickups.FirstOrDefault(p => p.IsOrderable)
                              ?? UpcomingPickups.FirstOrDefault();
        }

        LiveCartState cartState = await liveCart.GetAsync(includeScheduleIfEmpty: false);
        CartPickupDate = cartState.EffectivePickupDate;
        CurrentCart = cartState.Summary;
    }
}
