using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Services;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.Core.Cart;

public sealed record CartLine(
    int ProductId,
    string Name,
    string? ImagePath,
    int UnitPriceCents,
    int Quantity,
    int MinimumQuantity = 1,
    long? ExplicitLineTotalCents = null,
    int? RollingStartQuantity = null,
    int? RollingAdditionalPriceCents = null,
    int? RegularUnitPriceCents = null,
    int? RemainingStock = null,
    int? MaxPerOrder = null,
    int QuantityStep = 1)
{
    /// <inheritdoc cref="PickupDayItemSnapshot.IsLowStock"/>
    public bool IsLowStock { get; init; }

    public long LineTotalCents => ExplicitLineTotalCents ?? (long)UnitPriceCents * Quantity;

    /// <summary>What each one costs, so extras at a lower price count as the cheaper ones. Adds up to the line's total.</summary>
    public IEnumerable<long> UnitPrices()
    {
        long left = LineTotalCents;
        for (int i = 0; i < Quantity; i++)
        {
            long price = HasRollingPricing && i >= RollingStartQuantity ? RollingAdditionalPriceCents!.Value : UnitPriceCents;
            price = i == Quantity - 1 ? left : Math.Min(price, left);
            left -= price;
            yield return price;
        }
    }

    public long RegularLineTotalCents => (long)UnitPriceCents * Quantity;
    public long SavingsCents => Math.Max(0, RegularLineTotalCents - LineTotalCents);
    public bool IsOnSale => RegularUnitPriceCents is > 0 && UnitPriceCents < RegularUnitPriceCents.Value;
    public int MaxOrderableQuantity
    {
        get
        {
            int cap = CartLimits.MaxQuantityPerProduct;
            if (RemainingStock is int rem)
            {
                cap = Math.Min(cap, Math.Max(0, rem));
            }

            if (MaxPerOrder is > 0)
            {
                cap = Math.Min(cap, MaxPerOrder.Value);
            }

            return CartLimits.RoundDown(cap, QuantityStep);
        }
    }

    public bool HasRollingPricing =>
        RollingStartQuantity is >= 1 &&
        RollingAdditionalPriceCents is > 0 &&
        RollingAdditionalPriceCents < UnitPriceCents;
}

public sealed record CartSummary(IReadOnlyList<CartLine> Lines, IReadOnlyList<int> UnavailableProductIds)
{
    public long TotalCents => Lines.Sum(x => x.LineTotalCents);
    public long TotalSavingsCents => Lines.Sum(x => x.SavingsCents);
    public int ItemCount => Lines.Sum(x => x.Quantity);
    public bool IsEmpty => Lines.Count == 0;
}

/// <summary>Limits shared by the cart and checkout so they can never disagree.</summary>
public static class CartLimits
{
    public const int MaxQuantityPerProduct = 100;
    public const int MaxDistinctProducts = 50;
    public const long MaxOrderTotalCents = 99_999_999;

    /// <summary>The next amount a bake sold in sets of <paramref name="step"/> can be bought in.</summary>
    public static int RoundUp(int quantity, int step) => step <= 1 ? quantity : (quantity + step - 1) / step * step;

    /// <summary>The biggest amount up to <paramref name="quantity"/> that a bake sold in sets of <paramref name="step"/> can be bought in.</summary>
    public static int RoundDown(int quantity, int step) => step <= 1 ? quantity : quantity / step * step;

    /// <summary>Returns a copy containing only well-formed lines (positive ids, quantity clamped to 1..100, at most 50 products).</summary>
    public static Dictionary<int, int> Normalize(IReadOnlyDictionary<int, int> quantities) =>
        quantities.Where(x => x.Key > 0 && x.Value > 0)
            .Take(MaxDistinctProducts)
            .ToDictionary(x => x.Key, x => Math.Min(x.Value, MaxQuantityPerProduct));
}

/// <summary>Prices cart contents against the current catalog or a scheduled pickup day. Prices always come from the database, never the client.</summary>
public class CartPricing(StoreDbContext db, StoreCalendar? calendar = null)
{
    /// <inheritdoc cref="PickupScheduleService.CurrentCustomerId"/>
    public string? CurrentCustomerId { get; set; }

    public Task<CartSummary> PriceAsync(
        IReadOnlyDictionary<int, int> quantities,
        CancellationToken cancellationToken = default) =>
        PriceAsync(quantities, pickupDate: null, cancellationToken);

    public async Task<CartSummary> PriceAsync(
        IReadOnlyDictionary<int, int> quantities,
        DateOnly? pickupDate,
        CancellationToken cancellationToken = default)
    {
        Dictionary<int, int> wanted = CartLimits.Normalize(quantities);
        if (wanted.Count == 0)
        {
            return new CartSummary([], []);
        }

        StoreCalendar resolvedCalendar = calendar ?? new StoreCalendar(db, TimeProvider.System);
        var ids = wanted.Keys.ToList();

        if (pickupDate is { } scheduledDate)
        {
            var scheduleService = new PickupScheduleService(db, resolvedCalendar) { CurrentCustomerId = CurrentCustomerId };
            PickupDaySnapshot? day = await scheduleService.GetPickupDayAsync(scheduledDate, includeUnpublished: false, cancellationToken);
            if (day is not null)
            {
                Dictionary<int, PickupDayItemSnapshot> dayItems = day.Items
                    .Where(i => i.Product.PriceCents > 0)
                    .ToDictionary(i => i.Product.Id);

                var scheduledLines = new List<CartLine>();
                var scheduledUnavailable = new List<int>();
                foreach (int productId in ids)
                {
                    if (!dayItems.TryGetValue(productId, out PickupDayItemSnapshot? item) || item.IsSoldOut)
                    {
                        scheduledUnavailable.Add(productId);
                        continue;
                    }

                    int minimum = Math.Clamp(item.Product.MinimumQuantity, 1, CartLimits.MaxQuantityPerProduct);
                    int qty = CartLimits.RoundUp(Math.Max(wanted[productId], minimum), item.Product.QuantityStep);
                    if (item.MaxOrderableQuantity > 0)
                    {
                        qty = Math.Min(qty, item.MaxOrderableQuantity);
                    }

                    bool hasRolling = item.HasRollingPricing;
                    scheduledLines.Add(new CartLine(
                        item.Product.Id,
                        item.Product.Name,
                        item.Product.ImagePath,
                        item.EffectiveUnitPriceCents,
                        qty,
                        minimum,
                        item.CalculateLineTotalCents(qty),
                        hasRolling ? item.EffectiveRollingStartQuantity : null,
                        hasRolling ? item.EffectiveRollingAdditionalPriceCents : null,
                        item.IsOnSale ? item.Product.PriceCents : null,
                        item.RemainingStock,
                        item.Item.MaxPerOrder,
                        item.Product.QuantityStep)
                    {
                        IsLowStock = item.IsLowStock
                    });
                }

                scheduledLines.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
                return new CartSummary(scheduledLines, scheduledUnavailable);
            }
        }

        DateOnly today = resolvedCalendar.Today;
        List<Product> products = await db.Products.AsNoTracking()
            .Where(x => ids.Contains(x.Id) && x.IsAvailable && x.ImagePath != null && x.PriceCents > 0)
            .OrderBy(x => x.Name)
            .ToListAsync(cancellationToken);
        // Quantities below a flavour's minimum order are raised to it, and to a full set.
        var lines = products.Select(x =>
            {
                int minimum = Math.Clamp(x.MinimumQuantity, 1, CartLimits.MaxQuantityPerProduct);
                int qty = Math.Min(CartLimits.RoundUp(Math.Max(wanted[x.Id], minimum), x.QuantityStep), CartLimits.RoundDown(CartLimits.MaxQuantityPerProduct, x.QuantityStep));
                bool onSale = x.IsSaleActive(today);
                bool hasRolling = x.HasRollingPricing(today);
                return new CartLine(
                    x.Id,
                    x.Name,
                    x.ImagePath,
                    x.GetPriceCents(today),
                    qty,
                    minimum,
                    x.CalculateLineTotalCents(qty, today),
                    hasRolling ? x.RollingPriceStartQuantity : null,
                    hasRolling ? x.RollingAdditionalPriceCents : null,
                    onSale ? x.PriceCents : null,
                    QuantityStep: x.QuantityStep);
            })
            .ToList();
        var unavailable = ids.Except(products.Select(x => x.Id)).ToList();
        return new CartSummary(lines, unavailable);
    }
}