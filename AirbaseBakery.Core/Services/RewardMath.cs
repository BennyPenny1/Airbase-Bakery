using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.Core.Services;

/// <summary>What a free roll comes down to, to help the owner choose how many points it takes.</summary>
/// <param name="SpendCents">What someone spends to earn it.</param>
/// <param name="KeptCents">What is left of that after ingredients. Null when no bake has its cost filled in.</param>
/// <param name="CostCents">The ingredients of the free roll. Null when no bake has its cost filled in.</param>
public sealed record RewardMath(long SpendCents, long? KeptCents, long? CostCents)
{
    public long? LeftCents => KeptCents - CostCents;

    public static async Task<RewardMath> LoadAsync(StoreDbContext db, int points, int pointsPerDollar, CancellationToken cancellationToken = default) =>
        Work(await db.Products.AsNoTracking().Where(p => p.IsAvailable && p.PriceCents > 0).ToListAsync(cancellationToken), points, pointsPerDollar);

    public static RewardMath Work(IEnumerable<Product> bakes, int points, int pointsPerDollar)
    {
        long spend = (long)Math.Ceiling(points * 100m / pointsPerDollar);
        List<Product> known = bakes.Where(b => b.UnitCostCents is not null).ToList();
        if (known.Count == 0)
        {
            return new RewardMath(spend, null, null);
        }

        decimal ingredients = (decimal)known.Sum(b => b.UnitCostCents!.Value) / known.Sum(b => b.PriceCents);
        return new RewardMath(spend, (long)Math.Round(spend * (1 - ingredients)), (long)Math.Round(known.Average(b => (decimal)b.UnitCostCents!.Value)));
    }
}
