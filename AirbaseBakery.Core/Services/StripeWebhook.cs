using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Options;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Stripe;
using Order = AirbaseBakery.Core.Models.Order;
using StripeEvent = AirbaseBakery.Core.Models.StripeEvent;

namespace AirbaseBakery.Core.Services;

/// <summary>Verifies (via Stripe.net) and applies Stripe payment webhook events. Idempotent per event id.</summary>
public class StripeWebhook(
    StoreDbContext db,
    IOptions<StripeOptions> options,
    TimeProvider clock,
    OrderNotifications notifications,
    OrderConfirmationService confirmations)
{
    private const int ToleranceSeconds = 300;

    private static readonly string[] HandledTypes =
    [
        EventTypes.PaymentIntentSucceeded,
        EventTypes.PaymentIntentCanceled,
        EventTypes.ChargeRefunded
    ];

    /// <summary>Verifies the Stripe-Signature header and parses the event; null if the signature is missing, wrong or stale.</summary>
    public Event? Parse(string payload, string signature)
    {
        string? secret = options.Value.WebhookSecret;
        if (string.IsNullOrWhiteSpace(secret) || string.IsNullOrWhiteSpace(signature))
        {
            return null;
        }

        try
        {
            return EventUtility.ConstructEvent(
                payload,
                signature,
                secret,
                ToleranceSeconds,
                clock.GetUtcNow().ToUnixTimeSeconds(),
                false);
        }
        catch (StripeException)
        {
            return null;
        }
    }

    public async Task HandleAsync(Event stripeEvent, CancellationToken cancellationToken = default)
    {
        if (!HandledTypes.Contains(stripeEvent.Type))
        {
            return;
        }

        if (stripeEvent.Type == EventTypes.ChargeRefunded)
        {
            if (stripeEvent.Data.Object is not Charge charge || string.IsNullOrWhiteSpace(charge.PaymentIntentId))
            {
                return;
            }

            await db.Database.CreateExecutionStrategy()
                .ExecuteAsync(async () =>
                {
                    await using IDbContextTransaction tx = await db.Database.BeginTransactionAsync(cancellationToken);
                    if (await db.StripeEvents.AnyAsync(x => x.Id == stripeEvent.Id, cancellationToken))
                    {
                        return;
                    }

                    Order? refundedOrder = await db.Orders
                        .FirstOrDefaultAsync(o => o.StripePaymentIntentId == charge.PaymentIntentId, cancellationToken);
                    if (charge.Refunded && refundedOrder is { PaymentStatus: PaymentStatuses.Pending or PaymentStatuses.Expired })
                    {
                        // Stripe sends it again later, by which time the payment has been recorded.
                        throw new InvalidOperationException("The refund arrived before its payment.");
                    }

                    if (refundedOrder is { PaymentStatus: PaymentStatuses.Paid or PaymentStatuses.Refunding } && charge.Refunded)
                    {
                        refundedOrder.PaymentStatus = PaymentStatuses.Refunded;
                        refundedOrder.RefundedAt ??= clock.GetUtcNow();
                        refundedOrder.RefundedCents = charge.AmountRefunded > 0 ? charge.AmountRefunded : refundedOrder.TotalCents;
                        refundedOrder.RefundedBy ??= "Stripe";
                        if (await db.CustomRequests.FirstOrDefaultAsync(r => r.OrderId == refundedOrder.Id, cancellationToken) is { } request)
                        {
                            request.Status = CustomRequestStatuses.Refunded;
                        }
                    }

                    db.StripeEvents.Add(new StripeEvent { Id = stripeEvent.Id });
                    await db.SaveChangesAsync(cancellationToken);
                    await tx.CommitAsync(cancellationToken);
                });
            return;
        }

        if (stripeEvent.Data.Object is not PaymentIntent intent)
        {
            throw new InvalidDataException("Event is not a supported Stripe payment object.");
        }

        // The execution strategy retries transient Azure SQL failures; the whole transaction is the retry unit.
        Order? order = await db.Database.CreateExecutionStrategy()
            .ExecuteAsync(async () =>
            {
                await using IDbContextTransaction transaction =
                    await db.Database.BeginTransactionAsync(cancellationToken);
                if (await db.StripeEvents.AnyAsync(x => x.Id == stripeEvent.Id, cancellationToken))
                {
                    return null;
                }

                Order order = await FindOrderAsync(intent, cancellationToken) ??
                              throw new InvalidOperationException("Payment intent is not associated with an order.");
                bool wasPaid = order.PaymentStatus == PaymentStatuses.Paid;
                Apply(order, stripeEvent.Type, intent);

                if (!wasPaid && order.PaymentStatus == PaymentStatuses.Paid && order.CustomRequestId is { } reqId)
                {
                    CustomRequest? customReq = await db.CustomRequests
                        .FirstOrDefaultAsync(r => r.Id == reqId, cancellationToken);
                    if (customReq is not null)
                    {
                        customReq.Status = CustomRequestStatuses.Paid;
                        customReq.CustomerRespondedAt ??= clock.GetUtcNow();
                    }
                }

                db.StripeEvents.Add(new StripeEvent { Id = stripeEvent.Id, });
                await db.SaveChangesAsync(cancellationToken);

                if (!wasPaid &&
                    order.PaymentStatus == PaymentStatuses.Paid &&
                    !string.IsNullOrWhiteSpace(order.PromoCode))
                {
                    await db.PromoCodes
                        .Where(x => x.Code == order.PromoCode)
                        .ExecuteUpdateAsync(
                            setters => setters.SetProperty(p => p.TimesUsed, p => p.TimesUsed + 1),
                            cancellationToken);
                }

                await transaction.CommitAsync(cancellationToken);
                return order;
            });

        // Owner is only notified immediately for paid custom orders (not every regular pickup order).
        if (order is { IsCustomOrder: true, PaymentStatus: PaymentStatuses.Paid, NotificationSentAt: null, })
        {
            await notifications.SendAsync(order.Id, cancellationToken);
        }

        // Every paid order gets a tamper-proof confirmation code and customer confirmation email.
        if (order is { PaymentStatus: PaymentStatuses.Paid })
        {
            Order? paidOrder = await db.Orders.Include(x => x.Items)
                .FirstOrDefaultAsync(x => x.Id == order.Id, cancellationToken);
            if (paidOrder is not null)
            {
                await confirmations.EnsureConfirmationCodeAsync(paidOrder, cancellationToken);
                if (paidOrder.CustomerConfirmationSentAt is null)
                {
                    await notifications.SendCustomerOrderConfirmationAsync(paidOrder.Id, options.Value.PublicOrigin, cancellationToken);
                }
            }
        }
    }


    private static void Apply(Order order, string type, PaymentIntent paymentIntent)
    {
        if (type == EventTypes.PaymentIntentSucceeded)
        {
            if (paymentIntent.Currency != "usd" || paymentIntent.AmountReceived != order.TotalCents)
            {
                throw new InvalidDataException("Payment amount or currency mismatch.");
            }

            if (order.PaymentStatus is not (PaymentStatuses.Refunded or PaymentStatuses.Refunding))
            {
                order.PaymentStatus = PaymentStatuses.Paid;
            }
        }
        else if (type == EventTypes.PaymentIntentCanceled && order.PaymentStatus == PaymentStatuses.Pending)
        {
            order.PaymentStatus = PaymentStatuses.Expired;
        }
    }


    private async Task<Order?> FindOrderAsync(PaymentIntent paymentIntent, CancellationToken cancellationToken)
    {
        Order? order = await db.Orders.Include(x => x.Items)
            .SingleOrDefaultAsync(x => x.StripePaymentIntentId == paymentIntent.Id, cancellationToken);
        if (order is null &&
            paymentIntent.Metadata?.TryGetValue("order_id", out string? orderId) == true &&
            int.TryParse(orderId, out int id))
        {
            order = await db.Orders.Include(x => x.Items)
                .SingleOrDefaultAsync(x => x.Id == id && x.StripePaymentIntentId == null, cancellationToken);
            if (order is not null)
            {
                order.StripePaymentIntentId = paymentIntent.Id;
            }
        }

        return order;
    }
}