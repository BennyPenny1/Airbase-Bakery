using System.Globalization;
using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Options;
using Microsoft.EntityFrameworkCore;
using Stripe;
using Order = AirbaseBakery.Core.Models.Order;

namespace AirbaseBakery.Core.Services;

public sealed record RefundResult(bool Succeeded, string Message, string? StripeRefundId = null, bool CustomerTold = true);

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
    private const string CustomerRefundFailed = "Your order was not cancelled and nothing was refunded. Please message me and I'll sort it out.";

    public const string ByCustomer = "Customer";
    public const string ByOwner = "Owner";
    private const int MaxReasonLength = 500;
    private static readonly CultureInfo Us = CultureInfo.GetCultureInfo("en-US");

    /// <summary>
    /// Returns true if a customer is allowed to self-refund this order without owner approval:
    /// order is Paid, not a custom order, still Pending fulfillment (not Ready or Collected),
    /// has a positive total and Stripe payment intent, and today is on or before the pickup day's FreeRefundDeadlineDate.
    /// </summary>
    public async Task<(bool Allowed, DateOnly? Deadline)> GetSelfRefundEligibilityAsync(
        Order order,
        CancellationToken cancellationToken = default,
        IReadOnlyDictionary<DateOnly, DateOnly?>? knownDeadlines = null)
    {
        if (order.PaymentStatus != PaymentStatuses.Paid ||
            order.IsCustomOrder ||
            order.FulfillmentStatus != FulfillmentStatuses.Pending ||
            order.TotalCents <= 0 ||
            string.IsNullOrWhiteSpace(order.StripePaymentIntentId))
        {
            return (false, null);
        }

        DateOnly? deadline = knownDeadlines is not null
            ? knownDeadlines.GetValueOrDefault(order.PickupDate)
            : await db.PickupDays.AsNoTracking()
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
        CancellationToken cancellationToken = default,
        string? requestingCustomerId = null)
    {
        Order? order = await db.Orders
            .AsNoTracking()
            .Include(o => o.Items)
            .FirstOrDefaultAsync(o => o.Id == orderId, cancellationToken);

        if (order is null)
        {
            return new RefundResult(false, "Order not found.");
        }

        bool isCustomer = string.Equals(refundedBy, ByCustomer, StringComparison.OrdinalIgnoreCase);
        if (isCustomer)
        {
            if (string.IsNullOrWhiteSpace(requestingCustomerId) || !string.Equals(order.CustomerId, requestingCustomerId, StringComparison.Ordinal))
            {
                return new RefundResult(false, "You do not have permission to refund this order.");
            }
        }

        if (order.PaymentStatus == PaymentStatuses.Refunded)
        {
            return new RefundResult(false, "This order has already been refunded.");
        }

        if (order.PaymentStatus == PaymentStatuses.Refunding)
        {
            return new RefundResult(false, "A refund for this order is already being processed.");
        }

        if (order.PaymentStatus != PaymentStatuses.Paid)
        {
            return new RefundResult(false, "Only paid orders can be refunded.");
        }

        if (isCustomer)
        {
            (bool allowed, _) = await GetSelfRefundEligibilityAsync(order, cancellationToken);
            if (!allowed)
            {
                return new RefundResult(false, "This order can no longer be cancelled online. Please message me if you need help.");
            }
        }

        // Atomic lock so concurrent requests cannot double-refund the same order.
        int claimed = await db.Orders
            .Where(o => o.Id == orderId && o.PaymentStatus == PaymentStatuses.Paid)
            .ExecuteUpdateAsync(
                s => s.SetProperty(o => o.PaymentStatus, PaymentStatuses.Refunding),
                cancellationToken);
        if (claimed == 0)
        {
            return new RefundResult(false, "This order has already been refunded or is currently being processed.");
        }

        // From here on, leaving the page must not stop halfway: the money may already be on its way back.
        cancellationToken = CancellationToken.None;
        string? stripeRefundId = null;
        if (!string.IsNullOrWhiteSpace(order.StripePaymentIntentId))
        {
            if (!stripeOptions.Value.IsConfigured)
            {
                await RevertClaimAsync(orderId, cancellationToken);
                logger.LogError("Order {OrderId} could not be refunded because Stripe has no keys", orderId);
                return new RefundResult(false, isCustomer ? CustomerRefundFailed : "Card payments aren't set up on this server, so nothing was refunded.");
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
                            ["order_id"] = order.Id.ToString(CultureInfo.InvariantCulture),
                            ["refunded_by"] = refundedBy
                        }
                    },
                    new RequestOptions { IdempotencyKey = $"refund-{order.StripePaymentIntentId}" },
                    cancellationToken);

                stripeRefundId = refund.Id;
            }
            catch (StripeException ex)
            {
                await RevertClaimAsync(orderId, cancellationToken);
                logger.LogError(ex, "Stripe refund failed for order {OrderId}", order.Id);
                return new RefundResult(false, isCustomer ? CustomerRefundFailed : $"Stripe could not process the refund: {ex.StripeError?.Message ?? ex.Message}");
            }
            catch (Exception ex)
            {
                await RevertClaimAsync(orderId, cancellationToken);
                logger.LogError(ex, "Unexpected refund failure for order {OrderId}", order.Id);
                return new RefundResult(false, isCustomer ? CustomerRefundFailed : "The refund didn't go through. Please try again.");
            }
        }

        DateTimeOffset refundedAt = clock.GetUtcNow();
        string? cleanReason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
        if (cleanReason?.Length > MaxReasonLength)
        {
            cleanReason = cleanReason[..MaxReasonLength];
        }

        await db.Orders
            .Where(o => o.Id == orderId)
            .ExecuteUpdateAsync(
                s => s
                    .SetProperty(o => o.PaymentStatus, PaymentStatuses.Refunded)
                    .SetProperty(o => o.RefundedAt, refundedAt)
                    .SetProperty(o => o.RefundedCents, order.TotalCents)
                    .SetProperty(o => o.StripeRefundId, stripeRefundId)
                    .SetProperty(o => o.RefundedBy, refundedBy)
                    .SetProperty(o => o.RefundReason, cleanReason),
                cancellationToken);

        await db.CustomRequests
            .Where(r => r.OrderId == orderId)
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.Status, CustomRequestStatuses.Refunded), cancellationToken);

        bool emailed = await notifications.SendRefundConfirmationAsync(order.Id, cancellationToken);
        if (isCustomer)
        {
            await notifications.TellOwnerAsync(
                $"Order #{order.Id} was cancelled",
                $"The customer cancelled order #{order.Id} for {order.PickupDate:dddd, MMMM d} and got their money back.\n\nDon't bake:\n" +
                string.Join("\n", order.Bakes.Select(i => $"- {i.Quantity} x {i.ProductName}")),
                cancellationToken);
        }

        return new RefundResult(
            true,
            $"Order #{order.Id} has been refunded ({(order.TotalCents / 100m).ToString("C", Us)})." +
            (emailed || isCustomer ? string.Empty : " The refund email didn't send, so please let them know yourself."),
            stripeRefundId,
            emailed);
    }

    private Task RevertClaimAsync(int orderId, CancellationToken cancellationToken) =>
        db.Orders
            .Where(o => o.Id == orderId && o.PaymentStatus == PaymentStatuses.Refunding)
            .ExecuteUpdateAsync(
                s => s.SetProperty(o => o.PaymentStatus, PaymentStatuses.Paid),
                cancellationToken);
}
