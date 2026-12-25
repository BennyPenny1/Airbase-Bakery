using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.Core.Services;

/// <summary>
/// Moves paid orders from "to make" to "ready" to "picked up", telling the customer and keeping a custom order's
/// request in step. Every screen that changes an order's progress goes through here.
/// </summary>
public sealed class OrderProgress(StoreDbContext db, OrderNotifications notifications, StoreCalendar calendar, TimeProvider clock)
{
    /// <summary>A confirmation normally goes out in seconds, so after this long something is wrong.</summary>
    private static readonly TimeSpan ConfirmationGrace = TimeSpan.FromMinutes(30);

    /// <param name="Changed">How many orders moved.</param>
    /// <param name="NotTold">Orders now ready whose customer couldn't be emailed.</param>
    public sealed record Result(int Changed, IReadOnlyList<int> NotTold);

    public Task<Result> SetAsync(int orderId, string status, CancellationToken cancellationToken = default) =>
        MoveAsync(db.Orders.Where(o => o.Id == orderId), status, cancellationToken);

    /// <summary>Marks everything still to make for one day as ready and tells each customer.</summary>
    public Task<Result> SetDayReadyAsync(DateOnly date, CancellationToken cancellationToken = default) =>
        MoveAsync(
            db.Orders.Where(o => o.PickupDate == date && o.FulfillmentStatus == FulfillmentStatuses.Pending),
            FulfillmentStatuses.Ready,
            cancellationToken);

    /// <summary>Marks everything still open for one day as picked up.</summary>
    public Task<Result> SetDayCollectedAsync(DateOnly date, CancellationToken cancellationToken = default) =>
        MoveAsync(db.Orders.Where(o => o.PickupDate == date && FulfillmentStatuses.Open.Contains(o.FulfillmentStatus)), FulfillmentStatuses.Collected, cancellationToken);

    /// <summary>Orders whose customer should have had an email by now and hasn't.</summary>
    public async Task<List<int>> UntoldAsync(CancellationToken cancellationToken = default)
    {
        DateOnly today = calendar.Today;
        var candidates = await db.Orders.AsNoTracking()
            .Where(o => o.PaymentStatus == PaymentStatuses.Paid &&
                        o.PickupDate >= today &&
                        FulfillmentStatuses.Open.Contains(o.FulfillmentStatus) &&
                        (o.CustomerConfirmationSentAt == null ||
                         (o.FulfillmentStatus == FulfillmentStatuses.Ready && o.ReadyEmailSentAt == null)))
            .Select(o => new { o.Id, o.CreatedAt, o.FulfillmentStatus, o.ReadyEmailSentAt })
            .ToListAsync(cancellationToken);
        DateTimeOffset cutoff = clock.GetUtcNow() - ConfirmationGrace; // compared here: SQLite can't compare these times
        return candidates
            .Where(o => o.CreatedAt < cutoff || (o.FulfillmentStatus == FulfillmentStatuses.Ready && o.ReadyEmailSentAt == null))
            .Select(o => o.Id)
            .ToList();
    }

    private async Task<Result> MoveAsync(IQueryable<Order> which, string status, CancellationToken cancellationToken)
    {
        var candidates = await which.AsNoTracking()
            .Where(o => o.PaymentStatus == PaymentStatuses.Paid && o.FulfillmentStatus != status)
            .OrderBy(o => o.Id)
            .Select(o => new { o.Id, o.ReadyEmailSentAt })
            .ToListAsync(cancellationToken);
        string requestStatus = FulfillmentStatuses.Open.Contains(status) ? CustomRequestStatuses.Paid : CustomRequestStatuses.Completed;
        int changed = 0;
        var toTell = new List<int>();
        foreach (var order in candidates)
        {
            // Checked again as it is saved, so a second click or a refund at the same moment can't move it or email twice.
            IQueryable<Order> still = db.Orders.Where(o =>
                o.Id == order.Id && o.PaymentStatus == PaymentStatuses.Paid && o.FulfillmentStatus != status);
            int moved = status == FulfillmentStatuses.Pending
                ? await still.ExecuteUpdateAsync(
                    s => s.SetProperty(o => o.FulfillmentStatus, status)
                        .SetProperty(o => o.ReadyEmailSentAt, (DateTimeOffset?)null), // so they hear about it again when it really is ready
                    cancellationToken)
                : await still.ExecuteUpdateAsync(s => s.SetProperty(o => o.FulfillmentStatus, status), cancellationToken);
            if (moved == 0)
            {
                continue;
            }

            changed++;
            if (status == FulfillmentStatuses.Ready && order.ReadyEmailSentAt is null)
            {
                toTell.Add(order.Id);
            }

            await db.CustomRequests
                .Where(r => r.OrderId == order.Id && (r.Status == CustomRequestStatuses.Paid || r.Status == CustomRequestStatuses.Completed))
                .ExecuteUpdateAsync(s => s.SetProperty(r => r.Status, requestStatus), cancellationToken);
        }

        var notTold = new List<int>();
        foreach (int orderId in toTell)
        {
            if (!await notifications.SendReadyForPickupAsync(orderId, cancellationToken))
            {
                notTold.Add(orderId);
            }
        }

        return new Result(changed, notTold);
    }
}
