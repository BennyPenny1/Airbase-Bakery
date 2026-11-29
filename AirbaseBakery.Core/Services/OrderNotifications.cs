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

    private static EmailMessage Compose(Order order, string to)
    {
        var usd = CultureInfo.GetCultureInfo("en-US");
        IEnumerable<string> lines = order.Items.Select(x =>
            $"{x.Quantity} x {x.ProductName} @ {(x.UnitPriceCents / 100m).ToString("C", usd)}");
        string body =
            $"Pickup: {order.PickupDate:dddd d MMMM yyyy}\n\n{string.Join("\n", lines)}\n\nTotal: {(order.TotalCents / 100m).ToString("C", usd)}";
        return new EmailMessage(to, $"Paid pickup order #{order.Id}", body);
    }
}