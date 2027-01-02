using System.Net;
using System.Security.Cryptography;
using System.Text;
using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Email;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Options;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.Core.Services;

public sealed record EmailDraft(
    string Subject,
    string Headline,
    string MessageBody,
    int? PickupDayId = null,
    string? HeroImagePath = null,
    string? CtaLabel = null,
    bool IncludeMenu = true,
    bool IncludePickupInfo = true,
    string Audience = CampaignAudiences.Subscribers,
    bool AlsoPhones = true,
    string? SeasonKey = null,
    PromoCode? Promo = null,
    IReadOnlyList<Product>? PromoBakes = null,
    string? PhoneTitle = null,
    string? PhoneText = null,
    string? Ending = null)
{
    /// <summary>The button when nothing can be ordered from the shop. It goes to the custom order form instead.</summary>
    public const string RequestLabel = "Send me a request";

    /// <summary>What <see cref="RequestLabel"/> said before. Saved emails can still have it.</summary>
    public const string OldRequestLabel = "Ask about a custom order";

    public bool IsForPaidCustomers => Audience == CampaignAudiences.PaidCustomers;

    /// <summary>People who already paid get news about their order, not the lineup to buy from.</summary>
    public bool ShowMenu => IncludeMenu && !IsForPaidCustomers;

    public string ActionLabel => !string.IsNullOrWhiteSpace(CtaLabel)
        ? CtaLabel.Trim()
        : IsForPaidCustomers ? "View my order" : "Reserve yours";
}

/// <summary>One address and the links that are personal to it. <c>Source</c> identifies it in logs.</summary>
public sealed record EmailRecipient(string Email, string ActionUrl, string? UnsubscribeUrl, string Source)
{
    /// <summary>A custom order with its own time or place, which the date's would contradict.</summary>
    public bool HasOwnPickup { get; init; }
}

/// <param name="AlreadySent">The same email went out moments ago, so nothing was sent this time.</param>
public sealed record CampaignSendResult(EmailCampaign Campaign, bool EmailConfigured, bool AlreadySent = false)
{
    /// <summary>It went out, or at least nothing is left for the owner to do about it.</summary>
    public bool IsDone => EmailConfigured && Campaign.FailedCount == 0 && (AlreadySent || Campaign.RecipientCount > 0 || Campaign.PhoneCount > 0);

    /// <summary>What happened, for the owner.</summary>
    public string InWords
    {
        get
        {
            const string nobody = "Nobody has signed up for news and offers yet.";
            string phones = Campaign.PhoneCount is > 0 and var seen ? $"{seen} {(seen == 1 ? "person" : "people")}" : string.Empty;
            return !EmailConfigured ? "Nothing was sent: email isn't set up yet. Ask whoever looks after the site to connect it."
                : AlreadySent && Campaign.FailedCount == 0 ? "That email just went out, so it wasn't sent again."
                : Campaign.RecipientCount == 0
                    ? phones.Length > 0 ? $"Sent to {phones} on their phone. Nobody gets news by email yet."
                    : Campaign.Audience == CampaignAudiences.PaidCustomers ? "Nobody has a paid order for that pickup date." : nobody
                : Campaign.FailedCount > 0
                    ? $"The email reached {Campaign.SentCount} of {Campaign.RecipientCount}. You can send it to the rest from Notifications. {Campaign.ErrorSummary}"
                : $"Emailed {Campaign.SentCount} {(Campaign.SentCount == 1 ? "person" : "people")}.{(phones.Length > 0 ? $" {phones} also got it on their phone." : null)}";
        }
    }
}

/// <summary>An email being written, as it will arrive.</summary>
/// <param name="PhoneTitle">What a phone shows.</param>
/// <param name="UsualTitle">What it shows while the owner hasn't written her own.</param>
public sealed record EmailPreview(string Html, string PhoneTitle, string PhoneBody, string UsualTitle, string UsualBody)
{
    public static EmailPreview Of(string html, PhoneNotice notice, PhoneNotice usual)
    {
        ((string title, string body), (string usualTitle, string usualBody)) = (PhoneNotices.AsShown(notice), PhoneNotices.AsShown(usual));
        return new EmailPreview(html, title, body, usualTitle, usualBody);
    }
}

/// <summary>What the announcement of a new pickup date says until the owner changes it. {day} is the day it's for.</summary>
public static class Announcement
{
    public const string Subject = "Fresh cinnamon rolls open for pickup — {day}!";
    public const string Headline = "{day} Bake Is Open";
    public const string Message = "I'm warming up the oven for our next pickup! Quantities are limited for each bake, so reserve your box early.";

    public static string For(string words, DateOnly day) => words.Replace("{day}", Format.WeekdayAndDay(day));
}

/// <summary>
/// Manages pickup-date notification subscribers, composes rich HTML/plain-text pickup drop emails,
/// and sends announcements + test previews via <see cref="IEmailDelivery"/>.
/// </summary>
public class PickupBroadcastService(
    StoreDbContext db,
    IEmailDelivery emailDelivery,
    PickupScheduleService schedule,
    EmailBrand brand,
    PhoneNotices phones,
    StoreCalendar calendar,
    ShopStatus shop,
    TimeProvider clock,
    ILogger<PickupBroadcastService> logger)
{
    public bool IsEmailConfigured => emailDelivery is not UnconfiguredEmailDelivery;

    public static string NormalizeEmail(string email) => email.Trim().ToLowerInvariant();

    /// <summary>
    /// Puts an address on the list for news and offers. One that turned them off stays off when anyone could have typed it:
    /// the answer then has IsSubscribed off, and they have to confirm by email.
    /// </summary>
    /// <param name="byOwner">The owner adds it, because they asked.</param>
    /// <param name="mustConfirm">Someone typed it on the site, so a new address also starts off, unless it is their account's confirmed one.</param>
    public async Task<PickupSubscriber> SubscribeAsync(
        string email,
        string? userId = null,
        string? name = null,
        CancellationToken cancellationToken = default,
        bool byOwner = false,
        bool mustConfirm = false)
    {
        string normalized = NormalizeEmail(email);
        // Someone signed in can type another person's address, or have made the account with one. That one stays theirs.
        if (userId is not null && !await db.Users.AnyAsync(u => u.Id == userId && u.EmailConfirmed && u.Email!.ToLower() == normalized, cancellationToken))
        {
            userId = null;
        }

        PickupSubscriber? existing = await db.PickupSubscribers
            .FirstOrDefaultAsync(x => x.Email == normalized, cancellationToken);

        if (existing is not null)
        {
            if (!existing.IsSubscribed && userId is null && !byOwner)
            {
                return existing;
            }

            existing.IsSubscribed = true;
            existing.UnsubscribedAt = null;
            if (!string.IsNullOrWhiteSpace(userId))
            {
                existing.UserId = userId;
            }

            if (!string.IsNullOrWhiteSpace(name))
            {
                existing.Name = name.Trim();
            }

            await db.SaveChangesAsync(cancellationToken);
            return existing;
        }

        var subscriber = new PickupSubscriber
        {
            Email = normalized,
            UserId = userId,
            Name = string.IsNullOrWhiteSpace(name) ? null : name.Trim(),
            IsSubscribed = !mustConfirm || userId is not null,
            UnsubscribeToken = GenerateToken(),
            SubscribedAt = clock.GetUtcNow()
        };
        db.PickupSubscribers.Add(subscriber);
        await db.SaveChangesAsync(cancellationToken);
        return subscriber;
    }

    /// <summary>
    /// The news and offers switch in someone's account. Off only stops what goes to everyone. It isn't unsubscribing, so a
    /// promo the owner picks them for still reaches them. Until they confirm that the address is theirs, the choice waits;
    /// only what this account gets already can be stopped.
    /// </summary>
    public async Task SetUserSubscriptionAsync(IdentityUser user, bool subscribed, CancellationToken cancellationToken = default)
    {
        string userId = user.Id;
        string normalized = NormalizeEmail(user.Email ?? string.Empty);
        PickupSubscriber? existing = await db.PickupSubscribers
            .FirstOrDefaultAsync(x => x.Email == normalized, cancellationToken);

        PickupReminderChoice? choice = await db.PickupReminderChoices.FirstOrDefaultAsync(c => c.UserId == userId, cancellationToken);
        bool isTheirs = existing?.UserId == userId;
        if (!user.EmailConfirmed && !(isTheirs && (!subscribed || existing!.IsSubscribed)))
        {
            if (choice is null)
            {
                db.PickupReminderChoices.Add(choice = new PickupReminderChoice { UserId = userId });
            }

            choice.NewsOnceConfirmed = subscribed;
            await db.SaveChangesAsync(cancellationToken);
            return;
        }

        if (choice?.NewsOnceConfirmed is not null)
        {
            choice.NewsOnceConfirmed = null;
            await db.SaveChangesAsync(cancellationToken);
        }

        if (subscribed)
        {
            await SubscribeAsync(normalized, userId, null, cancellationToken);
            return;
        }

        if (existing is null)
        {
            // Remembered, so nobody can sign them up by typing their address.
            db.PickupSubscribers.Add(existing = new PickupSubscriber
            {
                Email = normalized, UnsubscribeToken = GenerateToken(), SubscribedAt = clock.GetUtcNow()
            });
        }

        existing.IsSubscribed = false;
        existing.UserId = userId;
        await db.SaveChangesAsync(cancellationToken);
    }

    public Task<bool> IsUnsubscribeLinkAsync(string? token, CancellationToken cancellationToken = default) =>
        db.PickupSubscribers.AnyAsync(x => token != null && x.UnsubscribeToken == token.Trim(), cancellationToken);

    /// <summary>For someone who unsubscribed and opened the link that asks whether they want back on.</summary>
    public async Task<bool> SubscribeByTokenAsync(string token, CancellationToken cancellationToken = default) =>
        !string.IsNullOrWhiteSpace(token) &&
        await db.PickupSubscribers.Where(x => x.UnsubscribeToken == token.Trim())
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.IsSubscribed, true).SetProperty(x => x.UnsubscribedAt, (DateTimeOffset?)null), cancellationToken) > 0;

    /// <summary>The owner stops someone's news: by email, and on the phones of the account with that address.</summary>
    public async Task StopNewsAsync(PickupSubscriber subscriber, CancellationToken cancellationToken = default)
    {
        await UnsubscribeByTokenAsync(subscriber.UnsubscribeToken, cancellationToken);
        if (await db.Users.Where(u => u.Email!.ToLower() == subscriber.Email).Select(u => u.Id).FirstOrDefaultAsync(cancellationToken) is { } userId)
        {
            await phones.SetNewsAsync(userId, false, cancellationToken);
        }
    }

    public async Task<bool> UnsubscribeByTokenAsync(string token, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(token) || token.Length > 64)
        {
            return false;
        }

        PickupSubscriber? subscriber = await db.PickupSubscribers
            .FirstOrDefaultAsync(x => x.UnsubscribeToken == token.Trim(), cancellationToken);
        if (subscriber is null)
        {
            return false;
        }

        subscriber.IsSubscribed = false;
        subscriber.UnsubscribedAt = clock.GetUtcNow();
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }

    /// <summary>Whether they pressed Unsubscribe, rather than only leaving news off.</summary>
    /// <summary>Whether an account gets news and offers by email. One that hasn't confirmed its address isn't told about a row that isn't its own.</summary>
    public Task<bool> IsSubscribedAsync(IdentityUser user, CancellationToken cancellationToken = default)
    {
        string normalized = NormalizeEmail(user.Email ?? string.Empty);
        return db.PickupSubscribers.AsNoTracking().AnyAsync(
            s => s.Email == normalized && s.IsSubscribed && (user.EmailConfirmed || s.UserId == user.Id), cancellationToken);
    }

    public Task<bool> HasUnsubscribedAsync(string? email, CancellationToken cancellationToken = default)
    {
        string normalized = NormalizeEmail(email ?? string.Empty);
        return db.PickupSubscribers.AsNoTracking().AnyAsync(s => s.Email == normalized && s.UnsubscribedAt != null, cancellationToken);
    }

    public async Task<bool> IsSubscribedAsync(string? email, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(email))
        {
            return false;
        }

        string normalized = NormalizeEmail(email);
        return await db.PickupSubscribers.AsNoTracking()
            .AnyAsync(x => x.Email == normalized && x.IsSubscribed, cancellationToken);
    }

    public async Task<(bool Success, string Message)> SendTestAsync(
        EmailDraft draft,
        string recipientEmail,
        string origin,
        CancellationToken cancellationToken = default)
    {
        if (!IsEmailConfigured)
        {
            return (false, "Email isn't set up yet, so the test wasn't sent. Ask whoever looks after the site to connect it.");
        }

        PickupDaySnapshot? pickupDay = draft.PickupDayId is { } id
            ? await schedule.GetPickupDayByIdAsync(id, cancellationToken)
            : null;
        string cleanOrigin = origin.TrimEnd('/');
        var recipient = new EmailRecipient(
            recipientEmail.Trim(),
            draft.IsForPaidCustomers ? $"{cleanOrigin}/Orders" : ShopUrl(cleanOrigin, draft, pickupDay),
            draft.IsForPaidCustomers ? null : $"{cleanOrigin}/Unsubscribe?token=preview",
            "test");

        try
        {
            await emailDelivery.SendAsync(
                Compose(draft, "[Test] " + draft.Subject.Trim(), pickupDay, cleanOrigin, recipient, await brand.GetLookAsync(cancellationToken)),
                cancellationToken);
            return (true, $"Test email sent to {recipientEmail.Trim()}.");
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to send test campaign email to {Recipient}", recipientEmail);
            return (false, "Could not send the test email. " + EmailDeliveryException.From(ex).Message);
        }
    }

    /// <summary>The finished email, for the owner to look at. Its pictures come from the site it is shown on.</summary>
    /// <param name="pickupDay">The date it is about, when that isn't saved yet.</param>
    public async Task<EmailPreview> PreviewAsync(EmailDraft draft, string origin, PickupDaySnapshot? pickupDay = null, CancellationToken cancellationToken = default)
    {
        pickupDay ??= draft.PickupDayId is { } id ? await schedule.GetPickupDayByIdAsync(id, cancellationToken) : null;
        EmailLook look = await brand.GetLookAsync(cancellationToken);
        string html = Compose(
            draft, draft.Subject, pickupDay, origin.TrimEnd('/'),
            new EmailRecipient(string.Empty, "#", draft.IsForPaidCustomers ? null : "#", "preview"),
            look with { LogoUrl = EmailBrand.LogoPath }).Html!;
        return EmailPreview.Of(html, NoticeOf(draft, pickupDay), NoticeOf(draft with { PhoneTitle = null, PhoneText = null }, pickupDay));
    }

    public async Task<CampaignSendResult> SendCampaignAsync(
        EmailDraft draft,
        string origin,
        CancellationToken cancellationToken = default)
    {
        PickupDaySnapshot? pickupDay = draft.PickupDayId is { } dayId
            ? await schedule.GetPickupDayByIdAsync(dayId, cancellationToken)
            : null;
        if (draft.IsForPaidCustomers && pickupDay is null)
        {
            throw new ArgumentException("Emailing paid customers needs a pickup date.", nameof(draft));
        }

        // A second click, or the page sent again after a slow answer, must not email everyone twice.
        EmailCampaign? latest = await db.EmailCampaigns.AsNoTracking().Where(c => c.Status != CampaignStatuses.Planned).OrderByDescending(c => c.Id).FirstOrDefaultAsync(cancellationToken);
        if (latest is not null && latest.Status != CampaignStatuses.Failed && (latest.RecipientCount > 0 || latest.PhoneCount > 0) &&
            clock.GetUtcNow() - latest.CreatedAt < JustNow &&
            (latest.Subject, latest.MessageBody, latest.Audience, latest.PickupDayId) == (draft.Subject.Trim(), draft.MessageBody.Trim(), draft.Audience, draft.PickupDayId) &&
            (latest.Headline, latest.Ending, latest.CtaLabel, latest.IncludeMenu, latest.IncludePickupInfo) == (draft.Headline.TrimToNull(), draft.Ending.TrimToNull(), draft.ActionLabel, draft.ShowMenu, draft.IncludePickupInfo))
        {
            return new CampaignSendResult(latest, true, true);
        }

        string cleanOrigin = origin.TrimEnd('/');
        List<EmailRecipient> recipients = await GetRecipientsAsync(draft, pickupDay, cleanOrigin, cancellationToken);

        var campaign = new EmailCampaign
        {
            Audience = draft.Audience,
            PickupDayId = draft.PickupDayId,
            Subject = draft.Subject.Trim(),
            Headline = string.IsNullOrWhiteSpace(draft.Headline) ? null : draft.Headline.Trim(),
            MessageBody = draft.MessageBody.Trim(),
            Ending = draft.Ending.TrimToNull(),
            PhoneTitle = draft.PhoneTitle.TrimToNull(),
            PhoneText = draft.PhoneText.TrimToNull(),
            AlsoPhones = draft.AlsoPhones,
            HeroImagePath = string.IsNullOrWhiteSpace(draft.HeroImagePath) ? null : draft.HeroImagePath.Trim(),
            CtaLabel = draft.ActionLabel,
            IncludeMenu = draft.ShowMenu,
            IncludePickupInfo = draft.IncludePickupInfo,
            SeasonKey = draft.SeasonKey,
            PromoCode = draft.Promo?.Code,
            RecipientCount = recipients.Count,
            CreatedAt = clock.GetUtcNow(),
            Status = CampaignStatuses.Draft
        };

        db.EmailCampaigns.Add(campaign);
        await db.SaveChangesAsync(cancellationToken);
        if (draft.AlsoPhones && IsEmailConfigured && phones.IsConfigured)
        {
            campaign.PhoneCount = await SendToPhonesAsync(draft, pickupDay);
            await db.SaveChangesAsync(cancellationToken);
        }

        if (recipients.Count == 0)
        {
            campaign.Status = CampaignStatuses.Sent;
            campaign.SentAt = clock.GetUtcNow();
            campaign.ErrorSummary = campaign.PhoneCount > 0 ? null : draft.IsForPaidCustomers
                ? "No paid orders for this pickup date at time of send."
                : "No active subscribers at time of send.";
            await db.SaveChangesAsync(cancellationToken);
            return new CampaignSendResult(campaign, IsEmailConfigured);
        }

        if (!IsEmailConfigured)
        {
            campaign.Status = CampaignStatuses.Failed;
            campaign.FailedCount = recipients.Count;
            campaign.ErrorSummary = "Email isn't set up yet, so nothing was sent.";
            await db.SaveChangesAsync(cancellationToken);
            return new CampaignSendResult(campaign, false);
        }

        await DeliverAsync(campaign, draft, pickupDay, cleanOrigin, recipients, cancellationToken);
        return new CampaignSendResult(campaign, true);
    }

    /// <summary>What an announcement looks like on a phone: the subject, and as much of the message as fits.</summary>
    private Task<int> SendToPhonesAsync(EmailDraft draft, PickupDaySnapshot? pickupDay) =>
        draft.IsForPaidCustomers
            ? phones.ToPaidCustomersAsync(pickupDay!.PickupDay.Date, NoticeOf(draft, pickupDay))
            : phones.ToCustomersAsync(NoticeOf(draft, pickupDay));

    private static PhoneNotice NoticeOf(EmailDraft draft, PickupDaySnapshot? pickupDay) => new(
        draft.PhoneTitle.TrimToNull() ?? draft.Headline.TrimToNull() ?? draft.Subject, draft.PhoneText.TrimToNull() ?? PhoneText(draft),
        draft.IsForPaidCustomers ? "/Orders" : ShopUrl(string.Empty, draft, pickupDay));

    /// <summary>A code matters more than the greeting where only a line or two fits.</summary>
    private static string PhoneText(EmailDraft draft) =>
        draft.Promo is { } promo ? CustomerEmails.PromoSummary(promo, draft.PromoBakes ?? []) : draft.MessageBody;

    private static readonly TimeSpan JustNow = TimeSpan.FromMinutes(5);

    /// <summary>Whether part of a mailing is still waiting to go out. One being sent right now is left alone.</summary>
    public bool CanSendRest(EmailCampaign campaign) =>
        campaign.Status is CampaignStatuses.PartialFailure or CampaignStatuses.Failed ||
        (campaign.Status == CampaignStatuses.Draft && clock.GetUtcNow() - campaign.CreatedAt > 2 * JustNow);

    /// <summary>
    /// Sends a mailing to everyone it hasn't reached yet, for when the day's sending limit ran out. Null when there is
    /// nothing left to do or its pickup date is gone.
    /// </summary>
    public async Task<CampaignSendResult?> SendRestAsync(int campaignId, string origin, CancellationToken cancellationToken = default)
    {
        EmailCampaign? campaign = await db.EmailCampaigns.Include(c => c.Deliveries).FirstOrDefaultAsync(c => c.Id == campaignId, cancellationToken);
        if (campaign is null || !CanSendRest(campaign))
        {
            return null;
        }

        if (!IsEmailConfigured)
        {
            return new CampaignSendResult(campaign, false);
        }

        var draft = new EmailDraft(
            campaign.Subject, campaign.Headline ?? campaign.Subject, campaign.MessageBody, campaign.PickupDayId, campaign.HeroImagePath,
            campaign.CtaLabel, campaign.IncludeMenu, campaign.IncludePickupInfo, campaign.Audience, SeasonKey: campaign.SeasonKey, Ending: campaign.Ending);
        if (campaign.SeasonKey is not null)
        {
            if ((await calendar.GetSeasonsAsync(cancellationToken)).On(calendar.Today)?.Key != campaign.SeasonKey)
            {
                return null; // Nobody wants a Christmas greeting in January.
            }

            (PromoCode? promo, List<Product> bakes) = await SeasonPromoAsync(campaign.PromoCode, cancellationToken);
            draft = draft with { Promo = promo, PromoBakes = bakes };
        }

        PickupDaySnapshot? pickupDay = draft.PickupDayId is { } dayId ? await schedule.GetPickupDayByIdAsync(dayId, cancellationToken) : null;
        if (draft.IsForPaidCustomers ? pickupDay is null : await WhyNotAsync(draft, pickupDay, cancellationToken) is not null)
        {
            return null; // Nobody to send it to, or nothing they could order.
        }

        // Only one click gets to send it.
        string was = campaign.Status;
        DateTimeOffset now = clock.GetUtcNow();
        if (await db.EmailCampaigns.Where(c => c.Id == campaignId && c.Status == was && c.CreatedAt == campaign.CreatedAt)
                .ExecuteUpdateAsync(s => s.SetProperty(c => c.Status, CampaignStatuses.Draft).SetProperty(c => c.CreatedAt, now), cancellationToken) == 0)
        {
            return null;
        }

        campaign.CreatedAt = now;
        campaign.Status = CampaignStatuses.Draft;
        db.Entry(campaign).State = EntityState.Unchanged; // as saved above, or a second partial send would look like no change
        string cleanOrigin = origin.TrimEnd('/');
        HashSet<string> reached = campaign.Deliveries.Select(d => NormalizeEmail(d.Email)).ToHashSet();
        List<EmailRecipient> rest = (await GetRecipientsAsync(draft, pickupDay, cleanOrigin, cancellationToken))
            .Where(r => !reached.Contains(NormalizeEmail(r.Email)))
            .ToList();
        campaign.RecipientCount = reached.Count + rest.Count;
        await DeliverAsync(campaign, draft, pickupDay, cleanOrigin, rest, cancellationToken);
        return new CampaignSendResult(campaign, true);
    }

    /// <summary>Why an announcement can't go out now, in words that follow "because". Without a date it can be about anything, so it always can.</summary>
    public async Task<string?> WhyNotAsync(EmailDraft draft, CancellationToken cancellationToken = default) => await WhyNotAsync(
        draft, draft.PickupDayId is { } id ? await schedule.GetPickupDayByIdAsync(id, cancellationToken) : null, cancellationToken);

    private async Task<string?> WhyNotAsync(EmailDraft draft, PickupDaySnapshot? pickupDay, CancellationToken cancellationToken) =>
        draft.IsForPaidCustomers || pickupDay is null ? null : await shop.WhyNotAsync(pickupDay.PickupDay.Date, cancellationToken);

    private async Task<List<EmailRecipient>> GetRecipientsAsync(
        EmailDraft draft, PickupDaySnapshot? pickupDay, string origin, CancellationToken cancellationToken)
    {
        if (!draft.IsForPaidCustomers)
        {
            return await GetSubscriberRecipientsAsync(origin, draft, pickupDay, cancellationToken);
        }

        DateOnly date = pickupDay!.PickupDay.Date;
        List<int> own = await db.Orders
            .Where(o => o.PickupDate == date && db.CustomRequests.Any(r => r.Id == o.CustomRequestId &&
                (r.ApprovedPickupWindow != null && r.ApprovedPickupWindow != "" || r.ApprovedPickupLocation != null && r.ApprovedPickupLocation != "")))
            .Select(o => o.Id)
            .ToListAsync(cancellationToken);
        return (await GetPaidCustomersAsync([date], cancellationToken, own))
            .Select(c => new EmailRecipient(c.Email, origin + c.OrderPath, null, $"order {c.OrderId}") { HasOwnPickup = own.Contains(c.OrderId) })
            .ToList();
    }

    /// <summary>Sends in batches and notes who was reached after each, so stopping halfway loses nothing.</summary>
    private async Task DeliverAsync(
        EmailCampaign campaign, EmailDraft draft, PickupDaySnapshot? pickupDay, string origin, List<EmailRecipient> recipients, CancellationToken cancellationToken)
    {
        EmailLook look = await brand.GetLookAsync(cancellationToken);
        EmailDeliveryException? problem = null;
        foreach (EmailRecipient[] batch in recipients.Chunk(ResendEmailDelivery.MaxBatchSize))
        {
            IReadOnlyList<EmailDeliveryException?> failures = await emailDelivery.SendAllAsync(
                batch.Select(r => Compose(draft, campaign.Subject, pickupDay, origin, r, look)).ToList(), cancellationToken);
            foreach ((EmailRecipient recipient, EmailDeliveryException? failure) in batch.Zip(failures))
            {
                if (failure is null)
                {
                    campaign.Deliveries.Add(new EmailCampaignDelivery { Email = recipient.Email });
                    continue;
                }

                problem ??= failure;
                logger.LogError(failure, "Campaign {CampaignId} failed for {Recipient}", campaign.Id, recipient.Source);
            }

            await db.SaveChangesAsync(cancellationToken);
            if (failures.All(f => f is not null))
            {
                break; // The limit is used up or the service is down, so the next batch would fail too.
            }
        }

        int sent = campaign.Deliveries.Count;
        int failed = campaign.RecipientCount - sent;
        campaign.SentCount = sent;
        campaign.FailedCount = failed;
        campaign.SentAt = clock.GetUtcNow();
        campaign.ErrorSummary = problem?.Message;
        campaign.Status = failed == 0
            ? CampaignStatuses.Sent
            : sent > 0
                ? CampaignStatuses.PartialFailure
                : CampaignStatuses.Failed;

        if (!draft.IsForPaidCustomers && draft.PickupDayId is { } linkedDayId && sent > 0)
        {
            PickupDay? trackedDay = await db.PickupDays.FindAsync([linkedDayId], cancellationToken);
            if (trackedDay is not null)
            {
                trackedDay.AnnouncementSentAt = clock.GetUtcNow();
            }
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>How many people a paid-customer email would reach for each date.</summary>
    public async Task<Dictionary<DateOnly, int>> CountPaidCustomersAsync(
        IReadOnlyCollection<DateOnly> pickupDates,
        CancellationToken cancellationToken = default) =>
        (await GetPaidCustomersAsync(pickupDates, cancellationToken))
        .CountBy(c => c.PickupDate)
        .ToDictionary();

    private sealed record PaidCustomer(DateOnly PickupDate, string Email, string OrderPath, int OrderId);

    /// <summary>Everyone with a paid, unrefunded order, once per pickup date and address.</summary>
    /// <param name="ownPickup">Orders with their own time or place. Someone who also has another order gets the email about that one.</param>
    private async Task<List<PaidCustomer>> GetPaidCustomersAsync(
        IReadOnlyCollection<DateOnly> pickupDates,
        CancellationToken cancellationToken,
        IReadOnlyCollection<int>? ownPickup = null)
    {
        List<Order> orders = await db.Orders.AsNoTracking()
            .Where(o => pickupDates.Contains(o.PickupDate) && o.PaymentStatus == PaymentStatuses.Paid)
            .OrderBy(o => o.Id)
            .ToListAsync(cancellationToken);
        Dictionary<int, (OrderCustomer Customer, string? GuestPath)> customers = await new OrderCustomers(db).FindWithLinksAsync(orders, cancellationToken);

        // Guests have no account to sign in to, so they get the private page for their order.
        return orders
            .OrderBy(o => ownPickup?.Contains(o.Id) == true)
            .Select(o => new PaidCustomer(o.PickupDate, customers[o.Id].Customer.Email ?? string.Empty, customers[o.Id].GuestPath ?? "/Orders", o.Id))
            .Where(c => c.Email.Length > 0)
            .DistinctBy(c => (c.PickupDate, NormalizeEmail(c.Email)))
            .ToList();
    }

    private async Task<List<EmailRecipient>> GetSubscriberRecipientsAsync(
        string origin,
        EmailDraft draft,
        PickupDaySnapshot? pickupDay,
        CancellationToken cancellationToken)
    {
        List<PickupSubscriber> subscribers = await db.PickupSubscribers.AsNoTracking()
            .Where(s => s.IsSubscribed)
            .OrderBy(s => s.Id)
            .ToListAsync(cancellationToken);
        return subscribers
            .Select(s => new EmailRecipient(
                s.Email,
                ShopUrl(origin, draft, pickupDay),
                $"{origin}/Unsubscribe?token={Uri.EscapeDataString(s.UnsubscribeToken)}",
                $"subscriber {s.Id}"))
            .ToList();
    }

    private static string ShopUrl(string origin, EmailDraft draft, PickupDaySnapshot? pickupDay) =>
        draft.CtaLabel is EmailDraft.RequestLabel or EmailDraft.OldRequestLabel ? $"{origin}/CustomRequest?reason=date" : CatalogUrl(origin, pickupDay);

    /// <summary>A season's code with the bakes it is for, or null once it stopped working.</summary>
    internal async Task<(PromoCode? Promo, List<Product> Bakes)> SeasonPromoAsync(string? code, CancellationToken cancellationToken)
    {
        DateOnly today = calendar.Today;
        PromoCode? promo = await db.PromoCodes.AsNoTracking()
            .FirstOrDefaultAsync(p => p.Code == code && p.IsActive && (p.ExpiresOn == null || p.ExpiresOn >= today), cancellationToken);
        if (promo is not null && !await schedule.CanUseAsync(promo, cancellationToken))
        {
            promo = null;
        }

        return (promo, promo is null || promo.BakeIds.Count == 0 ? [] : await db.Products.AsNoTracking().Where(p => promo.BakeIds.Contains(p.Id)).ToListAsync(cancellationToken));
    }

    private static string CatalogUrl(string origin, PickupDaySnapshot? pickupDay) =>
        pickupDay is null ? $"{origin}/Catalog" : $"{origin}/Catalog?date={pickupDay.PickupDay.Date:yyyy-MM-dd}";

    private static string PaidOrderNote(PickupDaySnapshot pickupDay) =>
        $"You're receiving this email because you have a paid Airbase Bakery order for pickup on {Format.WeekdayAndDay(pickupDay.PickupDay.Date)}.";

    /// <summary>Writes one announcement email. Also used for the owner's samples.</summary>
    internal static EmailMessage Compose(
        EmailDraft draft,
        string subject,
        PickupDaySnapshot? pickupDay,
        string origin,
        EmailRecipient recipient,
        EmailLook look) =>
        new(
            recipient.Email,
            subject,
            BuildEmailPlainText(draft, pickupDay, recipient),
            BuildEmailHtml(draft, pickupDay, origin, recipient, look));

    private static string BuildEmailHtml(
        EmailDraft draft,
        PickupDaySnapshot? pickupDay,
        string origin,
        EmailRecipient recipient,
        EmailLook look)
    {
        var body = new StringBuilder();
        if (!string.IsNullOrWhiteSpace(draft.MessageBody))
        {
            body.Append(EmailLayout.Paragraph(draft.MessageBody));
        }

        if (pickupDay is not null && draft.IncludePickupInfo && !recipient.HasOwnPickup)
        {
            PickupDay day = pickupDay.PickupDay;
            body.Append(EmailLayout.Pickup(
                "Pickup",
                Format.LongDate(day.Date),
                day.PickupWindow,
                day.Location,
                PickupPlace.MapUrl(day.Location),
                draft.IsForPaidCustomers ? day.Instructions : null, // how to find the place comes with an order
                draft.IsForPaidCustomers || day.OrderCutoffDate is not { } cutoff ? null : Format.WeekdayAndDay(cutoff)));
        }

        if (pickupDay is not null && draft.ShowMenu && pickupDay.Items.Count > 0)
        {
            body.Append(EmailLayout.Subheading("On the lineup", HowMuch(pickupDay)));
            body.Append(EmailLayout.Table(pickupDay.Items.Select(MenuRow)));
        }

        body.Append(draft.Promo is { } promo
            ? CustomerEmails.PromoBlock(promo, draft.PromoBakes ?? [], recipient.ActionUrl, draft.ActionLabel)
            : EmailLayout.Button(recipient.ActionUrl, draft.ActionLabel));
        if (!string.IsNullOrWhiteSpace(draft.Ending))
        {
            body.Append(EmailLayout.Paragraph(draft.Ending));
        }

        string? footer = recipient.UnsubscribeUrl is not null
            ? "You're receiving this email because you signed up for news and offers from Airbase Bakery.<br/>" + EmailLayout.Link(recipient.UnsubscribeUrl, "Unsubscribe")
            : pickupDay is null ? null : EmailLayout.Encode(PaidOrderNote(pickupDay));
        return EmailLayout.Render(
            look,
            string.IsNullOrWhiteSpace(draft.Headline) ? draft.Subject : draft.Headline,
            body.ToString(),
            footer,
            string.IsNullOrWhiteSpace(draft.HeroImagePath) ? null : $"{origin}/media/{Uri.EscapeDataString(draft.HeroImagePath)}",
            look.SeasonArt(draft.SeasonKey));
    }

    /// <summary>When, where and how long there is to order. How to find the place comes with an order, so only those who have one get it here. For the plain text; the email itself has the pickup card.</summary>
    private static List<(string Label, string Value)> FactsOf(EmailDraft draft, PickupDay day)
    {
        var facts = new List<(string Label, string Value)>
        {
            ("When", $"{Format.WeekdayAndDay(day.Date)}\n{day.PickupWindow}"),
            ("Where", day.Location)
        };
        if (draft.IsForPaidCustomers)
        {
            facts.Add(("Details", day.Instructions));
        }
        else if (day.OrderCutoffDate is { } cutoff)
        {
            facts.Add(("Order by", Format.WeekdayAndDay(cutoff)));
        }

        return facts.Where(f => !string.IsNullOrWhiteSpace(f.Value)).ToList();
    }

    /// <summary>How much there is, said once for the whole lineup. Null when nothing is limited.</summary>
    private static string? HowMuch(PickupDaySnapshot day)
    {
        if (day.Items is [var only])
        {
            return only is { IsSoldOut: false, RemainingStock: { } some } ? $"{some} available" : null;
        }

        int? total = day.PickupDay.MaxTotalRolls is null ? null : day.TotalRemaining;
        bool someHaveLess = day.Items.Any(i => i.Item.StockLimit is not null && !i.IsSoldOut && (total is null || i.RemainingStock < total));
        return (total > 0, someHaveLess) switch
        {
            (true, true) => $"{total} available in total. Certain bakes are more limited.",
            (true, false) => $"{total} available in total.",
            (false, true) => "Certain bakes are limited.",
            _ => null
        };
    }

    private static (string Label, string Value) MenuRow(PickupDayItemSnapshot item)
    {
        string price = $"{Format.Money(item.EffectiveUnitPriceCents)} each";
        return (item.IsSoldOut ? $"{item.Product.Name}\nSold out" : item.Product.Name,
            item.IsOnSale ? $"Sale {price} (was {Format.Money(item.Product.PriceCents)})" : price);
    }

    private static string BuildEmailPlainText(
        EmailDraft draft,
        PickupDaySnapshot? pickupDay,
        EmailRecipient recipient)
    {

        var lines = new List<string>
        {
            "AIRBASE BAKERY",
            string.IsNullOrWhiteSpace(draft.Headline) ? draft.Subject : draft.Headline,
            string.Empty
        };

        if (pickupDay is not null && draft.IncludePickupInfo && !recipient.HasOwnPickup)
        {
            lines.AddRange(FactsOf(draft, pickupDay.PickupDay).Select(f => $"{f.Label}: {f.Value.ReplaceLineEndings("\n").Trim().Replace("\n", ", ")}"));
            lines.Add(string.Empty);
        }

        if (!string.IsNullOrWhiteSpace(draft.MessageBody))
        {
            lines.Add(draft.MessageBody);
            lines.Add(string.Empty);
        }

        if (draft.Promo is { } promo)
        {
            lines.Add($"{promo.OfferFor(draft.PromoBakes ?? [])} with code {promo.Code}. {CustomerEmails.PromoRules(promo, draft.PromoBakes ?? [])}");
            lines.Add(string.Empty);
        }

        if (pickupDay is not null && draft.ShowMenu && pickupDay.Items.Count > 0)
        {
            lines.Add("On the lineup");
            if (HowMuch(pickupDay) is { } amount)
            {
                lines.Add(amount);
            }

            lines.AddRange(pickupDay.Items.Select(MenuRow).Select(row => $"- {row.Label.Replace("\n", " · ")}: {row.Value}"));
            lines.Add(string.Empty);
        }

        lines.Add($"{draft.ActionLabel}: {recipient.ActionUrl}");
        lines.Add(string.Empty);
        if (!string.IsNullOrWhiteSpace(draft.Ending))
        {
            lines.Add(draft.Ending);
            lines.Add(string.Empty);
        }

        if (recipient.UnsubscribeUrl is not null)
        {
            lines.Add($"Unsubscribe: {recipient.UnsubscribeUrl}");
        }
        else if (pickupDay is not null)
        {
            lines.Add(PaidOrderNote(pickupDay));
        }

        return string.Join("\n", lines);
    }

    private static string GenerateToken() =>
        Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant();
}
