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
    AlertSignups signups,
    LiveCartService liveCart,
    CartCookie cartCookie,
    GuestCustomer guest,
    SiteCopyReader copyReader) : PageModel
{
    public List<PickupDaySnapshot> UpcomingPickups { get; private set; } = [];
    public PickupDaySnapshot? SelectedPickup { get; private set; }
    public DateOnly Today => calendar.Today;

    /// <summary>Offers anyone gets without a code.</summary>
    public List<PromoCode> Offers { get; private set; } = [];
    public List<Product> Products { get; private set; } = [];

    /// <summary>The date they came for, when it can't be ordered for any more.</summary>
    public DateOnly? ClosedDate { get; private set; }
    public bool OrdersPaused { get; private set; }
    public string? OrdersPausedMessage { get; private set; }
    public LiveCart Cart { get; private set; } = LiveCart.Empty;

    /// <summary>What the cart comes to after its offers, as the cart page says.</summary>
    public long CartTotalCents { get; private set; }

    /// <summary>Dates in the cart other than the one being looked at.</summary>
    public List<DateOnly> OtherCartDates { get; private set; } = [];
    public SiteCopy Copy { get; private set; } = new();

    [BindProperty]
    [Required(ErrorMessage = "Enter your email address.")]
    [FullEmail]
    [StringLength(254)]
    public string? NotifyEmail { get; set; }

    public async Task OnGetAsync(DateOnly? date = null)
    {
        await LoadAsync(date);
    }

    public async Task<IActionResult> OnPostSubscribeAsync(DateOnly? date = null, string? returnUrl = null)
    {
        if (!ModelState.IsValid)
        {
            await LoadAsync(date);
            return Page();
        }

        string? userId = User.Identity?.IsAuthenticated == true ? User.FindFirstValue(ClaimTypes.NameIdentifier) : null;
        TempData.Success(await signups.AddAsync(NotifyEmail!, userId, Url)
            ? "You're on the list! I'll email you as soon as new pickup dates open."
            : AlertSignups.CheckEmail);
        if (Url.IsLocalUrl(returnUrl))
        {
            return LocalRedirect(returnUrl);
        }

        return RedirectToPage(new { date = date is { } d ? Format.Iso(d) : null });
    }

    private async Task LoadAsync(DateOnly? requestedDate)
    {
        Offers = await new Promotions(db, calendar).AnnouncedAsync();
        DateOnly today = calendar.Today;
        Copy = await copyReader.GetAsync();
        (OrdersPaused, OrdersPausedMessage) = await calendar.GetOrderPauseAsync();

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

        // Loaded first: it tells the schedule who is shopping, so their own held rolls still show as available.
        Cart = await liveCart.GetAsync();
        var promotions = new Promotions(db, calendar);
        foreach (CartPickup pickup in Cart.Pickups)
        {
            PromoOffer? offer = await promotions.ForCartAsync(guest.CustomerId, cartCookie.PromoFor(pickup.Date), pickup.Summary);
            CartTotalCents += pickup.Summary.TotalCents - (offer?.DiscountCents ?? 0);
        }


        List<PickupDaySnapshot> allUpcoming = await schedule.GetUpcomingPickupDaysAsync(includeUnpublished: false);
        // Roll forward past closed/cutoff pickup dates so customers always see orderable upcoming dates.
        UpcomingPickups = allUpcoming.Where(p => !p.IsOrderCutoffPassed).ToList();
        if (requestedDate.HasValue)
        {
            SelectedPickup = UpcomingPickups.FirstOrDefault(p => p.PickupDay.Date == requestedDate.Value);
            ClosedDate = SelectedPickup is null ? requestedDate : null;
        }

        SelectedPickup ??= UpcomingPickups.FirstOrDefault(p => p.IsOrderable)
                          ?? UpcomingPickups.FirstOrDefault();
        OtherCartDates = Cart.Pickups.Select(p => p.Date).Where(d => d != SelectedPickup?.PickupDay.Date).ToList();
    }
}
