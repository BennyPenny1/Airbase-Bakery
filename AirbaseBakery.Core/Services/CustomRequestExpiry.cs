using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.Core.Services;

/// <summary>Closes prices nobody paid: on time, or because the customer or the owner changed their mind. Nothing else may.</summary>
public sealed class CustomRequestExpiry(
    StoreDbContext db,
    StoreCalendar calendar,
    StripePaymentIntents stripe,
    OrderNotifications notifications,
    TimeProvider clock)
{
    /// <summary>Cancels every price whose time to pay ran out, and tells the owner once for each.</summary>
    public async Task<int> ExpirePastDueQuotesAsync(CancellationToken cancellationToken = default)
    {
        DateOnly today = calendar.Today;
        List<CustomRequest> overdue = await db.CustomRequests.AsNoTracking()
            .Include(r => r.Order)
            .Where(r => r.Status == CustomRequestStatuses.Quoted &&
                        r.PaymentCutoffDate != null &&
                        r.PaymentCutoffDate < today)
            .ToListAsync(cancellationToken);

        int expired = 0;
        foreach (CustomRequest req in overdue)
        {
            // Several pages and the timer all check this, so only the one that really changes the request goes on to email.
            if (!await CancelUnpaidAsync(req, CustomRequestStatuses.Expired, cancellationToken))
            {
                continue;
            }

            expired++;
            // The change is saved, so the email must go even if whoever opened the page has already left.
            await notifications.TellOwnerAsync(
                OwnerNotices.CustomLost,
                new OwnerNews(
                    $"{req.Name} didn't pay in time",
                    $"{req.Name} ({req.Email}) didn't pay by {Format.WeekdayAndDay(req.PaymentCutoffDate!.Value)}, so it's cancelled. There's nothing to bake.",
                    "/Owner/CustomRequests",
                    "Open your requests"),
                CancellationToken.None);
        }

        return expired;
    }

    /// <summary>
    /// Closes a priced request nobody has paid for, and its Stripe payment. Needs its order loaded. False when it is
    /// paid, being paid right now, or already closed by someone else. It is written straight to the database, so a request
    /// that was loaded to be changed has to be loaded again.
    /// </summary>
    public async Task<bool> CancelUnpaidAsync(CustomRequest request, string newStatus, CancellationToken cancellationToken = default)
    {
        DateTimeOffset now = clock.GetUtcNow();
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

    /// <summary>Puts a closed request back with the new ones, so it can get another price.</summary>
    public Task StartOverAsync(int requestId, CancellationToken cancellationToken = default) =>
        db.CustomRequests.Where(r => r.Id == requestId).ExecuteUpdateAsync(
            s => s.SetProperty(r => r.Status, CustomRequestStatuses.New)
                .SetProperty(r => r.OrderId, (int?)null)
                .SetProperty(r => r.QuoteToken, (string?)null)
                .SetProperty(r => r.HandledAt, (DateTimeOffset?)null)
                // Why it was turned down isn't something to send along with a new price.
                .SetProperty(r => r.OwnerResponse, r => r.Status == CustomRequestStatuses.Declined ? null : r.OwnerResponse),
            cancellationToken);
}
