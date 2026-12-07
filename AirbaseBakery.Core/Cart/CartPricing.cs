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
    int MinimumQuantity = 1)
{
    public long LineTotalCents => (long)UnitPriceCents * Quantity;
}

public sealed record CartSummary(IReadOnlyList<CartLine> Lines, IReadOnlyList<int> UnavailableProductIds)
{
    public long TotalCents => Lines.Sum(x => x.LineTotalCents);
    public int ItemCount => Lines.Sum(x => x.Quantity);
    public bool IsEmpty => Lines.Count == 0;
}

/// <summary>Limits shared by the cart and checkout so they can never disagree.</summary>
public static class CartLimits
{
    public const int MaxQuantityPerProduct = 100;
    public const int MaxDistinctProducts = 50;
    public const long MaxOrderTotalCents = 99_999_999;

    /// <summary>Returns a copy containing only well-formed lines (positive ids, quantity clamped to 1..100, at most 50 products).</summary>
    public static Dictionary<int, int> Normalize(IReadOnlyDictionary<int, int> quantities) =>
        quantities.Where(x => x.Key > 0 && x.Value > 0)
            .Take(MaxDistinctProducts)
            .ToDictionary(x => x.Key, x => Math.Min(x.Value, MaxQuantityPerProduct));
}

/// <summary>Prices cart contents against the current catalog. Prices always come from the database, never the client.</summary>
public class CartPricing(StoreDbContext db, StoreCalendar? calendar = null)
{
    public async Task<CartSummary> PriceAsync(
        IReadOnlyDictionary<int, int> quantities,
        CancellationToken cancellationToken = default)
    {
        Dictionary<int, int> wanted = CartLimits.Normalize(quantities);
        if (wanted.Count == 0)
        {
            return new CartSummary([], []);
        }

        var ids = wanted.Keys.ToList();
        List<Product> products = await db.Products.AsNoTracking()
            .Where(x => ids.Contains(x.Id) && x.IsAvailable && x.PriceCents > 0)
            .OrderBy(x => x.Name)
            .ToListAsync(cancellationToken);
        DateOnly today = (calendar ?? new StoreCalendar(db, TimeProvider.System)).Today;
        // Quantities below a flavour's minimum order are raised to it.
        var lines = products.Select(x =>
            {
                int minimum = Math.Clamp(x.MinimumQuantity, 1, CartLimits.MaxQuantityPerProduct);
                return new CartLine(
                    x.Id,
                    x.Name,
                    x.ImagePath,
                    x.GetPriceCents(today),
                    Math.Max(wanted[x.Id], minimum),
                    minimum);
            })
            .ToList();
        var unavailable = ids.Except(products.Select(x => x.Id)).ToList();
        return new CartSummary(lines, unavailable);
    }
}