using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.Core.Services;

/// <summary>What an order that began as a request is called: private is about the day, custom is about the bake.</summary>
public static class RequestNames
{
    public const string PrivatePickup = "Private pickup";
    public const string CustomBake = "Custom bake";

    /// <summary>The name for each order that began as a request, by the order's id.</summary>
    public static async Task<Dictionary<int, string>> OfAsync(
        StoreDbContext db, IReadOnlyCollection<Order> orders, CancellationToken cancellationToken = default)
    {
        List<int> ids = orders.Select(o => o.CustomRequestId).OfType<int>().Distinct().ToList();
        List<int> privateIds = await db.CustomRequests
            .Where(r => ids.Contains(r.Id) && r.RequestType == CustomRequestTypes.CustomDate)
            .Select(r => r.Id)
            .ToListAsync(cancellationToken);
        return orders.Where(o => o.IsCustomOrder)
            .ToDictionary(o => o.Id, o => o.CustomRequestId is { } id && privateIds.Contains(id) ? PrivatePickup : CustomBake);
    }
}
