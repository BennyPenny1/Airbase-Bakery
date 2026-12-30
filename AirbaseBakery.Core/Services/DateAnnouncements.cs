using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.Core.Services;

/// <summary>
/// The email that says a pickup date is open. It goes out once for a date: when the date is saved, or for a hidden one, when
/// it is shown on the website. Until then it is kept as the owner wrote it.
/// </summary>
public sealed class DateAnnouncements(StoreDbContext db, PickupBroadcastService broadcast, ShopStatus shop, TimeProvider clock)
{
    private IQueryable<EmailCampaign> Kept(int pickupDayId) =>
        db.EmailCampaigns.Where(c => c.PickupDayId == pickupDayId && c.Status == CampaignStatuses.Planned);

    /// <summary>The dates with an email still to go out.</summary>
    public async Task<HashSet<int>> WaitingAsync(CancellationToken cancellationToken = default) => [.. await db.EmailCampaigns
        .Where(c => c.Status == CampaignStatuses.Planned && c.PickupDayId != null && c.PickupDay!.AnnouncementSentAt == null)
        .Select(c => c.PickupDayId!.Value).ToListAsync(cancellationToken)];

    /// <summary>The email kept for a date, or null when none is to go out.</summary>
    public Task<EmailCampaign?> FindAsync(int pickupDayId, CancellationToken cancellationToken = default) =>
        Kept(pickupDayId).AsNoTracking().OrderByDescending(c => c.Id).FirstOrDefaultAsync(cancellationToken);

    public Task ForgetAsync(int pickupDayId, CancellationToken cancellationToken = default) => Kept(pickupDayId).ExecuteDeleteAsync(cancellationToken);

    /// <summary>Keeps the email for a saved date, and sends it if the date is on the website.</summary>
    /// <param name="draft">Null when the owner doesn't want one.</param>
    /// <returns>What happened, for the owner. Null when there is nothing to say.</returns>
    public async Task<(string Words, bool IsProblem)?> SaveAsync(PickupDay day, EmailDraft? draft, string siteOrigin, CancellationToken cancellationToken = default)
    {
        await ForgetAsync(day.Id, cancellationToken);
        if (draft is null || day.AnnouncementSentAt is not null)
        {
            return null;
        }

        db.EmailCampaigns.Add(new EmailCampaign
        {
            PickupDayId = day.Id, Subject = draft.Subject, Headline = draft.Headline, MessageBody = draft.MessageBody, Ending = draft.Ending.TrimToNull(), PhoneTitle = draft.PhoneTitle, PhoneText = draft.PhoneText, AlsoPhones = draft.AlsoPhones, HeroImagePath = draft.HeroImagePath,
            CtaLabel = draft.CtaLabel, IncludeMenu = draft.IncludeMenu, IncludePickupInfo = draft.IncludePickupInfo,
            Status = CampaignStatuses.Planned, CreatedAt = clock.GetUtcNow()
        });
        await db.SaveChangesAsync(cancellationToken);
        return day.IsPublished ? await SendAsync(day, siteOrigin, cancellationToken) : ("Its email goes out when you show it on the website.", false);
    }

    /// <summary>Sends the email kept for a date that is on the website now.</summary>
    /// <returns>What happened, for the owner. Null when there was none to send.</returns>
    public async Task<(string Words, bool IsProblem)?> SendAsync(PickupDay day, string siteOrigin, CancellationToken cancellationToken = default)
    {
        if (!day.IsPublished || await FindAsync(day.Id, cancellationToken) is not { } kept)
        {
            return null;
        }

        if (await shop.WhyNotAsync(day.Date, cancellationToken) is { } why)
        {
            return ($"The email hasn't gone out, because {why}. Once people can order, edit the date and save it to send it.", true);
        }

        // Marked first, so nobody gets it twice. "Send to the rest" is there for whoever it doesn't reach.
        DateTimeOffset now = clock.GetUtcNow();
        if (await db.PickupDays.Where(d => d.Id == day.Id && d.AnnouncementSentAt == null)
                .ExecuteUpdateAsync(s => s.SetProperty(d => d.AnnouncementSentAt, now), cancellationToken) == 0)
        {
            return null;
        }

        await ForgetAsync(day.Id, CancellationToken.None);
        var draft = new EmailDraft(
            kept.Subject, kept.Headline ?? kept.Subject, kept.MessageBody, day.Id, kept.HeroImagePath, kept.CtaLabel, kept.IncludeMenu, kept.IncludePickupInfo,
            AlsoPhones: kept.AlsoPhones, PhoneTitle: kept.PhoneTitle, PhoneText: kept.PhoneText, Ending: kept.Ending);
        // Everyone gets it even if the page that started it is closed.
        CampaignSendResult result = await broadcast.SendCampaignAsync(draft, siteOrigin, CancellationToken.None);
        if (result.Campaign is { SentCount: 0, PhoneCount: null or 0 })
        {
            await db.PickupDays.Where(d => d.Id == day.Id).ExecuteUpdateAsync(s => s.SetProperty(d => d.AnnouncementSentAt, (DateTimeOffset?)null), CancellationToken.None);
        }

        return (result.InWords, !result.IsDone && result.Campaign.RecipientCount > 0);
    }
}
