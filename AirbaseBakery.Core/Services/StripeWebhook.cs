using System.Globalization;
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
    OrderConfirmationService confirmations,
    StripePaymentIntents stripe,
    ILogger<StripeWebhook> logger)
{
    private const int ToleranceSeconds = 300;

    private static readonly string[] HandledTypes =
    [
        EventTypes.PaymentIntentSucceeded,
        EventTypes.PaymentIntentCanceled,
        EventTypes.ChargeRefunded,
        EventTypes.ChargeDisputeCreated,
        EventTypes.ChargeDisputeClosed,
        EventTypes.RefundFailed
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

        if (stripeEvent.Data.Object is Dispute or Refund)
        {
            if (stripeEvent is { Type: EventTypes.ChargeDisputeClosed, Data.Object: Dispute { Status: "lost" } lost })
            {
                await RecordLostDisputeAsync(lost, cancellationToken);
            }

            await WarnOwnerAsync(stripeEvent, cancellationToken);
            return;
        }

        if (stripeEvent.Type == EventTypes.ChargeRefunded)
        {
            if (stripeEvent.Data.Object is not Charge charge || string.IsNullOrWhiteSpace(charge.PaymentIntentId))
            {
                return;
            }

            int attempts = 0;
            await db.Database.CreateExecutionStrategy()
                .ExecuteAsync(async () =>
                {
                    StartOver(ref attempts);
                    await using IDbContextTransaction tx = await db.Database.BeginTransactionAsync(cancellationToken);
                    if (await db.StripeEvents.AnyAsync(x => x.Id == stripeEvent.Id, cancellationToken))
                    {
                        return;
                    }

                    Order? refundedOrder = await db.Orders
                        .FirstOrDefaultAsync(o => o.StripePaymentIntentId == charge.PaymentIntentId, cancellationToken);
                    if (refundedOrder is { PaymentStatus: PaymentStatuses.Pending } || (charge.Refunded && refundedOrder is { PaymentStatus: PaymentStatuses.Expired }))
                    {
                        // Stripe sends it again later, by which time the payment has been recorded.
                        throw new InvalidOperationException("The refund arrived before its payment.");
                    }

                    if (refundedOrder is { PaymentStatus: PaymentStatuses.Refunding } && charge.Refunded)
                    {
                        // The site started this refund, and whoever finishes it also emails everyone. This only
                        // remembers that the money really went back, in case Stripe's answer to the site got lost.
                        refundedOrder.RefundedAt = clock.GetUtcNow();
                    }
                    else if (refundedOrder is { PaymentStatus: PaymentStatuses.Paid } && charge.Refunded)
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
                    else if (refundedOrder is { PaymentStatus: PaymentStatuses.Paid })
                    {
                        // Part of it, so the order still stands. Stripe's messages can arrive out of order, and the total only grows.
                        refundedOrder.RefundedCents = Math.Max(refundedOrder.RefundedCents, charge.AmountRefunded);
                    }

                    db.StripeEvents.Add(new StripeEvent { Id = stripeEvent.Id });
                    await db.SaveChangesAsync(cancellationToken);
                    if (refundedOrder is not null)
                    {
                        await Loyalty.SyncOrderAsync(db, refundedOrder.Id, clock.GetUtcNow(), cancellationToken);
                    }

                    await tx.CommitAsync(cancellationToken);
                });
            return;
        }

        if (stripeEvent.Data.Object is not PaymentIntent intent)
        {
            throw new InvalidDataException("Event is not a supported Stripe payment object.");
        }

        await RecordPaymentAsync(intent, stripeEvent.Type, stripeEvent.Id, cancellationToken);
    }

    /// <summary>
    /// Confirms orders that were paid but whose webhook never arrived. Asks Stripe itself, so nothing the browser says
    /// is trusted.
    /// </summary>
    public async Task ConfirmMissedPaymentsAsync(CancellationToken cancellationToken = default)
    {
        if (!options.Value.IsConfigured)
        {
            return;
        }

        DateTimeOffset longAgo = clock.GetUtcNow() - CheckoutHolds.HoldTime;
        var waiting = await db.Orders.AsNoTracking()
            .Where(o => o.PaymentStatus == PaymentStatuses.Pending && o.StripePaymentIntentId != null)
            .Select(o => new { o.Id, o.CreatedAt, o.StripePaymentIntentId })
            .ToListAsync(cancellationToken);
        foreach (var order in waiting.Where(o => o.CreatedAt < longAgo))
        {
            await AskStripeAsync(order.Id, order.StripePaymentIntentId!, cancellationToken);
        }
    }

    /// <summary>The same for one order, while its customer is waiting and the webhook is late.</summary>
    public async Task ConfirmMissedPaymentAsync(int orderId, CancellationToken cancellationToken = default)
    {
        string? paymentId = await db.Orders
            .Where(o => o.Id == orderId && o.PaymentStatus == PaymentStatuses.Pending)
            .Select(o => o.StripePaymentIntentId)
            .FirstOrDefaultAsync(cancellationToken);
        if (paymentId is not null && options.Value.IsConfigured)
        {
            await AskStripeAsync(orderId, paymentId, cancellationToken);
        }
    }

    private async Task AskStripeAsync(int orderId, string paymentId, CancellationToken cancellationToken)
    {
        try
        {
            PaymentIntent intent = await stripe.GetAsync(paymentId, cancellationToken);
            if (intent.Status == "succeeded")
            {
                logger.LogWarning("Order {OrderId} was paid but Stripe's webhook hasn't arrived. If this keeps happening, check the webhook in Stripe", orderId);
                await RecordPaymentAsync(intent, EventTypes.PaymentIntentSucceeded, $"confirmed-{intent.Id}", cancellationToken);
            }
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Could not check the payment of order {OrderId}", orderId);
        }
    }

    /// <summary>
    /// The bank gave the customer their money back, so the sale and its points go. The order stays a paid one, because
    /// what they ordered was made, and a reward they used on it stays used.
    /// </summary>
    private async Task RecordLostDisputeAsync(Dispute dispute, CancellationToken cancellationToken)
    {
        string key = $"lost-{dispute.Id}";
        int attempts = 0;
        await db.Database.CreateExecutionStrategy()
            .ExecuteAsync(async () =>
            {
                StartOver(ref attempts);
                await using IDbContextTransaction tx = await db.Database.BeginTransactionAsync(cancellationToken);
                if (string.IsNullOrWhiteSpace(dispute.PaymentIntentId) || await db.StripeEvents.AnyAsync(x => x.Id == key, cancellationToken))
                {
                    return;
                }

                Order? order = await db.Orders.Include(o => o.Items)
                    .FirstOrDefaultAsync(o => o.StripePaymentIntentId == dispute.PaymentIntentId, cancellationToken);
                if (order is null)
                {
                    return;
                }

                if (order.PaymentStatus is not (PaymentStatuses.Paid or PaymentStatuses.Refunded))
                {
                    // Stripe sends it again later, by which time the payment or refund has settled.
                    throw new InvalidOperationException($"Order {order.Id} was not settled when its dispute was lost.");
                }

                if (order.PaymentStatus == PaymentStatuses.Paid)
                {
                    order.RefundedCents = Math.Min(order.TotalCents, order.RefundedCents + dispute.Amount);
                    order.RefundedBy = StripeRefunds.ByBank;
                }

                db.StripeEvents.Add(new StripeEvent { Id = key });
                await db.SaveChangesAsync(cancellationToken);
                await Loyalty.SyncOrderAsync(db, order.Id, clock.GetUtcNow(), cancellationToken);
                await tx.CommitAsync(cancellationToken);
            });
    }

    /// <summary>Tells the owner about a dispute, how it ended, or a refund that bounced.</summary>
    private async Task WarnOwnerAsync(Event stripeEvent, CancellationToken cancellationToken)
    {
        string? paymentId = stripeEvent.Data.Object is Dispute dispute ? dispute.PaymentIntentId : ((Refund)stripeEvent.Data.Object).PaymentIntentId;
        int? orderId = await db.Orders.Where(o => o.StripePaymentIntentId == paymentId && paymentId != null)
            .Select(o => (int?)o.Id).FirstOrDefaultAsync(cancellationToken);
        if (orderId is null || await db.StripeEvents.AnyAsync(x => x.Id == stripeEvent.Id, cancellationToken))
        {
            return;
        }

        bool told = stripeEvent is { Type: EventTypes.ChargeDisputeClosed, Data.Object: Dispute closed }
            ? await TellDisputeEndedAsync(closed, orderId.Value, cancellationToken)
            : stripeEvent.Type == EventTypes.ChargeDisputeCreated
            ? await notifications.TellOwnerAsync(
                OwnerNotices.Payment,
                "/Owner/Orders",
                $"The payment for order #{orderId} is being disputed",
                $"The customer's bank is asking for the money for order #{orderId} back. Open the payment in Stripe and answer before the date it shows, or the money goes back to them.",
                cancellationToken)
            : await notifications.TellOwnerAsync(
                OwnerNotices.Payment,
                "/Owner/Orders",
                $"The refund for order #{orderId} didn't arrive",
                $"Stripe could not send the refund for order #{orderId} to the customer's card. Open the payment in Stripe to see why, and pay them back another way.",
                cancellationToken);
        if (!told)
        {
            // There is a deadline, so an email that failed must not end here. An error makes Stripe send this again.
            throw new InvalidOperationException($"The owner could not be told about order {orderId}.");
        }

        db.StripeEvents.Add(new StripeEvent { Id = stripeEvent.Id });
        await db.SaveChangesAsync(cancellationToken);
    }

    private Task<bool> TellDisputeEndedAsync(Dispute dispute, int orderId, CancellationToken cancellationToken)
    {
        string amount = (dispute.Amount / 100m).ToString("C", CultureInfo.GetCultureInfo("en-US"));
        (string subject, string message) = dispute.Status switch
        {
            "won" => ($"You won the dispute for order #{orderId}",
                $"The bank agreed with you about order #{orderId}, so the {amount} is yours. Nothing changes on the site."),
            "lost" => ($"You lost the dispute for order #{orderId}",
                $"The bank gave the customer {amount} back for order #{orderId}. Don't refund them as well.\n\n" +
                "It no longer counts as money you earned, and any points it gave are taken back. If they haven't picked it up yet, you can cancel it on the Orders page."),
            _ => ($"The bank closed its question about order #{orderId}",
                $"The bank asked about the payment for order #{orderId} and has now closed it without taking any money.")
        };
        return notifications.TellOwnerAsync(OwnerNotices.Payment, "/Owner/Orders", subject, message, cancellationToken);
    }

    /// <summary>Confirms an order a promo made completely free. Stripe can't charge nothing, so it never hears of it.</summary>
    public Task ConfirmFreeAsync(int orderId, CancellationToken cancellationToken = default) =>
        RecordAsync(
            () => db.Orders.Include(x => x.Items).FirstOrDefaultAsync(x => x.Id == orderId, cancellationToken),
            order =>
            {
                if (order.TotalCents != 0 || order.PaymentStatus != PaymentStatuses.Pending)
                {
                    throw new InvalidOperationException($"Order {order.Id} is not a free order waiting to be placed.");
                }

                order.PaymentStatus = PaymentStatuses.Paid;
            },
            $"free-order-{orderId}",
            cancellationToken);

    private Task RecordPaymentAsync(PaymentIntent intent, string type, string eventId, CancellationToken cancellationToken) =>
        RecordAsync(
            async () =>
            {
                // Holds on to the order until this is saved. The webhook and the site asking Stripe itself can come at the same time.
                await db.Orders.Where(o => o.StripePaymentIntentId == intent.Id)
                    .ExecuteUpdateAsync(s => s.SetProperty(o => o.StripePaymentIntentId, intent.Id), cancellationToken);
                return await FindOrderAsync(intent, cancellationToken) ??
                        // Anything else was sold through the same Stripe account, such as a payment link.
                        (intent.Metadata?.ContainsKey("order_id") == true
                            ? throw new InvalidOperationException("Payment intent is not associated with an order.")
                            : null);
            },
            order => Apply(order, type, intent),
            eventId,
            cancellationToken);

    private async Task RecordAsync(Func<Task<Order?>> find, Action<Order> apply, string eventId, CancellationToken cancellationToken)
    {
        // The execution strategy retries transient Azure SQL failures; the whole transaction is the retry unit.
        int attempts = 0;
        Order? order = await db.Database.CreateExecutionStrategy()
            .ExecuteAsync(async () =>
            {
                StartOver(ref attempts);
                await using IDbContextTransaction transaction =
                    await db.Database.BeginTransactionAsync(cancellationToken);
                if (await db.StripeEvents.AnyAsync(x => x.Id == eventId, cancellationToken))
                {
                    return null;
                }

                if (await find() is not { } order)
                {
                    return null;
                }

                bool wasPaid = order.PaymentStatus == PaymentStatuses.Paid;
                apply(order);
                if (!wasPaid && order.PaymentStatus == PaymentStatuses.Paid)
                {
                    order.PaidAt = clock.GetUtcNow();
                }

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

                db.StripeEvents.Add(new StripeEvent { Id = eventId, });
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

                await Loyalty.SyncOrderAsync(db, order.Id, clock.GetUtcNow(), cancellationToken);
                await transaction.CommitAsync(cancellationToken);
                return wasPaid ? null : order; // whoever recorded it first also sends the emails
            });

        // Tells the owner in the ways they chose. Normal orders start out as nothing at all.
        if (order is { PaymentStatus: PaymentStatuses.Paid, NotificationSentAt: null, })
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


    /// <summary>A second attempt must not save what the first one had already lined up.</summary>
    private void StartOver(ref int attempts)
    {
        if (attempts++ > 0)
        {
            db.ChangeTracker.Clear();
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