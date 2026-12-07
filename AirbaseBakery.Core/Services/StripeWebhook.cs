using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Options;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Stripe;
using Stripe.Checkout;
using Order = AirbaseBakery.Core.Models.Order;
using StripeEvent = AirbaseBakery.Core.Models.StripeEvent;

namespace AirbaseBakery.Core.Services;

/// <summary>Verifies (via Stripe.net) and applies Stripe payment webhook events. Idempotent per event id.</summary>
public class StripeWebhook(
    StoreDbContext db,
    IOptions<StripeOptions> options,
    TimeProvider clock,
    OrderNotifications notifications)
{
    private const int ToleranceSeconds = 300;

    private static readonly string[] HandledTypes =
    [
        EventTypes.CheckoutSessionCompleted,
        EventTypes.CheckoutSessionAsyncPaymentSucceeded,
        EventTypes.CheckoutSessionAsyncPaymentFailed,
        EventTypes.CheckoutSessionExpired,
        EventTypes.PaymentIntentSucceeded,
        EventTypes.PaymentIntentCanceled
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

        if (stripeEvent.Data.Object is not Session and not PaymentIntent)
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

                Order order = stripeEvent.Data.Object switch
                              {
                                  Session session => await FindOrderAsync(session, cancellationToken),
                                  PaymentIntent intent => await FindOrderAsync(intent, cancellationToken),
                                  _ => null
                              } ??
                              throw new InvalidOperationException("Checkout session is not associated with an order.");
                switch (stripeEvent.Data.Object)
                {
                    case Session session:
                        Apply(order, stripeEvent.Type, session);
                        break;
                    case PaymentIntent intent:
                        Apply(order, stripeEvent.Type, intent);
                        break;
                }

                db.StripeEvents.Add(new StripeEvent { Id = stripeEvent.Id, });
                await db.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
                return order;
            });
        if (order is { PaymentStatus: PaymentStatuses.Paid, NotificationSentAt: null, })
        {
            await notifications.SendAsync(order.Id, cancellationToken);
        }
    }

    private static void Apply(Order order, string type, Session session)
    {
        if (type is EventTypes.CheckoutSessionCompleted or EventTypes.CheckoutSessionAsyncPaymentSucceeded)
        {
            if (session.PaymentStatus != "paid")
            {
                return;
            }

            if (session.Currency != "usd" || session.AmountTotal != order.TotalCents)
            {
                throw new InvalidDataException("Payment amount or currency mismatch.");
            }

            order.PaymentStatus = PaymentStatuses.Paid;
        }
        else if (order.PaymentStatus == PaymentStatuses.Pending)
        {
            order.PaymentStatus = type == EventTypes.CheckoutSessionExpired
                ? PaymentStatuses.Expired
                : PaymentStatuses.Failed;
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

            order.PaymentStatus = PaymentStatuses.Paid;
        }
        else if (type == EventTypes.PaymentIntentCanceled && order.PaymentStatus == PaymentStatuses.Pending)
        {
            order.PaymentStatus = PaymentStatuses.Expired;
        }
    }

    private async Task<Order?> FindOrderAsync(Session session, CancellationToken cancellationToken)
    {
        Order? order = await db.Orders.Include(x => x.Items)
            .SingleOrDefaultAsync(x => x.StripeSessionId == session.Id, cancellationToken);
        if (order is null &&
            session.Metadata?.TryGetValue("order_id", out string? orderId) == true &&
            int.TryParse(orderId, out int id))
        {
            order = await db.Orders.Include(x => x.Items)
                .SingleOrDefaultAsync(x => x.Id == id && x.StripeSessionId == null, cancellationToken);
            if (order is not null)
            {
                order.StripeSessionId = session.Id;
            }
        }

        return order;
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