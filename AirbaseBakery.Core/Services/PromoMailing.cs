using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Email;
using AirbaseBakery.Core.Models;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.Core.Services;

/// <summary>Emails a promo to the people it is for: right away, or by itself on the morning of its first day.</summary>
public sealed class PromoMailing(
    StoreDbContext db,
    OrderNotifications notifications,
    PickupBroadcastService broadcast,
    StoreCalendar calendar,
    StoreConfigReader config,
    PickupScheduleService schedule,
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
        if (due.Count == 0 || !await CanSendNowAsync(cancellationToken))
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

    /// <summary>A new promo email waits while nothing can be ordered or the closed sign is up.</summary>
    public async Task<bool> CanSendNowAsync(CancellationToken cancellationToken = default) =>
        await schedule.IsTakingOrdersAsync(cancellationToken) && !(await config.GetAsync(cancellationToken)).MaintenanceEnabled;

    /// <summary>
    /// Emails the code to everyone it is for and hasn't reached yet, and remembers who got it after each batch. Leaving
    /// the page doesn't stop it halfway.
    /// </summary>
    public async Task<(int Sent, int Failed, string? Error, bool Anyone)> SendAsync(PromoCode promo, string siteOrigin)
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

        promo.EmailSendingAt = null;
        await db.SaveChangesAsync(CancellationToken.None);
        return (sent, waiting.Count - sent, error, waiting.Count > 0);
    }

    /// <summary>Everyone a code's email is for: the chosen customers, or all accounts and sign-ups except people who unsubscribed.</summary>
    public async Task<List<PromoEmailRecipient>> TargetsAsync(PromoCode promo)
    {
        List<PromoEmailRecipient> targets;
        // Anyone who unsubscribed stays unsubscribed, even if they have an account or were picked for this code.
        Dictionary<string, PickupSubscriber> subsByEmail;
        if (promo.IsRestrictedToRecipients)
        {
            subsByEmail = await SubscribersByEmailAsync();
            targets = promo.Recipients
                .Select(r => new PromoEmailRecipient(r.Email, r.CustomerName, subsByEmail.GetValueOrDefault(r.Email)?.UnsubscribeToken))
                .ToList();
        }
        else
        {
            await broadcast.AddMissingAccountsAsync(CancellationToken.None);
            Dictionary<string, string> namesByUserId = await db.CustomerProfiles.AsNoTracking()
                .ToDictionaryAsync(p => p.UserId, p => p.FullName, CancellationToken.None);
            var userList = await db.Users.AsNoTracking()
                .Where(u => u.Email != null)
                .Select(u => new { u.Id, Email = u.Email! })
                .ToListAsync(CancellationToken.None);
            subsByEmail = await SubscribersByEmailAsync();
            targets = userList
                .Select(u => new PromoEmailRecipient(
                    u.Email,
                    namesByUserId.GetValueOrDefault(u.Id),
                    subsByEmail.GetValueOrDefault(u.Email)?.UnsubscribeToken))
                .Concat(subsByEmail.Values.Select(s => new PromoEmailRecipient(s.Email, s.Name, s.UnsubscribeToken)))
                .DistinctBy(x => x.Email, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        return targets.Where(x => subsByEmail.GetValueOrDefault(x.Email)?.UnsubscribedAt is null).ToList();
    }

    private async Task<Dictionary<string, PickupSubscriber>> SubscribersByEmailAsync() =>
        (await db.PickupSubscribers.AsNoTracking().ToListAsync(CancellationToken.None))
        .DistinctBy(s => s.Email, StringComparer.OrdinalIgnoreCase)
        .ToDictionary(s => s.Email, StringComparer.OrdinalIgnoreCase);
}
