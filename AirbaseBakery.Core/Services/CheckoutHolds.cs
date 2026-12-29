using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.Core.Services;

/// <summary>
/// An order waiting for payment holds its rolls so nobody else can buy them. This releases those holds when the
/// customer starts over or walks away, always closing the Stripe payment first so released rolls can't be paid for.
/// </summary>
public sealed class CheckoutHolds(StoreDbContext db, StripePaymentIntents stripe, TimeProvider clock)
{
    public const int HoldMinutes = 20;
    public static readonly TimeSpan HoldTime = TimeSpan.FromMinutes(HoldMinutes);

    /// <summary>Whether the time to pay is over. The order may not have been released yet.</summary>
    public bool HasRunOut(Order order) => order.CreatedAt + HoldTime <= clock.GetUtcNow();

    public Task<Order?> ReleaseForCustomerAsync(string customerId, CancellationToken cancellationToken = default) =>
        ReleaseForCustomerAsync(customerId, null, cancellationToken);

    /// <param name="date">Only checkouts for this pickup date. Null for all of them.</param>
    /// <returns>An order that is already being paid, so it must not be bought a second time.</returns>
    public async Task<Order?> ReleaseForCustomerAsync(string customerId, DateOnly? date, CancellationToken cancellationToken = default) =>
        await ReleaseAsync(
            await db.Orders
                .Where(o => o.CustomerId == customerId && o.PaymentStatus == PaymentStatuses.Pending && !o.IsCustomOrder && (date == null || o.PickupDate == date))
                .ToListAsync(cancellationToken),
            cancellationToken);

    public async Task ReleaseAbandonedAsync(CancellationToken cancellationToken = default)
    {
        DateTimeOffset cutoff = clock.GetUtcNow() - HoldTime;
        // SQLite can't compare DateTimeOffset in SQL; only a handful of orders are ever pending.
        List<Order> pending = await db.Orders
            .Where(o => o.PaymentStatus == PaymentStatuses.Pending && !o.IsCustomOrder)
            .ToListAsync(cancellationToken);
        await ReleaseAsync(pending.Where(o => o.CreatedAt < cutoff).ToList(), cancellationToken);
    }

    private async Task<Order?> ReleaseAsync(List<Order> orders, CancellationToken cancellationToken)
    {
        Order? beingPaid = null;
        foreach (Order order in orders)
        {
            if (!await stripe.TryCancelAsync(order, cancellationToken))
            {
                beingPaid = order;
                continue; // Paid or being paid right now: the webhook will finish it.
            }

            // Only if it is still pending, in case the webhook marked it paid a moment ago, and only with the payment closed above.
            string? closed = order.StripePaymentIntentId;
            int released = await db.Orders
                .Where(o => o.Id == order.Id && o.PaymentStatus == PaymentStatuses.Pending && o.StripePaymentIntentId == closed)
                .ExecuteUpdateAsync(
                    // Nothing was bought, so there is no reason to keep who it was.
                    s => s.SetProperty(o => o.PaymentStatus, PaymentStatuses.Expired)
                        .SetProperty(o => o.GuestName, (string?)null)
                        .SetProperty(o => o.GuestEmail, (string?)null),
                    cancellationToken);
            db.Entry(order).State = EntityState.Detached;
            if (released == 0 && closed is null &&
                await db.Orders.FirstOrDefaultAsync(o => o.Id == order.Id && o.PaymentStatus == PaymentStatuses.Pending, cancellationToken) is { } started)
            {
                // Its payment was opened just now, by a checkout started at the same moment.
                beingPaid = await ReleaseAsync([started], cancellationToken) ?? beingPaid;
            }
        }

        return beingPaid;
    }
}
