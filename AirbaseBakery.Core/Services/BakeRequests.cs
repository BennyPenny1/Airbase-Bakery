using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.Core.Services;

/// <summary>How much of a bake people asked for, and who. Someone who asked twice is one person.</summary>
public sealed record WantedBake(int ProductId, string Name, int Quantity, IReadOnlyList<(string Name, int Quantity)> Who)
{
    public int People => Who.Count;
}

/// <summary>The bake requests nobody has dealt with yet, and what they add up to.</summary>
public sealed record BakeRequests(IReadOnlyList<NextOrderRequest> Waiting, IReadOnlyList<WantedBake> Wanted)
{
    /// <summary>Someone who asked twice is one person.</summary>
    public int People => PeopleIn(Waiting);

    private static int PeopleIn(IEnumerable<NextOrderRequest> requests) => requests.Select(EmailOf).Distinct().Count();

    private static string EmailOf(NextOrderRequest request) => request.Email.Trim().ToLowerInvariant();

    /// <summary>All of them.</summary>
    public static Task<BakeRequests> AllAsync(StoreDbContext db, CancellationToken cancellationToken = default) =>
        LoadAsync(db.NextOrderRequests.Where(r => r.ArchivedAt == null), cancellationToken);

    /// <summary>Those for whichever date comes next. The others already say which date they're for.</summary>
    public static Task<BakeRequests> ForNextDateAsync(StoreDbContext db, CancellationToken cancellationToken = default) =>
        LoadAsync(ForNextDate(db), cancellationToken);

    public static IQueryable<NextOrderRequest> ForNextDate(StoreDbContext db) =>
        db.NextOrderRequests.Where(r => r.ArchivedAt == null && r.TargetPickupDayId == null);

    private static async Task<BakeRequests> LoadAsync(IQueryable<NextOrderRequest> which, CancellationToken cancellationToken)
    {
        List<NextOrderRequest> waiting = await which.AsNoTracking()
            .Include(r => r.Items)
            .ThenInclude(i => i.Product)
            .Include(r => r.TargetPickupDay)
            .OrderByDescending(r => r.Id)
            .ToListAsync(cancellationToken);
        List<WantedBake> wanted = waiting.SelectMany(r => r.Items, (r, i) => (Request: r, Item: i))
            .GroupBy(x => x.Item.ProductId)
            .Select(g => new WantedBake(g.Key, g.First().Item.Product.Name, g.Sum(x => x.Item.Quantity),
                g.GroupBy(x => EmailOf(x.Request)).Select(p => (p.First().Request.Name, p.Sum(x => x.Item.Quantity))).OrderByDescending(p => p.Item2).ToList()))
            .OrderByDescending(w => w.Quantity)
            .ThenBy(w => w.Name)
            .ToList();
        return new BakeRequests(waiting, wanted);
    }
}
