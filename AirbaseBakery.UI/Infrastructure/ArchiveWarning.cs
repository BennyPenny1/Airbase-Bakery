using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.UI.Infrastructure;

/// <summary>What the owner is asked before archiving a bake that is on a pickup date that hasn't passed.</summary>
public static class ArchiveWarning
{
    /// <summary>The question for each bake on sale that needs one, by bake.</summary>
    public static async Task<Dictionary<int, string>> ForAsync(StoreDbContext db, DateOnly today, int? bakeId = null)
    {
        var planned = await db.PickupDays.AsNoTracking()
            .Where(d => d.Date >= today)
            .SelectMany(d => d.Items, (d, i) => new { i.ProductId, i.Product.Name, i.Product.IsAvailable, d.Date })
            .Where(x => x.IsAvailable && (bakeId == null || x.ProductId == bakeId))
            .ToListAsync();
        return planned.GroupBy(x => (x.ProductId, x.Name))
            .ToDictionary(g => g.Key.ProductId, g => Ask(g.Key.Name, g.Select(x => x.Date).Distinct().Order().ToList()));
    }

    public static string Ask(string name, IReadOnlyList<DateOnly> dates) =>
        $"Archive {name}? It's on {Format.Count(dates.Count, "pickup date")}\n{string.Join('\n', dates.Select(Format.ShortDate))}";
}
