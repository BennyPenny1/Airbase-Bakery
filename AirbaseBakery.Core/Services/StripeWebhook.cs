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

/// <summary>Verifies (via Stripe.net) and applies Stripe Checkout webhook events. Idempotent per event id.</summary>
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
        EventTypes.CheckoutSessionExpired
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

        if (stripeEvent.Data.Object is not Session session)
        {
            throw new InvalidDataException("Event is not a Checkout session.");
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

                Order order = await FindOrderAsync(session, cancellationToken) ??
                              throw new InvalidOperationException("Checkout session is not associated with an order.");
                Apply(order, stripeEvent.Type, session);
                db.StripeEvents.Add(new StripeEvent { Id = stripeEvent.Id });
                await db.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
                return order;
            });
        if (order is { PaymentStatus: PaymentStatuses.Paid, NotificationSentAt: null })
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
}