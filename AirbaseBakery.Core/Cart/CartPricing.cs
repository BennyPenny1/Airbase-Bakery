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

/// <summary>Prices cart contents for a pickup date. Prices always come from the database, never the client.</summary>
public class CartPricing(StoreDbContext db, StoreCalendar? calendar = null)
{
    /// <inheritdoc cref="PickupScheduleService.CurrentCustomerId"/>
    public string? CurrentCustomerId { get; set; }

    public async Task<CartSummary> PriceAsync(
        IReadOnlyDictionary<int, int> quantities,
        DateOnly pickupDate,
        CancellationToken cancellationToken = default)
    {
        Dictionary<int, int> wanted = CartLimits.Normalize(quantities);
        if (wanted.Count == 0)
        {
            return new CartSummary([], []);
        }

        var schedule = new PickupScheduleService(db, calendar ?? new StoreCalendar(db, TimeProvider.System)) { CurrentCustomerId = CurrentCustomerId };
        PickupDaySnapshot? day = await schedule.GetPickupDayAsync(pickupDate, includeUnpublished: false, cancellationToken);
        Dictionary<int, PickupDayItemSnapshot> offered = day?.Items.Where(i => i.Product.PriceCents > 0).ToDictionary(i => i.Product.Id) ?? [];
        var lines = new List<CartLine>();
        var unavailable = new List<int>();
        foreach ((int productId, int asked) in wanted)
        {
            if (!offered.TryGetValue(productId, out PickupDayItemSnapshot? item) || item.IsSoldOut)
            {
                unavailable.Add(productId);
                continue;
            }

            // Less than the smallest order is raised to it, and to a full set.
            int minimum = item.Product.SmallestOrder;
            int quantity = CartLimits.RoundUp(Math.Max(asked, minimum), item.Product.QuantityStep);
            if (item.MaxOrderableQuantity > 0)
            {
                quantity = Math.Min(quantity, item.MaxOrderableQuantity);
            }

            bool hasRolling = item.HasRollingPricing;
            lines.Add(new CartLine(
                item.Product.Id,
                item.Product.Name,
                item.Product.ImagePath,
                item.EffectiveUnitPriceCents,
                quantity,
                minimum,
                item.CalculateLineTotalCents(quantity),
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

        lines.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
        return new CartSummary(lines, unavailable);
    }
}
