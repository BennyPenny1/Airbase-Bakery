using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Email;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Options;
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
    string Audience = CampaignAudiences.Subscribers)
{
    public bool IsForPaidCustomers => Audience == CampaignAudiences.PaidCustomers;

    /// <summary>People who already paid get news about their order, not the lineup to buy from.</summary>
    public bool ShowMenu => IncludeMenu && !IsForPaidCustomers;

    public string ActionLabel => !string.IsNullOrWhiteSpace(CtaLabel)
        ? CtaLabel.Trim()
        : IsForPaidCustomers ? "View my order" : "Reserve your rolls";
}

/// <summary>One address and the links that are personal to it. <c>Source</c> identifies it in logs.</summary>
public sealed record EmailRecipient(string Email, string ActionUrl, string? UnsubscribeUrl, string Source);

public sealed record CampaignSendResult(EmailCampaign Campaign, bool EmailConfigured);

/// <summary>
/// Manages pickup-date notification subscribers, composes rich HTML/plain-text pickup drop emails,
/// and sends announcements + test previews via <see cref="IEmailDelivery"/>.
/// </summary>
public class PickupBroadcastService(
    StoreDbContext db,
    IEmailDelivery emailDelivery,
    PickupScheduleService schedule,
    IOptions<EmailOptions> emailOptions,
    EmailBrand brand,
    TimeProvider clock,
    ILogger<PickupBroadcastService> logger)
{
    public bool IsEmailConfigured => emailDelivery is not UnconfiguredEmailDelivery;

    public static string NormalizeEmail(string email) => email.Trim().ToLowerInvariant();

    public async Task<PickupSubscriber> SubscribeAsync(
        string email,
        string? userId = null,
        string? name = null,
        CancellationToken cancellationToken = default)
    {
        string normalized = NormalizeEmail(email);
        PickupSubscriber? existing = await db.PickupSubscribers
            .FirstOrDefaultAsync(x => x.Email == normalized, cancellationToken);

        if (existing is not null)
        {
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
            IsSubscribed = true,
            UnsubscribeToken = GenerateToken(),
            SubscribedAt = clock.GetUtcNow()
        };
        db.PickupSubscribers.Add(subscriber);
        await db.SaveChangesAsync(cancellationToken);
        return subscriber;
    }

    public async Task SetUserSubscriptionAsync(
        string userId,
        string email,
        bool subscribed,
        CancellationToken cancellationToken = default)
    {
        string normalized = NormalizeEmail(email);
        PickupSubscriber? existing = await db.PickupSubscribers
            .FirstOrDefaultAsync(x => x.UserId == userId || x.Email == normalized, cancellationToken);

        if (subscribed)
        {
            await SubscribeAsync(normalized, userId, null, cancellationToken);
            return;
        }

        if (existing is not null)
        {
            existing.IsSubscribed = false;
            existing.UnsubscribedAt = clock.GetUtcNow();
            if (string.IsNullOrEmpty(existing.UserId))
            {
                existing.UserId = userId;
            }

            await db.SaveChangesAsync(cancellationToken);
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

    public Task<int> GetActiveSubscriberCountAsync(CancellationToken cancellationToken = default) =>
        db.PickupSubscribers.AsNoTracking().CountAsync(x => x.IsSubscribed, cancellationToken);

    public async Task<(bool Success, string Message)> SendTestAsync(
        EmailDraft draft,
        string recipientEmail,
        string origin,
        CancellationToken cancellationToken = default)
    {
        if (!IsEmailConfigured)
        {
            return (false, "Email sending is not configured yet (set Email:Provider in settings). Your preview above shows exactly what will be sent once connected.");
        }

        PickupDaySnapshot? pickupDay = draft.PickupDayId is { } id
            ? await schedule.GetPickupDayByIdAsync(id, cancellationToken)
            : null;
        string? pickupInstructions = await GetPickupInstructionsAsync(cancellationToken);
        string cleanOrigin = origin.TrimEnd('/');
        var recipient = new EmailRecipient(
            recipientEmail.Trim(),
            draft.IsForPaidCustomers ? $"{cleanOrigin}/Orders" : CatalogUrl(cleanOrigin, pickupDay),
            draft.IsForPaidCustomers ? null : $"{cleanOrigin}/Unsubscribe?token=preview",
            "test");

        try
        {
            await emailDelivery.SendAsync(
                Compose(draft, "[Test] " + draft.Subject.Trim(), pickupDay, cleanOrigin, pickupInstructions, recipient, await brand.GetLogoUrlAsync(cancellationToken)),
                cancellationToken);
            return (true, $"Test email sent to {recipientEmail.Trim()}.");
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to send test campaign email to {Recipient}", recipientEmail);
            return (false, "Could not send the test email. " + EmailDeliveryException.From(ex).Message);
        }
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

        string cleanOrigin = origin.TrimEnd('/');
        List<EmailRecipient> recipients = draft.IsForPaidCustomers
            ? (await GetPaidCustomersAsync([pickupDay!.PickupDay.Date], cancellationToken))
                .Select(c => new EmailRecipient(c.Email, cleanOrigin + c.OrderPath, null, $"order {c.OrderId}"))
                .ToList()
            : await GetSubscriberRecipientsAsync(cleanOrigin, pickupDay, cancellationToken);
        string? pickupInstructions = await GetPickupInstructionsAsync(cancellationToken);

        var campaign = new EmailCampaign
        {
            Audience = draft.Audience,
            PickupDayId = draft.PickupDayId,
            Subject = draft.Subject.Trim(),
            Headline = string.IsNullOrWhiteSpace(draft.Headline) ? null : draft.Headline.Trim(),
            MessageBody = draft.MessageBody.Trim(),
            HeroImagePath = string.IsNullOrWhiteSpace(draft.HeroImagePath) ? null : draft.HeroImagePath.Trim(),
            CtaLabel = draft.ActionLabel,
            IncludeMenu = draft.ShowMenu,
            IncludePickupInfo = draft.IncludePickupInfo,
            RecipientCount = recipients.Count,
            CreatedAt = clock.GetUtcNow(),
            Status = CampaignStatuses.Draft
        };

        db.EmailCampaigns.Add(campaign);
        await db.SaveChangesAsync(cancellationToken);

        if (recipients.Count == 0)
        {
            campaign.Status = CampaignStatuses.Sent;
            campaign.SentAt = clock.GetUtcNow();
            campaign.ErrorSummary = draft.IsForPaidCustomers
                ? "No paid orders for this pickup date at time of send."
                : "No active subscribers at time of send.";
            await db.SaveChangesAsync(cancellationToken);
            return new CampaignSendResult(campaign, IsEmailConfigured);
        }

        if (!IsEmailConfigured)
        {
            campaign.Status = CampaignStatuses.Failed;
            campaign.FailedCount = recipients.Count;
            campaign.ErrorSummary = "Email delivery is not configured (set Email:Provider). Campaign saved in history.";
            await db.SaveChangesAsync(cancellationToken);
            return new CampaignSendResult(campaign, false);
        }

        string? logoUrl = await brand.GetLogoUrlAsync(cancellationToken);
        IReadOnlyList<EmailDeliveryException?> failures = await emailDelivery.SendAllAsync(
            recipients
                .Select(r => Compose(draft, campaign.Subject, pickupDay, cleanOrigin, pickupInstructions, r, logoUrl))
                .ToList(),
            cancellationToken);
        foreach ((EmailRecipient recipient, EmailDeliveryException? failure) in recipients.Zip(failures))
        {
            if (failure is not null)
            {
                logger.LogError(failure, "Campaign {CampaignId} failed for {Recipient}", campaign.Id, recipient.Source);
            }
        }

        int failed = failures.Count(f => f is not null);
        int sent = recipients.Count - failed;

        campaign.SentCount = sent;
        campaign.FailedCount = failed;
        campaign.SentAt = clock.GetUtcNow();
        campaign.ErrorSummary = failures.FirstOrDefault(f => f is not null)?.Message;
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
        return new CampaignSendResult(campaign, true);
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
    private async Task<List<PaidCustomer>> GetPaidCustomersAsync(
        IReadOnlyCollection<DateOnly> pickupDates,
        CancellationToken cancellationToken)
    {
        var orders = await db.Orders.AsNoTracking()
            .Where(o => pickupDates.Contains(o.PickupDate) && o.PaymentStatus == PaymentStatuses.Paid)
            .OrderBy(o => o.Id)
            .Select(o => new
            {
                o.Id,
                o.PickupDate,
                AccountEmail = db.Users.Where(u => u.Id == o.CustomerId).Select(u => u.Email).FirstOrDefault(),
                Guest = db.CustomRequests.Where(r => r.Id == o.CustomRequestId)
                    .Select(r => new { r.Email, r.QuoteToken })
                    .FirstOrDefault()
            })
            .ToListAsync(cancellationToken);

        // Guests have no account to sign in to, so they get the private page for their custom order.
        return orders
            .Select(o => !string.IsNullOrWhiteSpace(o.AccountEmail)
                ? new PaidCustomer(o.PickupDate, o.AccountEmail.Trim(), "/Orders", o.Id)
                : new PaidCustomer(
                    o.PickupDate,
                    o.Guest?.Email.Trim() ?? string.Empty,
                    o.Guest?.QuoteToken is { } token ? $"/CustomOrder/{Uri.EscapeDataString(token)}" : "/Orders",
                    o.Id))
            .Where(c => c.Email.Length > 0)
            .DistinctBy(c => (c.PickupDate, NormalizeEmail(c.Email)))
            .ToList();
    }

    private async Task<List<EmailRecipient>> GetSubscriberRecipientsAsync(
        string origin,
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
                CatalogUrl(origin, pickupDay),
                $"{origin}/Unsubscribe?token={Uri.EscapeDataString(s.UnsubscribeToken)}",
                $"subscriber {s.Id}"))
            .ToList();
    }

    private Task<string?> GetPickupInstructionsAsync(CancellationToken cancellationToken) =>
        db.SiteCopy.AsNoTracking()
            .OrderBy(x => x.Id)
            .Select(x => x.PickupInstructions)
            .FirstOrDefaultAsync(cancellationToken);

    public async Task<bool> SendContactNotificationAsync(
        ContactMessage message,
        CancellationToken cancellationToken = default)
    {
        db.ContactMessages.Add(message);
        await db.SaveChangesAsync(cancellationToken);

        string? ownerEmail = emailOptions.Value.Owner;
        if (!IsEmailConfigured || string.IsNullOrWhiteSpace(ownerEmail))
        {
            return false;
        }

        string plain = $"""
            New message from the Airbase Bakery contact page

            From: {message.Name} ({message.Email})
            Topic: {message.Topic}

            {message.Message}
            """;

        string html = $"""
            <div style="font-family:-apple-system,BlinkMacSystemFont,'Segoe UI',Roboto,sans-serif;max-width:560px;margin:0 auto;padding:24px;color:#172033;">
              <h2 style="margin:0 0 12px;color:#16284a;">New Contact Message</h2>
              <p style="margin:0 0 6px;"><strong>From:</strong> {Encode(message.Name)} ({Encode(message.Email)})</p>
              <p style="margin:0 0 16px;"><strong>Topic:</strong> {Encode(message.Topic)}</p>
              <div style="background:#f7f9fc;border:1px solid #d5dde7;border-radius:12px;padding:16px;white-space:pre-line;line-height:1.5;">{Encode(message.Message)}</div>
            </div>
            """;

        try
        {
            await emailDelivery.SendAsync(
                new EmailMessage(ownerEmail, $"Contact message ({message.Topic}) from {message.Name}", plain, html),
                cancellationToken);
            return true;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Could not email owner about contact message {MessageId}", message.Id);
            return false;
        }
    }

    private static string CatalogUrl(string origin, PickupDaySnapshot? pickupDay) =>
        pickupDay is null ? $"{origin}/Catalog" : $"{origin}/Catalog?date={pickupDay.PickupDay.Date:yyyy-MM-dd}";

    private static string PaidOrderNote(PickupDaySnapshot pickupDay) =>
        $"You're receiving this email because you have a paid Airbase Bakery order for pickup on {pickupDay.PickupDay.Date.ToString("dddd, MMMM d", CultureInfo.GetCultureInfo("en-US"))}.";

    private static readonly CultureInfo Us = CultureInfo.GetCultureInfo("en-US");

    /// <summary>Writes one announcement email. Also used for the owner's samples.</summary>
    internal static EmailMessage Compose(
        EmailDraft draft,
        string subject,
        PickupDaySnapshot? pickupDay,
        string origin,
        string? pickupInstructions,
        EmailRecipient recipient,
        string? logoUrl) =>
        new(
            recipient.Email,
            subject,
            BuildEmailPlainText(draft, pickupDay, pickupInstructions, recipient),
            BuildEmailHtml(draft, pickupDay, origin, pickupInstructions, recipient, logoUrl));

    private static string BuildEmailHtml(
        EmailDraft draft,
        PickupDaySnapshot? pickupDay,
        string origin,
        string? pickupInstructions,
        EmailRecipient recipient,
        string? logoUrl)
    {
        var body = new StringBuilder();
        if (pickupDay is not null && draft.IncludePickupInfo)
        {
            PickupDay day = pickupDay.PickupDay;
            var details = new List<string>
            {
                day.Date.ToString("dddd, MMMM d, yyyy", Us),
                string.IsNullOrWhiteSpace(day.PickupWindow) ? "Free local pickup" : day.PickupWindow
            };
            if (!draft.IsForPaidCustomers && day.OrderCutoffDate is { } cutoff)
            {
                details.Add($"Orders close {cutoff.ToString("dddd, MMMM d", Us)} (or while rolls last)");
            }

            if (!string.IsNullOrWhiteSpace(pickupInstructions))
            {
                details.Add(pickupInstructions);
            }

            body.Append(EmailLayout.Note("Pickup date", string.Join("\n", details)));
        }

        if (!string.IsNullOrWhiteSpace(draft.MessageBody))
        {
            body.Append(EmailLayout.Paragraph(draft.MessageBody));
        }

        if (pickupDay is not null && draft.ShowMenu && pickupDay.Items.Count > 0)
        {
            body.Append("<p style=\"margin:0 0 4px;font-weight:700;\">On the lineup for this pickup</p>");
            body.Append(EmailLayout.Table(pickupDay.Items.Select(MenuRow)));
        }

        body.Append(EmailLayout.Button(recipient.ActionUrl, draft.ActionLabel));

        string? footer = recipient.UnsubscribeUrl is not null
            ? "You're receiving this email because you signed up for Airbase Bakery pickup date alerts.<br/>" +
              EmailLayout.Link(recipient.UnsubscribeUrl, "Unsubscribe from pickup alerts")
            : pickupDay is null ? null : EmailLayout.Encode(PaidOrderNote(pickupDay));
        return EmailLayout.Render(
            logoUrl,
            string.IsNullOrWhiteSpace(draft.Headline) ? draft.Subject : draft.Headline,
            body.ToString(),
            footer,
            string.IsNullOrWhiteSpace(draft.HeroImagePath) ? null : $"{origin}/media/{Uri.EscapeDataString(draft.HeroImagePath)}");
    }

    private static (string Label, string Value) MenuRow(PickupDayItemSnapshot item)
    {
        string stock = item.IsSoldOut ? "Sold out" : item.RemainingStock is int left ? $"{left} rolls available" : "Available";
        string limit = !item.IsSoldOut && item.Item.MaxPerOrder is > 0 ? $" · max {item.Item.MaxPerOrder}/order" : string.Empty;
        string price = $"{(item.EffectiveUnitPriceCents / 100m).ToString("C", Us)}/roll";
        return ($"{item.Product.Name}\n{stock}{limit}",
            item.IsOnSale ? $"Sale {price} (was {(item.Product.PriceCents / 100m).ToString("C", Us)})" : price);
    }

    private static string BuildEmailPlainText(
        EmailDraft draft,
        PickupDaySnapshot? pickupDay,
        string? pickupInstructions,
        EmailRecipient recipient)
    {
        var usd = CultureInfo.GetCultureInfo("en-US");

        var lines = new List<string>
        {
            "AIRBASE BAKERY",
            string.IsNullOrWhiteSpace(draft.Headline) ? draft.Subject : draft.Headline,
            string.Empty
        };

        if (pickupDay is not null && draft.IncludePickupInfo)
        {
            lines.Add($"Pickup date: {pickupDay.PickupDay.Date.ToString("dddd, MMMM d, yyyy", usd)}");
            if (!string.IsNullOrWhiteSpace(pickupDay.PickupDay.PickupWindow))
            {
                lines.Add($"Pickup window: {pickupDay.PickupDay.PickupWindow}");
            }

            if (!draft.IsForPaidCustomers && pickupDay.PickupDay.OrderCutoffDate is { } cutoff)
            {
                lines.Add($"Orders close: {cutoff.ToString("dddd, MMMM d", usd)}");
            }

            if (!string.IsNullOrWhiteSpace(pickupInstructions))
            {
                lines.Add($"Pickup info: {pickupInstructions}");
            }

            lines.Add(string.Empty);
        }

        if (!string.IsNullOrWhiteSpace(draft.MessageBody))
        {
            lines.Add(draft.MessageBody);
            lines.Add(string.Empty);
        }

        if (pickupDay is not null && draft.ShowMenu && pickupDay.Items.Count > 0)
        {
            lines.Add("On the lineup:");
            foreach (PickupDayItemSnapshot item in pickupDay.Items)
            {
                string saleNote = item.IsOnSale
                    ? $" (SALE! Was {(item.Product.PriceCents / 100m).ToString("C", usd)})"
                    : string.Empty;
                string availText = item.RemainingStock is int rem ? $"{rem} available" : "available";
                lines.Add($"- {item.Product.Name}: {(item.EffectiveUnitPriceCents / 100m).ToString("C", usd)}/roll{saleNote} — {availText}");
            }

            lines.Add(string.Empty);
        }

        lines.Add($"{draft.ActionLabel}: {recipient.ActionUrl}");
        lines.Add(string.Empty);
        if (recipient.UnsubscribeUrl is not null)
        {
            lines.Add($"Unsubscribe from pickup alerts: {recipient.UnsubscribeUrl}");
        }
        else if (pickupDay is not null)
        {
            lines.Add(PaidOrderNote(pickupDay));
        }

        return string.Join("\n", lines);
    }

    private static string Encode(string value) => WebUtility.HtmlEncode(value);

    private static string GenerateToken() =>
        Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant();
}
