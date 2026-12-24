using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.Core.Services;

/// <summary>Automatically cancels/expires quoted custom requests whose payment cutoff date has passed.</summary>
public static class CustomRequestExpiry
{
    public static async Task<int> ExpirePastDueQuotesAsync(
        StoreDbContext db,
        StoreCalendar calendar,
        StripePaymentIntents stripe,
        TimeProvider clock,
        CancellationToken cancellationToken = default)
    {
        DateOnly today = calendar.Today;
        List<CustomRequest> overdue = await db.CustomRequests
            .Include(r => r.Order)
            .Where(r => r.Status == CustomRequestStatuses.Quoted &&
                        r.PaymentCutoffDate != null &&
                        r.PaymentCutoffDate < today)
            .ToListAsync(cancellationToken);

        int expired = 0;
        DateTimeOffset now = clock.GetUtcNow();
        foreach (CustomRequest req in overdue)
        {
            if (req.Order is { PaymentStatus: PaymentStatuses.Paid })
            {
                req.Status = CustomRequestStatuses.Paid;
                continue;
            }

            if (req.Order is { PaymentStatus: PaymentStatuses.Pending } order)
            {
                // Close the Stripe payment first so an open checkout tab can't pay for a cancelled request.
                // A payment already in flight wins; the webhook will confirm it.
                if (!await stripe.TryCancelAsync(order, cancellationToken))
                {
                    continue;
                }

                order.PaymentStatus = PaymentStatuses.Expired;
            }

            req.Status = CustomRequestStatuses.Expired;
            req.HandledAt ??= now;

            expired++;
        }

        if (overdue.Count > 0)
        {
            await db.SaveChangesAsync(cancellationToken);
        }

        return expired;
    }
}
