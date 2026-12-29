using System.Security.Claims;
using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Services;
using AirbaseBakery.UI.Infrastructure;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.UI.Pages;

public class IndexModel(
    StoreDbContext db,
    StoreCalendar calendar,
    PickupScheduleService schedule,
    SiteCopyReader copy,
    StoreConfigReader storeConfig,
    AirbaseBakery.UI.Infrastructure.GuestCustomer guest) : PageModel
{
    public sealed record TrayRoll(
        int ProductId,
        string Name,
        string Kicker,
        string? Description,
        string? PhotoPath,
        int UnitPriceCents,
        int? RegularPriceCents,
        bool IsOnSale,
        bool IsSoldOut,
        int MinimumQuantity,
        string? PickupDateIso,
        Season? Season);

    public List<Product> Featured { get; private set; } = [];
    public PickupDaySnapshot? NextPickup { get; private set; }

    /// <summary>The next date when none can be ordered from, and why not.</summary>
    public PickupDaySnapshot? ClosedPickup { get; private set; }
    public string? WhyClosed { get; private set; }
    public List<TrayRoll> TrayRolls { get; private set; } = [];
    public int TotalLineupCount { get; private set; }
    public bool HasMoreRolls => TotalLineupCount > (NextPickup is null ? MaxHomepageRolls : TrayRolls.Count);
    public const int MaxHomepageRolls = 5;
    public SiteCopy Copy { get; private set; } = new();
    public ResolvedStoreConfig StoreConfig { get; private set; } = null!;
    /// <summary>One approved review, picked at random on each visit.</summary>
    public Testimonial? Review { get; private set; }

    /// <summary>The bake's photo from above, or else its first photo. Never another bake's: that would show the wrong bake.</summary>
    private static string? OwnPhoto(Product product) =>
        !string.IsNullOrWhiteSpace(product.TopDownImagePath)
            ? product.TopDownImagePath
            : product.Images.OrderBy(i => i.SortOrder).ThenBy(i => i.Id).Select(i => i.ImagePath).FirstOrDefault() ?? product.ImagePath;

    public async Task OnGetAsync()
    {
        schedule.CurrentCustomerId = guest.CustomerId;
        List<PickupDaySnapshot> upcoming = await schedule.GetUpcomingPickupDaysAsync(includeUnpublished: false);
        // Once orders close for a pickup date, always move on to the next open/orderable pickup date.
        // While orders are paused nothing can be bought, so the page asks for requests instead.
        (bool paused, _) = await calendar.GetOrderPauseAsync();
        NextPickup = paused ? null : upcoming.FirstOrDefault(p => p.IsOrderable);
        if (NextPickup is null && upcoming.FirstOrDefault() is { } closed)
        {
            (ClosedPickup, WhyClosed) = (closed, paused ? "Orders are paused" : closed.IsOrderCutoffPassed ? "Orders closed" : "Sold out");
        }

        DateOnly today = calendar.Today;
        SeasonCalendar seasons = await calendar.GetSeasonsAsync();

        // Owner-picked favorites (active & within seasonal range); fall back to available bakes with photos first.
        List<Product> activeShop = await db.Products.AsNoTracking()
            .Include(p => p.Images)
            .InShop()
            .ToListAsync();
        int inShop = activeShop.Count;
        if (activeShop.Exists(p => p.HasPhoto))
        {
            activeShop.RemoveAll(p => !p.HasPhoto);
        }

        Featured = activeShop.Where(p => p.IsFavorite)
            .OrderBy(p => p.DisplayOrder ?? int.MaxValue)
            .ThenBy(p => p.Name)
            .ThenBy(p => p.Id)
            .Take(Owner.BakeFavorites.Limit)
            .ToList();
        if (Featured.Count == 0)
        {
            Featured = activeShop
                .OrderBy(p => p.DisplayOrder ?? int.MaxValue)
                .ThenBy(p => p.Name)
                .ThenBy(p => p.Id)
                .Take(6)
                .ToList();
        }

        // Build Band 2 dynamic ledger items from Next Pickup (or Customer Favorites when no open pickup date).
        if (NextPickup is { Items.Count: > 0 })
        {
            string pickupIso = Format.Iso(NextPickup.PickupDay.Date);
            // Bakes without a photo are only on the order page, unless none of them has one.
            List<PickupDayItemSnapshot> pictured = NextPickup.Items.Where(i => i.Product.HasPhoto).ToList();
            TrayRolls = (pictured.Count > 0 ? pictured : NextPickup.Items).Select(item =>
            {
                string? photo = OwnPhoto(item.Product);

                var kickerParts = new List<string>();
                if (item.IsOnSale) kickerParts.Add("Sale");
                if (item.IsSoldOut) kickerParts.Add("Sold out");
                else if (item.RemainingStock is int rem) kickerParts.Add($"{rem} left");
                else kickerParts.Add("Available");
                if (item.Product.Amounts.Note is { } amounts) kickerParts.Add(Format.Capital(amounts));

                return new TrayRoll(
                    item.Product.Id,
                    item.Product.Name,
                    string.Join(" · ", kickerParts),
                    item.Product.Description,
                    photo,
                    item.EffectiveUnitPriceCents,
                    item.IsOnSale ? item.Product.PriceCents : null,
                    item.IsOnSale,
                    item.IsSoldOut || !NextPickup.IsOrderable,
                    item.Product.Amounts.Smallest,
                    pickupIso,
                    seasons.LabelFor(item.Product, NextPickup.PickupDay.Date));
            }).ToList();
            TotalLineupCount = NextPickup.Items.Count;
            if (TrayRolls.Count > MaxHomepageRolls)
            {
                TrayRolls = TrayRolls.Take(MaxHomepageRolls).ToList();
            }
        }
        else
        {
            TrayRolls = Featured.Select(product =>
            {
                string? photo = OwnPhoto(product);

                var kickerParts = new List<string>();
                kickerParts.Add(product.IsFavorite ? "Favorite" : "Homemade");
                if (product.Amounts.Note is { } amounts) kickerParts.Add(Format.Capital(amounts));

                return new TrayRoll(
                    product.Id,
                    product.Name,
                    string.Join(" · ", kickerParts),
                    product.Description,
                    photo,
                    product.PriceCents, // sales belong to a pickup date
                    null,
                    false,
                    false,
                    product.Amounts.Smallest,
                    null,
                    seasons.LabelFor(product, today));
            }).ToList();
            TotalLineupCount = inShop;
            if (TrayRolls.Count > MaxHomepageRolls)
            {
                TrayRolls = TrayRolls.Take(MaxHomepageRolls).ToList();
            }
        }

        Copy = await copy.GetAsync();

        StoreConfig = await storeConfig.GetAsync();
        IQueryable<Testimonial> approved = db.Testimonials.AsNoTracking().Where(t => t.IsApproved).OrderBy(t => t.Id);
        Review = await approved.Skip(Random.Shared.Next(Math.Max(1, await approved.CountAsync()))).FirstOrDefaultAsync();
    }
}
