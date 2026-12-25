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
    StoreConfigReader storeConfig) : PageModel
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
        int MaxOrderableQuantity,
        string? PickupDateIso,
        Season? Season);

    public List<Product> Featured { get; private set; } = [];
    public PickupDaySnapshot? NextPickup { get; private set; }
    public List<TrayRoll> TrayRolls { get; private set; } = [];
    public int TotalLineupCount { get; private set; }
    public bool HasMoreRolls => TotalLineupCount > MaxHomepageRolls;
    public const int MaxHomepageRolls = 5;
    public string? HeroImagePath { get; private set; }
    public string? DropImagePath { get; private set; }
    public string? VisitImagePath { get; private set; }
    public SiteCopy Copy { get; private set; } = new();
    public ResolvedStoreConfig StoreConfig { get; private set; } = null!;
    public List<Testimonial> Testimonials { get; private set; } = [];

    public async Task OnGetAsync()
    {
        List<PickupDaySnapshot> upcoming = await schedule.GetUpcomingPickupDaysAsync(includeUnpublished: false);
        // Once orders close for a pickup date, always move on to the next open/orderable pickup date.
        // While orders are paused nothing can be bought, so the page asks for requests instead.
        (bool paused, _) = await calendar.GetOrderPauseAsync();
        NextPickup = paused ? null : upcoming.FirstOrDefault(p => p.IsOrderable);

        DateOnly today = calendar.Today;

        // Owner-picked favorites (active & within seasonal range); fall back to available bakes with photos first.
        List<Product> activeShop = (await db.Products.AsNoTracking()
                .Include(p => p.Images)
                .Where(p => p.IsAvailable && p.PriceCents > 0)
                .ToListAsync())
            .Where(p => p.IsActiveInCatalog(today))
            .ToList();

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
                .ThenBy(p => p.ImagePath == null)
                .ThenBy(p => p.Name)
                .ThenBy(p => p.Id)
                .Take(6)
                .ToList();
        }

        // Build Band 2 dynamic ledger items from Next Pickup (or Customer Favorites when no open pickup date).
        if (NextPickup is { Items.Count: > 0 })
        {
            string pickupIso = Format.Iso(NextPickup.PickupDay.Date);
            string? firstTopDown = NextPickup.Items
                .Select(i => i.Product.TopDownImagePath)
                .FirstOrDefault(p => !string.IsNullOrWhiteSpace(p));
            string? lastTopDown = null;

            TrayRolls = NextPickup.Items.Select(item =>
            {
                string? cover = item.Product.Images
                    .OrderBy(i => i.SortOrder)
                    .ThenBy(i => i.Id)
                    .Select(i => i.ImagePath)
                    .FirstOrDefault() ?? item.Product.ImagePath;

                string? photo;
                if (!string.IsNullOrWhiteSpace(item.Product.TopDownImagePath))
                {
                    lastTopDown = item.Product.TopDownImagePath;
                    photo = lastTopDown;
                }
                else
                {
                    // Reuse the previous roll's top-down photo if this roll doesn't have one yet.
                    photo = lastTopDown ?? firstTopDown ?? cover;
                }

                var kickerParts = new List<string>();
                if (item.IsOnSale) kickerParts.Add("Sale");
                if (item.IsSoldOut) kickerParts.Add("Sold out");
                else if (item.RemainingStock is int rem) kickerParts.Add($"{rem} left");
                else kickerParts.Add("Available");
                if (item.Product.MinimumQuantity > 1) kickerParts.Add($"Min {item.Product.MinimumQuantity}");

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
                    Math.Max(1, item.Product.MinimumQuantity),
                    Math.Max(Math.Max(1, item.Product.MinimumQuantity), item.MaxOrderableQuantity),
                    pickupIso,
                    item.Product.SeasonOn(NextPickup.PickupDay.Date));
            }).ToList();
            TotalLineupCount = TrayRolls.Count;
            if (TrayRolls.Count > MaxHomepageRolls)
            {
                TrayRolls = TrayRolls.Take(MaxHomepageRolls).ToList();
            }
        }
        else
        {
            string? firstTopDown = Featured
                .Select(p => p.TopDownImagePath)
                .FirstOrDefault(p => !string.IsNullOrWhiteSpace(p));
            string? lastTopDown = null;

            TrayRolls = Featured.Select(product =>
            {
                string? cover = product.Images
                    .OrderBy(i => i.SortOrder)
                    .ThenBy(i => i.Id)
                    .Select(i => i.ImagePath)
                    .FirstOrDefault() ?? product.ImagePath;

                string? photo;
                if (!string.IsNullOrWhiteSpace(product.TopDownImagePath))
                {
                    lastTopDown = product.TopDownImagePath;
                    photo = lastTopDown;
                }
                else
                {
                    photo = lastTopDown ?? firstTopDown ?? cover;
                }

                bool onSale = product.IsSaleActive(today);
                var kickerParts = new List<string>();
                if (onSale) kickerParts.Add("Sale");
                kickerParts.Add(product.IsFavorite ? "Favorite" : "Homemade");
                if (product.MinimumQuantity > 1) kickerParts.Add($"Min {product.MinimumQuantity}");

                return new TrayRoll(
                    product.Id,
                    product.Name,
                    string.Join(" · ", kickerParts),
                    product.Description,
                    photo,
                    product.GetPriceCents(today),
                    onSale ? product.PriceCents : null,
                    onSale,
                    false,
                    Math.Max(1, product.MinimumQuantity),
                    100,
                    null,
                    product.SeasonOn(today));
            }).ToList();
            TotalLineupCount = Math.Max(TrayRolls.Count, activeShop.Count);
            if (TrayRolls.Count > MaxHomepageRolls)
            {
                TrayRolls = TrayRolls.Take(MaxHomepageRolls).ToList();
            }
        }

        Copy = await copy.GetAsync();

        var availablePhotos = TrayRolls
            .Select(r => r.PhotoPath)
            .Concat(activeShop.Select(p => p.ImagePath))
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Distinct()
            .ToList();

        HeroImagePath = !string.IsNullOrWhiteSpace(Copy.HeroPhotoPath)
            ? Copy.HeroPhotoPath
            : availablePhotos.ElementAtOrDefault(0);
        DropImagePath = !string.IsNullOrWhiteSpace(Copy.DropAlertsPhotoPath)
            ? Copy.DropAlertsPhotoPath
            : availablePhotos.ElementAtOrDefault(1) ?? HeroImagePath;
        VisitImagePath = !string.IsNullOrWhiteSpace(Copy.AboutPhotoPath)
            ? Copy.AboutPhotoPath
            : availablePhotos.ElementAtOrDefault(2) ?? availablePhotos.ElementAtOrDefault(1) ?? HeroImagePath;

        StoreConfig = await storeConfig.GetAsync();
        Testimonials = await db.Testimonials.AsNoTracking().OrderBy(t => t.Id).ToListAsync();
    }
}
