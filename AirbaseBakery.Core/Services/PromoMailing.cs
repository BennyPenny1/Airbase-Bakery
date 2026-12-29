using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Email;
using AirbaseBakery.Core.Models;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.Core.Services;

/// <summary>Emails a promo to the people it is for: right away, or by itself on the morning of its first day.</summary>
public sealed class PromoMailing(
    StoreDbContext db,
    OrderNotifications notifications,
    StoreCalendar calendar,
    ShopStatus shop,
    TimeProvider clock)
{
    /// <summary>The hour at the bakery when a waiting email goes out.</summary>
    public const int Hour = 9;

    /// <summary>
    /// Sends the emails whose day has come. While nothing can be ordered they wait, as long as the promo still runs.
    /// </summary>
    public async Task SendDueAsync(string? siteOrigin, CancellationToken cancellationToken = default)
    {
        DateOnly today = calendar.Today;
        if (string.IsNullOrWhiteSpace(siteOrigin) || calendar.Local(clock.GetUtcNow()).Hour < Hour)
        {
            return;
        }

        List<int> due = await db.PromoCodes
            .Where(p => p.EmailOn != null && p.EmailOn <= today && p.IsActive && (p.ExpiresOn == null || p.ExpiresOn >= today))
            .Select(p => p.Id)
            .ToListAsync(cancellationToken);
        if (due.Count == 0 || !await shop.IsTakingOrdersAsync(cancellationToken))
        {
            return;
        }

        foreach (int id in due)
        {
            // Taken off the list first, so nobody gets it twice. "Send to the rest" is there for whoever it doesn't reach.
            DateTimeOffset now = clock.GetUtcNow();
            if (await db.PromoCodes.Where(p => p.Id == id && p.EmailOn != null)
                    .ExecuteUpdateAsync(s => s.SetProperty(p => p.EmailOn, (DateOnly?)null).SetProperty(p => p.EmailSendingAt, now), cancellationToken) == 1)
            {
                await SendAsync(await db.PromoCodes.Include(p => p.Recipients).SingleAsync(p => p.Id == id, cancellationToken), siteOrigin);
            }
        }
    }

    /// <summary>
    /// Emails the code to everyone it is for and hasn't reached yet, and remembers who got it after each batch. Leaving
    /// the page doesn't stop it halfway.
    /// </summary>
    /// <returns>Phones is how many people it reached that way, whether or not they also got the email.</returns>
    public async Task<(int Sent, int Failed, string? Error, int Phones)> SendAsync(PromoCode promo, string siteOrigin)
    {
        HashSet<string> reached = (await db.PromoCodes.Where(p => p.Id == promo.Id).SelectMany(p => p.EmailDeliveries).Select(d => d.Email).ToListAsync())
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        List<PromoEmailRecipient> waiting = (await TargetsAsync(promo)).Where(t => !reached.Contains(t.Email)).ToList();
        int sent = 0;
        string? error = null;
        promo.EmailsUnsent = waiting.Count;
        foreach (PromoEmailRecipient[] batch in waiting.Chunk(ResendEmailDelivery.MaxBatchSize))
        {
            promo.EmailSendingAt = clock.GetUtcNow();
            await db.SaveChangesAsync(CancellationToken.None);
            PromoEmailResult result = await notifications.SendPromoEmailAsync(
                promo, batch, promo.EmailSubject!, promo.EmailBody!, siteOrigin, CancellationToken.None);
            sent += result.Sent;
            error ??= result.Error;
            promo.EmailDeliveries.AddRange(result.Reached.Select(e => new PromoEmailDelivery { Email = e }));
            promo.EmailsUnsent = waiting.Count - sent;
            await db.SaveChangesAsync(CancellationToken.None);
            if (result.Sent == 0)
            {
                break; // The limit is used up or the service is down, so the next batch would fail too.
            }
        }

        int onPhones = 0;
        if (promo.AlsoPhones && !promo.IsRestrictedToRecipients && reached.Count == 0 && (sent > 0 || waiting.Count == 0))
        {
            onPhones = await notifications.ShowPromoOnPhonesAsync(promo); // only the first time, not again for the rest
        }

        if (waiting.Count == 0 && reached.Count == 0 && onPhones == 0)
        {
            promo.EmailSubject = null; // nobody got it, so the owner can still send it
        }

        promo.EmailSendingAt = null;
        await db.SaveChangesAsync(CancellationToken.None);
        return (sent, waiting.Count - sent, error, onPhones);
    }

    /// <summary>
    /// Everyone a code's email is for: everyone who signed up for news and offers, or the customers the owner chose. Those can be
    /// people who never signed up, but not ones who unsubscribed.
    /// </summary>
    public async Task<List<PromoEmailRecipient>> TargetsAsync(PromoCode promo)
    {
        List<PickupSubscriber> list = await db.PickupSubscribers.AsNoTracking().ToListAsync(CancellationToken.None);
        if (promo.IsRestrictedToRecipients)
        {
            Dictionary<string, PickupSubscriber> byEmail = list.DistinctBy(s => s.Email, StringComparer.OrdinalIgnoreCase).ToDictionary(s => s.Email, StringComparer.OrdinalIgnoreCase);
            return promo.Recipients
                .Where(r => byEmail.GetValueOrDefault(r.Email)?.UnsubscribedAt is null)
                .Select(r => new PromoEmailRecipient(r.Email, r.CustomerName, byEmail.GetValueOrDefault(r.Email)?.UnsubscribeToken))
                .ToList();
        }

        Dictionary<string, string> namesByUserId = await db.CustomerProfiles.AsNoTracking().ToDictionaryAsync(p => p.UserId, p => p.FullName, CancellationToken.None);
        return list.Where(s => s.IsSubscribed)
            .Select(s => new PromoEmailRecipient(s.Email, s.Name ?? (s.UserId is null ? null : namesByUserId.GetValueOrDefault(s.UserId)), s.UnsubscribeToken))
            .ToList();
    }
}
