using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.Core.Services;

/// <summary>Cancels priced custom requests nobody paid for in time, and tells the owner once for each.</summary>
public static class CustomRequestExpiry
{
    public static async Task<int> ExpirePastDueQuotesAsync(
        StoreDbContext db,
        StoreCalendar calendar,
        StripePaymentIntents stripe,
        OrderNotifications notifications,
        TimeProvider clock,
        CancellationToken cancellationToken = default)
    {
        DateOnly today = calendar.Today;
        List<CustomRequest> overdue = await db.CustomRequests.AsNoTracking()
            .Include(r => r.Order)
            .Where(r => r.Status == CustomRequestStatuses.Quoted &&
                        r.PaymentCutoffDate != null &&
                        r.PaymentCutoffDate < today)
            .ToListAsync(cancellationToken);

        int expired = 0;
        DateTimeOffset now = clock.GetUtcNow();
        foreach (CustomRequest req in overdue)
        {
            // Several pages and the timer all check this, so only the one that really changes the request goes on to email.
            if (!await CancelUnpaidAsync(db, stripe, req, CustomRequestStatuses.Expired, now, cancellationToken))
            {
                continue;
            }

            expired++;
            // The change is saved, so the email must go even if whoever opened the page has already left.
            await notifications.TellOwnerAsync(
                OwnerNotices.CustomLost,
                "/Owner/CustomRequests",
                $"{req.Name} didn't pay in time",
                $"{req.Name} ({req.Email}) didn't pay by {req.PaymentCutoffDate:dddd, MMMM d}, so their custom order is cancelled. There's nothing to bake.",
                CancellationToken.None);
        }

        return expired;
    }

    /// <summary>
    /// Closes a priced request nobody has paid for, and its Stripe payment. Needs its order loaded. False when it is
    /// paid, being paid right now, or already closed by someone else.
    /// </summary>
    public static async Task<bool> CancelUnpaidAsync(
        StoreDbContext db,
        StripePaymentIntents stripe,
        CustomRequest request,
        string newStatus,
        DateTimeOffset now,
        CancellationToken cancellationToken = default)
    {
        if (request.Order is { PaymentStatus: PaymentStatuses.Pending } order)
        {
            // Close the Stripe payment first so an open checkout tab can't pay for a cancelled request.
            // A payment already in flight wins; the webhook will confirm it.
            if (!await stripe.TryCancelAsync(order, cancellationToken))
            {
                return false;
            }

            await db.Orders.Where(o => o.Id == order.Id && o.PaymentStatus == PaymentStatuses.Pending)
                .ExecuteUpdateAsync(s => s.SetProperty(o => o.PaymentStatus, PaymentStatuses.Expired), cancellationToken);
        }

        IQueryable<CustomRequest> stillQuoted = db.CustomRequests.Where(r => r.Id == request.Id && r.Status == CustomRequestStatuses.Quoted);
        if (await db.Orders.AnyAsync(o => o.Id == request.OrderId && o.PaymentStatus == PaymentStatuses.Paid, cancellationToken))
        {
            await stillQuoted.ExecuteUpdateAsync(s => s.SetProperty(r => r.Status, CustomRequestStatuses.Paid), cancellationToken);
            return false;
        }

        return await stillQuoted.ExecuteUpdateAsync(
            s => s.SetProperty(r => r.Status, newStatus).SetProperty(r => r.HandledAt, r => r.HandledAt ?? now), cancellationToken) > 0;
    }
}
