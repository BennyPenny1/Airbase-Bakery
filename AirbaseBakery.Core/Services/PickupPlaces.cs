using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.Core.Services;

/// <summary>When on the day, where, and how an order is handed over. Any of them can be unknown.</summary>
public sealed record PickupPlace(string? Hours, string? Where, string? Instructions = null);

/// <summary>Answers "what time, where and how?" for an order, the same way on every page and in every email.</summary>
public sealed class PickupPlaces(StoreDbContext db, StoreConfigReader store)
{
    public async Task<PickupPlace> FindAsync(Order order, CancellationToken cancellationToken = default)
    {
        // A custom order can have its own hours and place.
        PickupPlace? own = order.CustomRequestId is { } requestId
            ? await db.CustomRequests.Where(r => r.Id == requestId)
                .Select(r => new PickupPlace(r.ApprovedPickupWindow, r.ApprovedPickupLocation, r.ApprovedPickupInstructions))
                .FirstOrDefaultAsync(cancellationToken)
            : null;
        PickupPlace? day = await db.PickupDays.Where(d => d.Date == order.PickupDate)
            .Select(d => new PickupPlace(d.PickupWindow, d.Location, d.Instructions))
            .FirstOrDefaultAsync(cancellationToken);
        string? where = First(own?.Where, day?.Where);
        return new PickupPlace(
            First(own?.Hours, day?.Hours),
            where ?? First((await store.GetAsync()).CommonPickupLocation), // only when the date itself is gone
            // Directions to the usual place would be wrong for an order handed over somewhere else.
            string.IsNullOrWhiteSpace(own?.Where) ? First(own?.Instructions, day?.Instructions) : First(own.Instructions));
    }

    private static string? First(params string?[] options) => options.FirstOrDefault(o => !string.IsNullOrWhiteSpace(o));
}
