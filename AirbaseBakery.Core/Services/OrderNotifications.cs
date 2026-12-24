using System.Globalization;
using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Email;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Options;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.Core.Services;

public sealed record PromoEmailRecipient(string Email, string? Name, string? UnsubscribeToken = null);

/// <summary>How a promo mailing went; <paramref name="Error"/> is safe to show the owner.</summary>
public sealed record PromoEmailResult(int Sent, int Failed, string? Error);

/// <summary>
/// Sends targeted bakery notifications:
/// - Owner: new custom bake / custom date requests, paid custom orders, and pickup-window closed baking summaries
///   (never spams the owner for every individual regular pickup order).
/// - Customers: ready-for-pickup notices, custom order quote approvals/declines, and refund confirmations.
/// </summary>
public class OrderNotifications(
    StoreDbContext db,
    IEmailDelivery email,
    IOptions<EmailOptions> options,
    TimeProvider clock,
    OrderConfirmationService confirmations,
    ILogger<OrderNotifications> logger)
{
    public async Task SendAsync(int orderId, CancellationToken cancellationToken = default)
    {
        Order order = await db.Orders.Include(x => x.Items).SingleAsync(x => x.Id == orderId, cancellationToken);
        if (order.PaymentStatus != PaymentStatuses.Paid || order.NotificationSentAt != null)
        {
            return;
        }

        order.NotificationAttempts++;
        try
        {
            string? to = options.Value.Owner;
            if (string.IsNullOrWhiteSpace(to))
            {
                throw new EmailDeliveryException("Email:Owner is not set.");
            }

            await email.SendAsync(Compose(order, to), cancellationToken);
            order.NotificationSentAt = clock.GetUtcNow();
            order.NotificationError = null;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Notification failed for order {OrderId}", order.Id);
            order.NotificationError = EmailDeliveryException.From(ex).Message;
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>Notifies the owner immediately when a customer submits a Custom Bake or Custom Pickup Date request.</summary>
    public async Task<bool> SendCustomRequestSubmittedAsync(
        int customRequestId,
        string? adminUrl = null,
        CancellationToken cancellationToken = default)
    {
        string? ownerEmail = options.Value.Owner;
        if (string.IsNullOrWhiteSpace(ownerEmail))
        {
            return false;
        }

        CustomRequest? req = await db.CustomRequests.AsNoTracking()
            .FirstOrDefaultAsync(r => r.Id == customRequestId, cancellationToken);
        if (req is null)
        {
            return false;
        }

        string kindLabel = req.RequestType switch
        {
            CustomRequestTypes.CustomDate => "Custom Pickup Date Request",
            CustomRequestTypes.CatalogRequest => "Next Order Request",
            _ => "Custom Bake Request"
        };
        var parts = new List<string>
        {
            $"New {kindLabel} from {req.Name} ({req.Email})",
            req.ApproximateDate is { } d ? $"Requested date: {d:dddd, MMMM d, yyyy}" : "Requested date: flexible",
            $"Details:\n{req.Description}"
        };
        if (!string.IsNullOrWhiteSpace(adminUrl))
        {
            parts.Add($"Review & build quote:\n{adminUrl}");
        }

        try
        {
            await email.SendAsync(
                new EmailMessage(ownerEmail, $"New {kindLabel} from {req.Name}", string.Join("\n\n", parts)),
                cancellationToken);
            return true;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to notify owner of custom request {RequestId}", customRequestId);
            return false;
        }
    }

    /// <summary>Emails the customer when their custom bake or custom date request is approved with a fixed price to pay.</summary>
    public async Task<bool> SendCustomQuoteToCustomerAsync(
        int customRequestId,
        string quoteUrl,
        CancellationToken cancellationToken = default)
    {
        CustomRequest? req = await db.CustomRequests.AsNoTracking()
            .Include(r => r.Order)
            .ThenInclude(o => o!.Items)
            .FirstOrDefaultAsync(r => r.Id == customRequestId, cancellationToken);
        if (req?.Order is null || string.IsNullOrWhiteSpace(req.Email))
        {
            return false;
        }

        var usd = CultureInfo.GetCultureInfo("en-US");
        string kindLabel = req.RequestType switch
        {
            CustomRequestTypes.CustomDate => "custom pickup date",
            CustomRequestTypes.CatalogRequest => "next order",
            _ => "custom bake"
        };
        IEnumerable<string> lines = req.Order.Items.Select(x =>
            $"- {x.Quantity} x {x.ProductName} — {(x.GetLineTotalCents() / 100m).ToString("C", usd)}");

        var parts = new List<string>
        {
            $"Hi {req.Name},",
            $"Great news — your {kindLabel} request has been approved!",
            $"Pickup date: {req.Order.PickupDate:dddd, MMMM d, yyyy}" +
            (!string.IsNullOrWhiteSpace(req.ApprovedPickupWindow) ? $" ({req.ApprovedPickupWindow})" : string.Empty),
            $"Order items:\n{string.Join("\n", lines)}\nTotal: {(req.Order.TotalCents / 100m).ToString("C", usd)}"
        };
        if (!string.IsNullOrWhiteSpace(req.OwnerResponse))
        {
            parts.Add($"Note from Airbase Bakery:\n{req.OwnerResponse}");
        }

        if (req.PaymentCutoffDate is { } payCutoff)
        {
            parts.Add($"Payment cutoff date: {payCutoff:dddd, MMMM d, yyyy}. Unpaid requests are automatically cancelled after this date.");
        }

        parts.Add("Important: We only begin preparing your custom order once payment is confirmed. Please review and pay (or decline) here:\n" + quoteUrl);

        try
        {
            await email.SendAsync(
                new EmailMessage(req.Email, "Your Airbase Bakery custom order is approved — ready to pay!", string.Join("\n\n", parts)),
                cancellationToken);
            return true;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to send custom quote email for request {RequestId}", customRequestId);
            return false;
        }
    }

    /// <summary>Emails the customer if the owner declines their custom request.</summary>
    public async Task<bool> SendCustomDeclinedToCustomerAsync(
        int customRequestId,
        CancellationToken cancellationToken = default)
    {
        CustomRequest? req = await db.CustomRequests.AsNoTracking()
            .FirstOrDefaultAsync(r => r.Id == customRequestId, cancellationToken);
        if (req is null || string.IsNullOrWhiteSpace(req.Email))
        {
            return false;
        }

        var parts = new List<string>
        {
            $"Hi {req.Name},",
            "Thank you so much for reaching out to Airbase Bakery! Unfortunately, we aren't able to fit this custom request into our baking schedule right now."
        };
        if (!string.IsNullOrWhiteSpace(req.OwnerResponse))
        {
            parts.Add($"Message from Airbase Bakery:\n{req.OwnerResponse}");
        }

        parts.Add("We'd love to bake for you on one of our upcoming scheduled pickup dates!");

        try
        {
            await email.SendAsync(
                new EmailMessage(req.Email, "Update on your Airbase Bakery custom request", string.Join("\n\n", parts)),
                cancellationToken);
            return true;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to send custom decline email for request {RequestId}", customRequestId);
            return false;
        }
    }

    /// <summary>Sends the owner ONE summary email when a pickup date's order window closes.</summary>
    public async Task<bool> SendPickupCutoffSummaryAsync(
        int pickupDayId,
        string? plannerUrl = null,
        CancellationToken cancellationToken = default)
    {
        PickupDay? day = await db.PickupDays
            .Include(d => d.Items)
            .ThenInclude(i => i.Product)
            .FirstOrDefaultAsync(d => d.Id == pickupDayId, cancellationToken);
        if (day is null || day.CutoffNotificationSentAt != null)
        {
            return false;
        }

        string? ownerEmail = options.Value.Owner;
        if (string.IsNullOrWhiteSpace(ownerEmail))
        {
            return false;
        }

        List<Order> paidOrders = await db.Orders.AsNoTracking()
            .Include(o => o.Items)
            .Where(o => o.PickupDate == day.Date && o.PaymentStatus == PaymentStatuses.Paid)
            .ToListAsync(cancellationToken);

        var totals = paidOrders
            .SelectMany(o => o.Items)
            .GroupBy(i => i.ProductName)
            .Select(g => (Name: g.Key, Qty: g.Sum(x => x.Quantity)))
            .OrderByDescending(x => x.Qty)
            .ToList();

        var usd = CultureInfo.GetCultureInfo("en-US");
        long totalRevenue = paidOrders.Sum(o => o.TotalCents);
        var parts = new List<string>
        {
            $"Ordering is now closed for {day.Date:dddd, MMMM d, yyyy}" +
            (!string.IsNullOrWhiteSpace(day.Title) ? $" ({day.Title})" : string.Empty) + ".",
            $"Final count: {paidOrders.Count} paid order{(paidOrders.Count == 1 ? "" : "s")} · {totals.Sum(t => t.Qty)} total rolls · {(totalRevenue / 100m).ToString("C", usd)}"
        };
        if (totals.Count > 0)
        {
            parts.Add("Rolls to bake:\n" + string.Join("\n", totals.Select(t => $"- {t.Qty} x {t.Name}")));
        }

        if (!string.IsNullOrWhiteSpace(plannerUrl))
        {
            parts.Add($"Open your Bake Planner & shopping list:\n{plannerUrl}");
        }

        try
        {
            await email.SendAsync(
                new EmailMessage(ownerEmail, $"Orders closed for {day.Date:MMMM d} — final bake counts ready", string.Join("\n\n", parts)),
                cancellationToken);
            day.CutoffNotificationSentAt = clock.GetUtcNow();
            await db.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to send pickup cutoff summary for PickupDay {PickupDayId}", pickupDayId);
            return false;
        }
    }

    /// <summary>Emails the customer when their order is refunded.</summary>
    public async Task<bool> SendRefundConfirmationAsync(int orderId, CancellationToken cancellationToken = default)
    {
        Order? order = await db.Orders.AsNoTracking()
            .Include(o => o.Items)
            .FirstOrDefaultAsync(o => o.Id == orderId, cancellationToken);
        if (order is null)
        {
            return false;
        }

        (string? customerEmail, _, _) = await ResolveCustomerAsync(order, cancellationToken);
        if (string.IsNullOrWhiteSpace(customerEmail))
        {
            return false;
        }

        var usd = CultureInfo.GetCultureInfo("en-US");
        var parts = new List<string>
        {
            $"Your Airbase Bakery order #{order.Id} for {order.PickupDate:dddd, MMMM d, yyyy} has been refunded.",
            $"Refund amount: {(order.RefundedCents / 100m).ToString("C", usd)}",
            "Funds typically appear back on your original payment method within 5–10 business days."
        };
        if (!string.IsNullOrWhiteSpace(order.RefundReason))
        {
            parts.Add($"Note: {order.RefundReason}");
        }

        try
        {
            await email.SendAsync(
                new EmailMessage(customerEmail, $"Refund confirmation for Airbase Bakery order #{order.Id}", string.Join("\n\n", parts)),
                cancellationToken);
            return true;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to send refund confirmation for order {OrderId}", orderId);
            return false;
        }
    }

    /// <summary>Emails the customer when their order is marked ready for pickup. Returns true if sent.</summary>
    public async Task<bool> SendReadyForPickupAsync(int orderId, CancellationToken cancellationToken = default)
    {
        Order? order = await db.Orders.AsNoTracking()
            .Include(x => x.Items)
            .FirstOrDefaultAsync(x => x.Id == orderId && x.PaymentStatus == PaymentStatuses.Paid, cancellationToken);
        if (order is null)
        {
            return false;
        }

        (string? customerEmail, _, _) = await ResolveCustomerAsync(order, cancellationToken);
        if (string.IsNullOrWhiteSpace(customerEmail))
        {
            return false;
        }

        string? pickupInstructions = await db.SiteCopy.AsNoTracking()
            .OrderBy(x => x.Id)
            .Select(x => x.PickupInstructions)
            .FirstOrDefaultAsync(cancellationToken);

        try
        {
            await email.SendAsync(ComposeReadyForPickup(order, customerEmail, pickupInstructions), cancellationToken);
            return true;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Ready-for-pickup email failed for order {OrderId}", order.Id);
            return false;
        }
    }

    /// <summary>Emails the customer their official, tamper-proof order confirmation with verification code.</summary>
    public async Task<bool> SendCustomerOrderConfirmationAsync(
        int orderId,
        string? baseOrigin = null,
        CancellationToken cancellationToken = default)
    {
        Order? order = await db.Orders
            .Include(x => x.Items)
            .FirstOrDefaultAsync(x => x.Id == orderId && x.PaymentStatus == PaymentStatuses.Paid, cancellationToken);
        if (order is null || order.CustomerConfirmationSentAt != null)
        {
            return false;
        }

        (string? customerEmail, string? customerName, string? quoteToken) = await ResolveCustomerAsync(order, cancellationToken);
        if (string.IsNullOrWhiteSpace(customerEmail))
        {
            return false;
        }

        string code = await confirmations.EnsureConfirmationCodeAsync(order, cancellationToken);
        string? pickupInstructions = await db.SiteCopy.AsNoTracking()
            .OrderBy(x => x.Id)
            .Select(x => x.PickupInstructions)
            .FirstOrDefaultAsync(cancellationToken);

        var usd = CultureInfo.GetCultureInfo("en-US");
        string greeting = string.IsNullOrWhiteSpace(customerName) ? "Hi there," : $"Hi {customerName},";
        string confirmationUrl = string.IsNullOrWhiteSpace(baseOrigin)
            ? string.Empty
            : quoteToken is not null
                ? $"{baseOrigin.TrimEnd('/')}/CustomOrder/{Uri.EscapeDataString(quoteToken)}"
                : $"{baseOrigin.TrimEnd('/')}/Orders/Confirmation/{order.Id}";

        var textLines = new List<string>
        {
            greeting,
            $"Thank you! Your Airbase Bakery order #{order.Id} is confirmed.",
            $"CONFIRMATION CODE: {code}\n(Save this email and show your confirmation code at pickup as proof of purchase.)",
            $"Pickup date: {order.PickupDate:dddd, MMMM d, yyyy}"
        };

        string itemsText = string.Join("\n", order.Items.Select(x => $"- {x.Quantity} x {x.ProductName} — {(x.GetLineTotalCents() / 100m).ToString("C", usd)}"));
        textLines.Add($"Items:\n{itemsText}");
        if (order.DiscountCents > 0 && !string.IsNullOrWhiteSpace(order.PromoCode))
        {
            textLines.Add($"Promo ({order.PromoCode}): -{(order.DiscountCents / 100m).ToString("C", usd)}");
        }
        textLines.Add($"Total paid: {(order.TotalCents / 100m).ToString("C", usd)}");
        if (!string.IsNullOrWhiteSpace(pickupInstructions))
        {
            textLines.Add($"Pickup instructions:\n{pickupInstructions}");
        }
        if (!string.IsNullOrWhiteSpace(confirmationUrl))
        {
            textLines.Add($"View your pickup confirmation pass (with QR code) anytime:\n{confirmationUrl}");
        }

        string enc(string? s) => System.Net.WebUtility.HtmlEncode(s ?? string.Empty);
        string rowsHtml = string.Join(string.Empty, order.Items.Select(x =>
            $"<tr><td style=\"padding:8px 0;border-bottom:1px solid #d9d3c7;\">{x.Quantity} &times; {enc(x.ProductName)}</td>" +
            $"<td style=\"padding:8px 0;border-bottom:1px solid #d9d3c7;text-align:right;font-variant-numeric:tabular-nums;\">{enc((x.GetLineTotalCents() / 100m).ToString("C", usd))}</td></tr>"));
        string promoHtml = order.DiscountCents > 0 && !string.IsNullOrWhiteSpace(order.PromoCode)
            ? $"<tr><td style=\"padding:8px 0;border-bottom:1px solid #d9d3c7;color:#B87D3B;\">Promo ({enc(order.PromoCode)})</td><td style=\"padding:8px 0;border-bottom:1px solid #d9d3c7;text-align:right;color:#B87D3B;\">&minus;{enc((order.DiscountCents / 100m).ToString("C", usd))}</td></tr>"
            : string.Empty;
        string ctaHtml = string.IsNullOrWhiteSpace(confirmationUrl)
            ? string.Empty
            : $"<p style=\"margin:24px 0 0;\"><a href=\"{enc(confirmationUrl)}\" style=\"display:inline-block;padding:12px 20px;background:#1E324A;color:#F5F3EE;text-decoration:none;font-weight:700;letter-spacing:0.06em;text-transform:uppercase;font-size:13px;\">Open Pickup Confirmation &amp; QR Code</a></p>";
        string instrHtml = string.IsNullOrWhiteSpace(pickupInstructions)
            ? string.Empty
            : $"<div style=\"margin-top:20px;padding:12px 16px;border:1.5px solid #1E324A;background:#ECE7DD;font-size:14px;\"><strong>Pickup instructions</strong><br/>{enc(pickupInstructions).Replace("\n", "<br/>")}</div>";

        string html = $"""
            <div style="font-family:'Radio Canada Big',Arial,sans-serif;background:#F5F3EE;color:#1E324A;padding:28px;max-width:600px;margin:0 auto;border:1.5px solid #1E324A;">
              <p style="margin:0 0 6px;font-size:12px;letter-spacing:0.12em;text-transform:uppercase;color:#B87D3B;font-weight:700;">Airbase Bakery · Order Confirmed</p>
              <h1 style="margin:0 0 12px;font-size:26px;font-family:'Brygada 1918',Georgia,serif;">Order #{order.Id}</h1>
              <p style="margin:0 0 18px;font-size:15px;">{enc(greeting)} Thank you for your order! Your payment is confirmed.</p>
              <div style="padding:16px;border:1.5px solid #B87D3B;background:#EFE5D6;margin-bottom:20px;">
                <div style="font-size:11px;letter-spacing:0.12em;text-transform:uppercase;font-weight:700;color:#1E324A;">Verification Code</div>
                <div style="font-size:24px;font-weight:700;letter-spacing:0.08em;font-family:monospace;margin:4px 0 6px;">{enc(code)}</div>
                <div style="font-size:13px;"><strong>Save this confirmation</strong> and show it at pickup (or open it in My Orders) as proof of purchase.</div>
              </div>
              <p style="margin:0 0 12px;font-size:14px;"><strong>Pickup date:</strong> {enc(order.PickupDate.ToString("dddd, MMMM d, yyyy", CultureInfo.GetCultureInfo("en-US")))}</p>
              <table style="width:100%;border-collapse:collapse;font-size:14px;">
                {rowsHtml}
                {promoHtml}
                <tr><td style="padding:12px 0 0;font-weight:700;">Total paid</td><td style="padding:12px 0 0;text-align:right;font-weight:700;">{enc((order.TotalCents / 100m).ToString("C", usd))}</td></tr>
              </table>
              {instrHtml}
              {ctaHtml}
            </div>
            """;

        try
        {
            await email.SendAsync(
                new EmailMessage(customerEmail, $"Order #{order.Id} confirmed — code {code}", string.Join("\n\n", textLines), html),
                cancellationToken);
            order.CustomerConfirmationSentAt = clock.GetUtcNow();
            await db.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to send customer order confirmation for order {OrderId}", order.Id);
            return false;
        }
    }

    /// <summary>Re-sends order confirmations that failed (e.g. an email outage) for pickups that haven't happened yet.</summary>
    public async Task RetryUnsentConfirmationsAsync(
        DateOnly today,
        string? baseOrigin,
        CancellationToken cancellationToken = default)
    {
        if (email is UnconfiguredEmailDelivery)
        {
            return;
        }

        List<int> unsent = await db.Orders.AsNoTracking()
            .Where(o => o.PaymentStatus == PaymentStatuses.Paid &&
                        o.CustomerConfirmationSentAt == null &&
                        o.PickupDate >= today)
            .OrderBy(o => o.Id)
            .Select(o => o.Id)
            .Take(50)
            .ToListAsync(cancellationToken);
        foreach (int id in unsent)
        {
            await SendCustomerOrderConfirmationAsync(id, baseOrigin, cancellationToken);
        }
    }

    /// <summary>Finds who to email. Guests who paid a custom order have no account, so their request holds the details.</summary>
    private async Task<(string? Email, string? Name, string? QuoteToken)> ResolveCustomerAsync(
        Order order,
        CancellationToken cancellationToken)
    {
        string? accountEmail = await db.Users.AsNoTracking()
            .Where(u => u.Id == order.CustomerId)
            .Select(u => u.Email)
            .FirstOrDefaultAsync(cancellationToken);
        if (!string.IsNullOrWhiteSpace(accountEmail))
        {
            string? name = await db.CustomerProfiles.AsNoTracking()
                .Where(p => p.UserId == order.CustomerId)
                .Select(p => p.FullName)
                .FirstOrDefaultAsync(cancellationToken);
            return (accountEmail, name, null);
        }

        var guest = order.CustomRequestId is { } requestId
            ? await db.CustomRequests.AsNoTracking()
                .Where(r => r.Id == requestId)
                .Select(r => new { r.Email, r.Name, r.QuoteToken })
                .FirstOrDefaultAsync(cancellationToken)
            : null;
        return (guest?.Email, guest?.Name, guest?.QuoteToken);
    }

    /// <summary>Sends a promo code email. Recipients with an unsubscribe token get a one-click opt-out link.</summary>
    public async Task<PromoEmailResult> SendPromoEmailAsync(
        PromoCode promo,
        IReadOnlyList<PromoEmailRecipient> recipients,
        string subject,
        string bodyTemplate,
        string siteOrigin,
        CancellationToken cancellationToken = default)
    {
        var usd = CultureInfo.GetCultureInfo("en-US");
        string discountText = promo.PercentOff is { } pct
            ? $"{pct}% off"
            : promo.AmountOffCents is { } amt
                ? $"{(amt / 100m).ToString("C", usd)} off"
                : "a discount";
        string expiryText = promo.ExpiresOn is { } exp
            ? exp.ToString("MMMM d, yyyy", CultureInfo.GetCultureInfo("en-US"))
            : "no expiration date";

        string origin = siteOrigin.TrimEnd('/');
        string shopUrl = $"{origin}/Catalog";
        var messages = new List<EmailMessage>();
        foreach ((string toEmail, string? name, string? unsubscribeToken) in recipients.DistinctBy(r => r.Email, StringComparer.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(toEmail)) continue;
            string displayName = string.IsNullOrWhiteSpace(name) ? "friend" : name.Trim();
            string resolvedSubject = subject
                .Replace("{{Name}}", displayName, StringComparison.OrdinalIgnoreCase)
                .Replace("{{Code}}", promo.Code, StringComparison.OrdinalIgnoreCase)
                .Replace("{{Discount}}", discountText, StringComparison.OrdinalIgnoreCase)
                .Replace("{{Expiry}}", expiryText, StringComparison.OrdinalIgnoreCase);
            string resolvedBody = bodyTemplate
                .Replace("{{Name}}", displayName, StringComparison.OrdinalIgnoreCase)
                .Replace("{{Code}}", promo.Code, StringComparison.OrdinalIgnoreCase)
                .Replace("{{Discount}}", discountText, StringComparison.OrdinalIgnoreCase)
                .Replace("{{Expiry}}", expiryText, StringComparison.OrdinalIgnoreCase);

            string enc(string s) => System.Net.WebUtility.HtmlEncode(s);
            string? unsubscribeUrl = string.IsNullOrWhiteSpace(unsubscribeToken)
                ? null
                : $"{origin}/Unsubscribe?token={Uri.EscapeDataString(unsubscribeToken)}";
            string footerHtml = unsubscribeUrl is null
                ? "Don't want offers like this? Just reply and let us know."
                : $"<a href=\"{enc(unsubscribeUrl)}\" style=\"color:#1E324A;\">Unsubscribe</a>";
            string footerText = unsubscribeUrl is null
                ? "Don't want offers like this? Just reply and let us know."
                : $"Unsubscribe: {unsubscribeUrl}";
            string html = $"""
                <div style="font-family:'Radio Canada Big',Arial,sans-serif;background:#F5F3EE;color:#1E324A;padding:28px;max-width:600px;margin:0 auto;border:1.5px solid #1E324A;">
                  <p style="margin:0 0 6px;font-size:12px;letter-spacing:0.12em;text-transform:uppercase;color:#B87D3B;font-weight:700;">Airbase Bakery · Special Offer</p>
                  <p style="margin:0 0 18px;font-size:15px;line-height:1.55;">{enc(resolvedBody).Replace("\n", "<br/>")}</p>
                  <div style="padding:16px;border:1.5px dashed #B87D3B;background:#EFE5D6;margin-bottom:20px;text-align:center;">
                    <div style="font-size:11px;letter-spacing:0.12em;text-transform:uppercase;font-weight:700;">Promo code · {enc(discountText)}</div>
                    <div style="font-size:26px;font-weight:700;letter-spacing:0.1em;font-family:monospace;margin:6px 0;">{enc(promo.Code)}</div>
                    <div style="font-size:12px;">Valid through: {enc(expiryText)}</div>
                  </div>
                  <p style="margin:0;"><a href="{enc(shopUrl)}" style="display:inline-block;padding:12px 20px;background:#1E324A;color:#F5F3EE;text-decoration:none;font-weight:700;letter-spacing:0.06em;text-transform:uppercase;font-size:13px;">Shop Pickup Lineup</a></p>
                  <p style="margin:18px 0 0;font-size:12px;color:#4B5D73;">{footerHtml}</p>
                </div>
                """;
            messages.Add(new EmailMessage(toEmail, resolvedSubject, resolvedBody + $"\n\nCode: {promo.Code}\nShop: {shopUrl}\n\n{footerText}", html));
        }

        IReadOnlyList<EmailDeliveryException?> failures = await email.SendAllAsync(messages, cancellationToken);
        foreach ((EmailMessage message, EmailDeliveryException? failure) in messages.Zip(failures))
        {
            if (failure is not null)
            {
                logger.LogWarning(failure, "Failed to send promo email for {PromoCode} to {Recipient}", promo.Code, message.To);
            }
        }

        int failed = failures.Count(f => f is not null);
        return new PromoEmailResult(messages.Count - failed, failed, failures.FirstOrDefault(f => f is not null)?.Message);
    }

    private static EmailMessage Compose(Order order, string to)
    {
        var usd = CultureInfo.GetCultureInfo("en-US");
        IEnumerable<string> lines = order.Items.Select(x =>
        {
            long lineTotal = x.GetLineTotalCents();
            return lineTotal != (long)x.UnitPriceCents * x.Quantity
                ? $"{x.Quantity} x {x.ProductName} — {(lineTotal / 100m).ToString("C", usd)}"
                : $"{x.Quantity} x {x.ProductName} @ {(x.UnitPriceCents / 100m).ToString("C", usd)}";
        });
        var parts = new List<string>
        {
            $"Pickup: {order.PickupDate:dddd d MMMM yyyy}",
            string.Join("\n", lines)
        };
        if (order.DiscountCents > 0 && !string.IsNullOrWhiteSpace(order.PromoCode))
        {
            parts.Add($"Promo ({order.PromoCode}): -{(order.DiscountCents / 100m).ToString("C", usd)}");
        }

        parts.Add($"Total: {(order.TotalCents / 100m).ToString("C", usd)}");
        if (!string.IsNullOrWhiteSpace(order.CustomerNotes))
        {
            parts.Add($"Customer notes:\n{order.CustomerNotes}");
        }

        string subject = order.IsCustomOrder
            ? $"Paid custom order #{order.Id} — ready to bake!"
            : $"Paid pickup order #{order.Id}";
        return new EmailMessage(to, subject, string.Join("\n\n", parts));
    }

    private static EmailMessage ComposeReadyForPickup(Order order, string to, string? pickupInstructions)
    {
        IEnumerable<string> lines = order.Items.Select(x => $"- {x.Quantity} x {x.ProductName}");
        var parts = new List<string>
        {
            $"Good news! Your Airbase Bakery order #{order.Id} is ready for pickup.",
            $"Pickup date: {order.PickupDate:dddd, MMMM d, yyyy}",
            $"Items:\n{string.Join("\n", lines)}"
        };
        if (!string.IsNullOrWhiteSpace(pickupInstructions))
        {
            parts.Add($"Pickup instructions:\n{pickupInstructions}");
        }

        parts.Add("Thank you for ordering from Airbase Bakery!");
        return new EmailMessage(to, $"Your Airbase Bakery order #{order.Id} is ready for pickup!", string.Join("\n\n", parts));
    }
}
