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

    /// <summary>Orders whose customer should have had an email by now and hasn't.</summary>
    public async Task<List<int>> UntoldAsync(CancellationToken cancellationToken = default)
    {
        DateOnly today = calendar.Today;
        var candidates = await db.Orders.AsNoTracking()
            .Where(o => o.PaymentStatus == PaymentStatuses.Paid &&
                        o.PickupDate >= today &&
                        o.FulfillmentStatus != FulfillmentStatuses.Collected &&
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
        List<Order> orders = await which
            .Where(o => o.PaymentStatus == PaymentStatuses.Paid && o.FulfillmentStatus != status)
            .ToListAsync(cancellationToken);
        var requestIds = orders.Select(o => o.CustomRequestId).OfType<int>().ToList();
        List<CustomRequest> requests = await db.CustomRequests.Where(r => requestIds.Contains(r.Id)).ToListAsync(cancellationToken);
        foreach (Order order in orders)
        {
            order.FulfillmentStatus = status;
            if (status == FulfillmentStatuses.Pending)
            {
                order.ReadyEmailSentAt = null; // so they hear about it again when it really is ready
            }
        }

        foreach (CustomRequest request in requests)
        {
            request.Status = status == FulfillmentStatuses.Collected ? CustomRequestStatuses.Completed : CustomRequestStatuses.Paid;
        }

        await db.SaveChangesAsync(cancellationToken);

        var notTold = new List<int>();
        if (status == FulfillmentStatuses.Ready)
        {
            foreach (Order order in orders.Where(o => o.ReadyEmailSentAt is null))
            {
                if (!await notifications.SendReadyForPickupAsync(order.Id, cancellationToken))
                {
                    notTold.Add(order.Id);
                }
            }
        }

        return new Result(orders.Count, notTold);
    }
}
