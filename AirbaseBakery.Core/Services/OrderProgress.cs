using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.Core.Services;

/// <summary>
/// Moves paid orders from "to make" to "picked up", keeping a custom order's request in step. Every screen that changes an order's progress goes through here.
/// </summary>
public sealed class OrderProgress(StoreDbContext db, StoreCalendar calendar, TimeProvider clock)
{
    /// <summary>A confirmation normally goes out in seconds, so after this long something is wrong.</summary>
    private static readonly TimeSpan ConfirmationGrace = TimeSpan.FromMinutes(30);

    /// <summary>Moves an order, and what the customer added to it later.</summary>
    /// <returns>How many orders moved.</returns>
    public async Task<int> SetAsync(int orderId, string status, CancellationToken cancellationToken = default)
    {
        if (await db.Orders.AsNoTracking().FirstOrDefaultAsync(o => o.Id == orderId && o.PaymentStatus == PaymentStatuses.Paid, cancellationToken) is not { } order)
        {
            return 0;
        }

        List<int> ids = (await Handover.WithAsync(db, order, cancellationToken)).Select(o => o.Id).ToList();
        return await MoveAsync(db.Orders.Where(o => ids.Contains(o.Id)), status, cancellationToken);
    }

    /// <summary>Marks everything still open for one day as picked up.</summary>
    public Task<int> SetDayCollectedAsync(DateOnly date, CancellationToken cancellationToken = default) =>
        MoveAsync(db.Orders.Where(o => o.PickupDate == date && FulfillmentStatuses.Open.Contains(o.FulfillmentStatus)), FulfillmentStatuses.Collected, cancellationToken);

    /// <summary>Orders whose customer should have had their confirmation by now and hasn't.</summary>
    public async Task<List<int>> UntoldAsync(CancellationToken cancellationToken = default)
    {
        DateOnly today = calendar.Today;
        var candidates = await db.Orders.AsNoTracking()
            .Where(o => o.PaymentStatus == PaymentStatuses.Paid &&
                        o.PickupDate >= today &&
                        FulfillmentStatuses.Open.Contains(o.FulfillmentStatus) &&
                        o.CustomerConfirmationSentAt == null)
            .Select(o => new { o.Id, o.CreatedAt })
            .ToListAsync(cancellationToken);
        DateTimeOffset cutoff = clock.GetUtcNow() - ConfirmationGrace; // compared here: SQLite can't compare these times
        return candidates.Where(o => o.CreatedAt < cutoff).Select(o => o.Id).ToList();
    }

    private async Task<int> MoveAsync(IQueryable<Order> which, string status, CancellationToken cancellationToken)
    {
        List<int> ids = await which
            .Where(o => o.PaymentStatus == PaymentStatuses.Paid && o.FulfillmentStatus != status)
            .OrderBy(o => o.Id)
            .Select(o => o.Id)
            .ToListAsync(cancellationToken);
        string requestStatus = FulfillmentStatuses.Open.Contains(status) ? CustomRequestStatuses.Paid : CustomRequestStatuses.Completed;
        int changed = 0;
        foreach (int id in ids)
        {
            // Checked again as it is saved, so a second click or a refund at the same moment can't move it.
            int moved = await db.Orders
                .Where(o => o.Id == id && o.PaymentStatus == PaymentStatuses.Paid && o.FulfillmentStatus != status)
                .ExecuteUpdateAsync(s => s.SetProperty(o => o.FulfillmentStatus, status), cancellationToken);
            if (moved == 0)
            {
                continue;
            }

            changed++;
            await db.CustomRequests
                .Where(r => r.OrderId == id && (r.Status == CustomRequestStatuses.Paid || r.Status == CustomRequestStatuses.Completed))
                .ExecuteUpdateAsync(s => s.SetProperty(r => r.Status, requestStatus), cancellationToken);
        }

        return changed;
    }
}
