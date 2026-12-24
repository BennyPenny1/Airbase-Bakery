using System.Globalization;
using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Email;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Options;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.Core.Services;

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
            string to = options.Value.Owner ?? throw new InvalidOperationException("Email:Owner is not configured.");
            await email.SendAsync(Compose(order, to), cancellationToken);
            order.NotificationSentAt = clock.GetUtcNow();
            order.NotificationError = null;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Notification failed for order {OrderId}", order.Id);
            order.NotificationError = "Delivery failed; check server logs and email configuration.";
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

        string kindLabel = req.RequestType == CustomRequestTypes.CustomDate
            ? "Custom Pickup Date Request"
            : "Custom Bake Request";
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
        string kindLabel = req.RequestType == CustomRequestTypes.CustomDate
            ? "custom pickup date"
            : "custom bake";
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

        string? customerEmail = await db.Users.AsNoTracking()
            .Where(u => u.Id == order.CustomerId)
            .Select(u => u.Email)
            .FirstOrDefaultAsync(cancellationToken);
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

        string? customerEmail = await db.Users.AsNoTracking()
            .Where(u => u.Id == order.CustomerId)
            .Select(u => u.Email)
            .FirstOrDefaultAsync(cancellationToken);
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
