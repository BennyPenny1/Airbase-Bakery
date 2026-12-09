using System.Globalization;
using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Email;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Options;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.Core.Services;

/// <summary>
/// Emails the owner about paid orders. At-least-once: each attempt is recorded, failures are kept
/// on the order and can be retried from the owner dashboard.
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
            $"{x.Quantity} x {x.ProductName} @ {(x.UnitPriceCents / 100m).ToString("C", usd)}");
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

        return new EmailMessage(to, $"Paid pickup order #{order.Id}", string.Join("\n\n", parts));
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