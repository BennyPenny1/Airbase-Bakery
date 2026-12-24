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
                Compose(draft, "[Test] " + draft.Subject.Trim(), pickupDay, cleanOrigin, pickupInstructions, recipient),
                cancellationToken);
            return (true, $"Test email sent to {recipientEmail.Trim()}.");
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to send test campaign email to {Recipient}", recipientEmail);
            return (false, "Could not send test email. Check your email provider settings and server logs.");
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

        int sent = 0;
        int failed = 0;
        string? firstError = null;

        foreach (EmailRecipient recipient in recipients)
        {
            try
            {
                await emailDelivery.SendAsync(
                    Compose(draft, campaign.Subject, pickupDay, cleanOrigin, pickupInstructions, recipient),
                    cancellationToken);
                sent++;
            }
            catch (Exception ex)
            {
                failed++;
                firstError ??= "One or more emails failed to deliver; check server logs and email configuration.";
                logger.LogError(ex, "Campaign {CampaignId} failed for {Recipient}", campaign.Id, recipient.Source);
            }
        }

        campaign.SentCount = sent;
        campaign.FailedCount = failed;
        campaign.SentAt = clock.GetUtcNow();
        campaign.ErrorSummary = firstError;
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

    private static EmailMessage Compose(
        EmailDraft draft,
        string subject,
        PickupDaySnapshot? pickupDay,
        string origin,
        string? pickupInstructions,
        EmailRecipient recipient) =>
        new(
            recipient.Email,
            subject,
            BuildEmailPlainText(draft, pickupDay, pickupInstructions, recipient),
            BuildEmailHtml(draft, pickupDay, origin, pickupInstructions, recipient));

    private static string BuildEmailHtml(
        EmailDraft draft,
        PickupDaySnapshot? pickupDay,
        string origin,
        string? pickupInstructions,
        EmailRecipient recipient)
    {
        var usd = CultureInfo.GetCultureInfo("en-US");
        string headline = string.IsNullOrWhiteSpace(draft.Headline) ? draft.Subject : draft.Headline;

        var sb = new StringBuilder();
        sb.Append("""
            <!DOCTYPE html>
            <html lang="en">
            <head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"></head>
            <body style="margin:0;padding:0;background-color:#f4f6fa;font-family:-apple-system,BlinkMacSystemFont,'Segoe UI',Roboto,Helvetica,Arial,sans-serif;color:#172033;">
            <table role="presentation" width="100%" cellspacing="0" cellpadding="0" style="background-color:#f4f6fa;padding:28px 12px;">
              <tr><td align="center">
                <table role="presentation" width="600" cellspacing="0" cellpadding="0" style="max-width:600px;width:100%;background-color:#ffffff;border-radius:16px;overflow:hidden;border:1px solid #dce3ee;">
                  <tr>
                    <td style="background-color:#16284a;padding:22px 28px;color:#ffffff;">
                      <div style="font-family:Georgia,'Iowan Old Style',serif;font-size:22px;font-weight:700;letter-spacing:-0.01em;">Airbase Bakery</div>
                      <div style="font-size:12px;color:#c9d3de;margin-top:3px;">Faith · Family · Homemade cinnamon rolls</div>
                    </td>
                  </tr>
            """);

        if (!string.IsNullOrWhiteSpace(draft.HeroImagePath))
        {
            string heroUrl = $"{origin}/media/{Uri.EscapeDataString(draft.HeroImagePath)}";
            sb.Append($"""
                  <tr>
                    <td style="padding:0;">
                      <img src="{Encode(heroUrl)}" alt="{Encode(headline)}" width="600" style="display:block;width:100%;max-height:320px;object-fit:cover;border:0;" />
                    </td>
                  </tr>
            """);
        }

        sb.Append($"""
                  <tr>
                    <td style="padding:28px 28px 12px;">
                      <h1 style="margin:0 0 12px;font-family:Georgia,'Iowan Old Style',serif;font-size:26px;line-height:1.2;color:#16284a;">{Encode(headline)}</h1>
        """);

        if (pickupDay is not null && draft.IncludePickupInfo)
        {
            string dateText = pickupDay.PickupDay.Date.ToString("dddd, MMMM d, yyyy", usd);
            string windowText = string.IsNullOrWhiteSpace(pickupDay.PickupDay.PickupWindow)
                ? "Free local pickup"
                : pickupDay.PickupDay.PickupWindow;
            sb.Append($"""
                      <table role="presentation" width="100%" cellspacing="0" cellpadding="0" style="margin:0 0 18px;background-color:#f2f6fc;border:1px solid #d5e0f0;border-radius:12px;">
                        <tr>
                          <td style="padding:14px 16px;">
                            <div style="font-size:12px;font-weight:700;color:#24477e;margin-bottom:4px;">Pickup date</div>
                            <div style="font-size:17px;font-weight:700;color:#16284a;">{Encode(dateText)}</div>
                            <div style="font-size:14px;color:#526075;margin-top:2px;">{Encode(windowText)}</div>
            """);
            if (!draft.IsForPaidCustomers && pickupDay.PickupDay.OrderCutoffDate is { } cutoff)
            {
                sb.Append($"""<div style="font-size:13px;color:#526075;margin-top:4px;">Orders close {Encode(cutoff.ToString("dddd, MMMM d", usd))} (or while rolls last)</div>""");
            }

            if (!string.IsNullOrWhiteSpace(pickupInstructions))
            {
                sb.Append($"""<div style="font-size:13px;color:#526075;margin-top:6px;">{Encode(pickupInstructions)}</div>""");
            }

            sb.Append("</td></tr></table>");
        }

        if (!string.IsNullOrWhiteSpace(draft.MessageBody))
        {
            sb.Append($"""<div style="font-size:15px;line-height:1.65;color:#172033;white-space:pre-line;margin-bottom:22px;">{Encode(draft.MessageBody)}</div>""");
        }

        if (pickupDay is not null && draft.ShowMenu && pickupDay.Items.Count > 0)
        {
            sb.Append("""
                      <div style="font-size:14px;font-weight:700;color:#16284a;margin:0 0 10px;">On the lineup for this pickup</div>
                      <table role="presentation" width="100%" cellspacing="0" cellpadding="0" style="border-collapse:collapse;margin-bottom:22px;">
            """);
            foreach (PickupDayItemSnapshot item in pickupDay.Items)
            {
                string priceHtml = item.IsOnSale
                    ? $"<span style=\"background:#a01f25;color:#fff;font-size:11px;font-weight:700;padding:2px 6px;border-radius:999px;margin-right:6px;\">Sale</span><span style=\"text-decoration:line-through;color:#7b8798;margin-right:4px;\">{(item.Product.PriceCents / 100m).ToString("C", usd)}</span><strong>{(item.EffectiveUnitPriceCents / 100m).ToString("C", usd)}</strong>/roll"
                    : $"<strong>{(item.EffectiveUnitPriceCents / 100m).ToString("C", usd)}</strong>/roll";
                string stockText = item.IsSoldOut
                    ? "Sold out"
                    : (item.RemainingStock is int rem ? $"{rem} rolls available" : "Available") + (item.Item.MaxPerOrder is > 0 ? $" · max {item.Item.MaxPerOrder}/order" : string.Empty);

                sb.Append($"""
                        <tr>
                          <td style="padding:10px 0;border-bottom:1px solid #e6ecf4;">
                            <div style="font-size:15px;font-weight:700;color:#16284a;">{Encode(item.Product.Name)}</div>
                            <div style="font-size:13px;color:#526075;margin-top:2px;">{Encode(stockText)}</div>
                          </td>
                          <td align="right" style="padding:10px 0;border-bottom:1px solid #e6ecf4;font-size:14px;color:#16284a;white-space:nowrap;">
                            {priceHtml}
                          </td>
                        </tr>
                """);
            }

            sb.Append("</table>");
        }

        string footerHtml = recipient.UnsubscribeUrl is null
            ? pickupDay is null ? string.Empty : Encode(PaidOrderNote(pickupDay))
            : $"""
               You're receiving this email because you signed up for Airbase Bakery pickup date alerts.<br/>
               <a href="{Encode(recipient.UnsubscribeUrl)}" style="color:#24477e;text-decoration:underline;">Unsubscribe from pickup alerts</a>
               """;
        sb.Append($"""
                      <table role="presentation" cellspacing="0" cellpadding="0" style="margin:6px 0 12px;">
                        <tr>
                          <td style="border-radius:999px;background-color:#24477e;">
                            <a href="{Encode(recipient.ActionUrl)}" style="display:inline-block;padding:13px 26px;font-size:15px;font-weight:700;color:#ffffff;text-decoration:none;border-radius:999px;">{Encode(draft.ActionLabel)}</a>
                          </td>
                        </tr>
                      </table>
                    </td>
                  </tr>
                  <tr>
                    <td style="padding:18px 28px 24px;background-color:#f7f9fc;border-top:1px solid #e6ecf4;font-size:12px;color:#526075;line-height:1.5;">
                      {footerHtml}
                    </td>
                  </tr>
                </table>
              </td></tr>
            </table>
            </body>
            </html>
            """);

        return sb.ToString();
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
