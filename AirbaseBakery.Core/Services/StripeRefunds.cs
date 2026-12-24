using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Options;
using Microsoft.EntityFrameworkCore;
using Stripe;
using Order = AirbaseBakery.Core.Models.Order;

namespace AirbaseBakery.Core.Services;

public sealed record RefundResult(bool Succeeded, string Message, string? StripeRefundId = null);

/// <summary>
/// Issues full Stripe refunds for paid orders (either customer self-service before the free refund deadline
/// or owner-initiated refunds at any time) and returns reserved rolls to available pickup stock.
/// </summary>
public sealed class StripeRefunds(
    StoreDbContext db,
    StripeClients clients,
    IOptions<StripeOptions> stripeOptions,
    StoreCalendar calendar,
    OrderNotifications notifications,
    TimeProvider clock,
    ILogger<StripeRefunds> logger)
{
    public const string ByCustomer = "Customer";
    public const string ByOwner = "Owner";

    /// <summary>
    /// Returns true if a customer is allowed to self-refund this order without owner approval:
    /// order is Paid, not a custom order, not yet collected, and today is on or before the pickup day's FreeRefundDeadlineDate.
    /// </summary>
    public async Task<(bool Allowed, DateOnly? Deadline)> GetSelfRefundEligibilityAsync(
        Order order,
        CancellationToken cancellationToken = default)
    {
        if (order.PaymentStatus != PaymentStatuses.Paid ||
            order.IsCustomOrder ||
            order.FulfillmentStatus == FulfillmentStatuses.Collected)
        {
            return (false, null);
        }

        DateOnly? deadline = await db.PickupDays.AsNoTracking()
            .Where(d => d.Date == order.PickupDate)
            .Select(d => d.FreeRefundDeadlineDate)
            .FirstOrDefaultAsync(cancellationToken);

        if (deadline is null)
        {
            return (false, null);
        }

        bool allowed = calendar.Today <= deadline.Value && calendar.Today <= order.PickupDate;
        return (allowed, deadline);
    }

    public async Task<RefundResult> RefundOrderAsync(
        int orderId,
        string refundedBy,
        string? reason = null,
        CancellationToken cancellationToken = default)
    {
        Order? order = await db.Orders
            .Include(o => o.Items)
            .FirstOrDefaultAsync(o => o.Id == orderId, cancellationToken);

        if (order is null)
        {
            return new RefundResult(false, "Order not found.");
        }

        if (order.PaymentStatus == PaymentStatuses.Refunded)
        {
            return new RefundResult(false, "This order has already been refunded.");
        }

        if (order.PaymentStatus != PaymentStatuses.Paid)
        {
            return new RefundResult(false, "Only paid orders can be refunded.");
        }

        if (string.Equals(refundedBy, ByCustomer, StringComparison.OrdinalIgnoreCase))
        {
            (bool allowed, DateOnly? deadline) = await GetSelfRefundEligibilityAsync(order, cancellationToken);
            if (!allowed)
            {
                string msg = deadline is { } d
                    ? $"The free refund window closed on {d:MMMM d, yyyy}. All orders are final after that date — please contact us if you need help."
                    : "Self-service refunds are not available for this order. Please contact us if you need help.";
                return new RefundResult(false, msg);
            }
        }

        string? stripeRefundId = null;
        if (!string.IsNullOrWhiteSpace(order.StripePaymentIntentId))
        {
            if (!stripeOptions.Value.IsConfigured)
            {
                return new RefundResult(false, "Stripe is not configured on this server, so the card refund could not be processed.");
            }

            try
            {
                var refundService = new RefundService(clients.Create());
                Refund refund = await refundService.CreateAsync(
                    new RefundCreateOptions
                    {
                        PaymentIntent = order.StripePaymentIntentId,
                        Amount = order.TotalCents,
                        Reason = RefundReasons.RequestedByCustomer,
                        Metadata = new Dictionary<string, string>
                        {
                            ["order_id"] = order.Id.ToString(System.Globalization.CultureInfo.InvariantCulture),
                            ["refunded_by"] = refundedBy
                        }
                    },
                    new RequestOptions { IdempotencyKey = $"refund-order-{order.Id}" },
                    cancellationToken);

                stripeRefundId = refund.Id;
            }
            catch (StripeException ex)
            {
                logger.LogError(ex, "Stripe refund failed for order {OrderId}", order.Id);
                return new RefundResult(false, $"Stripe could not process the refund: {ex.StripeError?.Message ?? ex.Message}");
            }
        }

        order.PaymentStatus = PaymentStatuses.Refunded;
        order.RefundedAt = clock.GetUtcNow();
        order.RefundedCents = order.TotalCents;
        order.StripeRefundId = stripeRefundId;
        order.RefundedBy = refundedBy;
        order.RefundReason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
        await db.SaveChangesAsync(cancellationToken);

        await notifications.SendRefundConfirmationAsync(order.Id, cancellationToken);

        return new RefundResult(
            true,
            $"Order #{order.Id} has been refunded ({order.TotalCents / 100m:C}) and its rolls were returned to stock.",
            stripeRefundId);
    }
}
