using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.Core.Services;

/// <summary>When on the day, and where, an order is handed over. Either can be unknown.</summary>
public sealed record PickupPlace(string? Hours, string? Where);

/// <summary>Answers "what time and where?" for an order, the same way on every page and in every email.</summary>
public sealed class PickupPlaces(StoreDbContext db, StoreConfigReader store)
{
    public async Task<PickupPlace> FindAsync(Order order, CancellationToken cancellationToken = default)
    {
        // A custom order can have hours of its own.
        string? hours = order.CustomRequestId is { } requestId
            ? await db.CustomRequests.Where(r => r.Id == requestId).Select(r => r.ApprovedPickupWindow).FirstOrDefaultAsync(cancellationToken)
            : null;
        if (string.IsNullOrWhiteSpace(hours))
        {
            hours = await db.PickupDays.Where(d => d.Date == order.PickupDate).Select(d => d.PickupWindow).FirstOrDefaultAsync(cancellationToken);
        }

        ResolvedStoreConfig config = await store.GetAsync();
        string where = string.Join(", ", new[] { config.CommonPickupLocation, config.LocationAddress }
            .Where(part => !string.IsNullOrWhiteSpace(part))
            .Distinct(StringComparer.OrdinalIgnoreCase));
        return new PickupPlace(
            string.IsNullOrWhiteSpace(hours) ? null : hours,
            string.IsNullOrWhiteSpace(where) ? null : where);
    }
}
