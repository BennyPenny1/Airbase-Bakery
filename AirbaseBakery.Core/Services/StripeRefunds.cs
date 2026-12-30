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
    CheckoutHolds holds,
    Promotions promotions,
    OrderNotifications notifications,
    TimeProvider clock,
    ILogger<StripeRefunds> logger)
{
    private const string CustomerRefundFailed = "Your order was not cancelled and nothing was refunded. Please message me and I'll sort it out.";

    public const string ByCustomer = "Customer";
    public const string ByOwner = "Owner";

    /// <summary>The customer's bank took the money back after a dispute.</summary>
    public const string ByBank = "Bank";
    private const int MaxReasonLength = 500;
    /// <summary>
    /// Returns true if a customer is allowed to self-refund this order without owner approval:
    /// order is Paid, not a custom order, not picked up yet,
    /// was paid through Stripe or free, and today is on or before the pickup day's FreeRefundDeadlineDate.
    /// </summary>
    public async Task<(bool Allowed, DateOnly? Deadline)> GetSelfRefundEligibilityAsync(
        Order order,
        CancellationToken cancellationToken = default,
        IReadOnlyDictionary<DateOnly, DateOnly?>? knownDeadlines = null)
    {
        if (order.PaymentStatus != PaymentStatuses.Paid ||
            order.IsCustomOrder ||
            !FulfillmentStatuses.Open.Contains(order.FulfillmentStatus) ||
            order.IsMoneyGone ||
            (order.TotalCents > 0 && string.IsNullOrWhiteSpace(order.StripePaymentIntentId)))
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

        bool sharesOffer = !order.IsMoneyGone && !order.IsCustomOrder;
        if (sharesOffer && await PricedWith(order).AnyAsync(cancellationToken) &&
            await holds.ReleaseForCustomerAsync(order.CustomerId, order.PickupDate, cancellationToken) is { } beingPaid)
        {
            return new RefundResult(false, $"Order #{beingPaid.Id} is being paid for right now, and its price depends on this one. Please try again in a minute.");
        }

        string? cleanReason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
        if (cleanReason?.Length > MaxReasonLength)
        {
            cleanReason = cleanReason[..MaxReasonLength];
        }

        // A lost dispute already sent the money back, and the customer is told it was their bank.
        string claimedBy = !isCustomer && order.RefundedBy == ByBank && order.RefundedCents >= order.TotalCents ? ByBank : refundedBy;
        DateTimeOffset startedAt = clock.GetUtcNow();
        // Atomic lock so concurrent requests cannot double-refund the same order.
        int claimed;
        // No order can start in between, or it would be priced with this one still there.
        await StockGate.WaitAsync(cancellationToken);
        try
        {
            if (sharesOffer && await WhyNotYetAsync(order, cancellationToken) is { } why)
            {
                return new RefundResult(false, why);
            }

            claimed = await db.Orders
                .Where(o => o.Id == orderId && o.PaymentStatus == PaymentStatuses.Paid)
                .ExecuteUpdateAsync(
                    s => s.SetProperty(o => o.PaymentStatus, PaymentStatuses.Refunding)
                        .SetProperty(o => o.RefundStartedAt, startedAt)
                        .SetProperty(o => o.RefundedBy, claimedBy)
                        .SetProperty(o => o.RefundReason, cleanReason),
                    cancellationToken);
        }
        finally
        {
            StockGate.Release();
        }

        if (claimed == 0)
        {
            return new RefundResult(false, "This order has already been refunded or is currently being processed.");
        }

        // From here on, leaving the page must not stop halfway: the money may already be on its way back.
        return await SendBackAsync(order, refundedBy, CancellationToken.None);
    }

    /// <summary>Checkouts for the same date that aren't paid yet, and whose offer or lower price was worked out with this order.</summary>
    private IQueryable<Order> PricedWith(Order order) => db.Orders.Where(o =>
        o.CustomerId == order.CustomerId && o.PickupDate == order.PickupDate && !o.IsCustomOrder && o.PaymentStatus == PaymentStatuses.Pending &&
        (o.PromoCode != null || o.Items.Any(i => i.Charge != null || i.LineTotalCents < (long)i.UnitPriceCents * i.Quantity)));

    /// <summary>
    /// Why another order has to be cancelled before this one, or null. Everything for a date shares one offer, so its orders only
    /// add up when the newest goes first.
    /// </summary>
    private async Task<string?> WhyNotYetAsync(Order order, CancellationToken cancellationToken)
    {
        if (await PricedWith(order).AnyAsync(cancellationToken))
        {
            return "Another order for this pickup date was just started, and its price depends on this one. Please try again.";
        }

        List<Order> rest = await db.Orders.AsNoTracking().Include(o => o.Items)
            .Where(o => o.Id != order.Id && o.CustomerId == order.CustomerId && o.PickupDate == order.PickupDate && !o.IsCustomOrder &&
                        (o.PaymentStatus == PaymentStatuses.Paid || o.PaymentStatus == PaymentStatuses.Refunding))
            .OrderBy(o => o.Id).ToListAsync(cancellationToken);
        if (rest.LastOrDefault(o => o.Id > order.Id) is not { } newest)
        {
            return null;
        }

        if (rest.LastOrDefault(o => o.Id > order.Id && o.OfferChangeCents > 0) is { } changed)
        {
            return $"Order #{changed.Id} changed the offer on this one. Cancel #{changed.Id} first, then this one.";
        }

        // Or someone could buy enough for the lower price, order more, and cancel the ones they paid full price for.
        if (rest.LastOrDefault(o => o.Id > order.Id && o.Bakes.Any(i =>
                i.GetLineTotalCents() < (long)i.UnitPriceCents * i.Quantity && order.Bakes.Any(b => b.ProductId == i.ProductId))) is { } cheaper)
        {
            return $"The lower price on #{cheaper.Id} counts the bakes in this order. Cancel #{cheaper.Id} first, then this one.";
        }

        // Lower prices for extras can make the free bake look wrong already. Then this order isn't why.
        return await promotions.IsRewardRightAsync(new DateOrders(order.PickupDate, rest), cancellationToken) ||
               !await promotions.IsRewardRightAsync(new DateOrders(order.PickupDate, [.. rest.Append(order).OrderBy(o => o.Id)]), cancellationToken)
            ? null
            : $"Which bake is free depends on this order. Cancel #{newest.Id} first, then this one.";
    }

    /// <summary>Asks Stripe to send the money back for an order already marked as Refunding.</summary>
    private async Task<RefundResult> SendBackAsync(Order order, string refundedBy, CancellationToken cancellationToken)
    {
        int orderId = order.Id;
        bool isCustomer = string.Equals(refundedBy, ByCustomer, StringComparison.OrdinalIgnoreCase);
        string? stripeRefundId = null;
        long sentBack = order.IsMoneyGone ? 0 : order.TotalCents;
        if (!order.IsMoneyGone && !string.IsNullOrWhiteSpace(order.StripePaymentIntentId))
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
                        Amount = order.KeptCents,
                        Reason = RefundReasons.RequestedByCustomer,
                        Metadata = new Dictionary<string, string>
                        {
                            ["order_id"] = order.Id.ToString(CultureInfo.InvariantCulture),
                            ["refunded_by"] = refundedBy
                        }
                    },
                    // A new key each time, because Stripe answers a used one with the old failure. It never pays back
                    // more than was paid, so trying again can't refund twice.
                    new RequestOptions { IdempotencyKey = $"refund-{order.StripePaymentIntentId}-{Guid.NewGuid():N}" },
                    cancellationToken);

                stripeRefundId = refund.Id;
                sentBack = order.KeptCents;
            }
            catch (StripeException ex) when (ex.StripeError?.Code == "charge_already_refunded")
            {
                logger.LogInformation("Order {OrderId} was already refunded in Stripe", order.Id);
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested && ex is not StripeException { HttpStatusCode: >= System.Net.HttpStatusCode.BadRequest and < System.Net.HttpStatusCode.InternalServerError })
            {
                // No clear answer, so the money may have gone back. The timer asks Stripe and tells everyone.
                logger.LogError(ex, "Stripe gave no answer about the refund of order {OrderId}", order.Id);
                return new RefundResult(false, isCustomer
                    ? "Your refund is taking longer than usual. I'll email you within the hour when it's done. You don't need to do anything."
                    : "Stripe didn't answer, so this refund is still being checked. It finishes by itself within the hour, or the order goes back to paid.");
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

        return await CompleteAsync(order, isCustomer, stripeRefundId, sentBack, cancellationToken);
    }

    /// <summary>Records money that went back, and tells whoever needs to know.</summary>
    /// <param name="sentBack">What went back this time, which is less than the total after a part refund in Stripe.</param>
    private async Task<RefundResult> CompleteAsync(
        Order order, bool isCustomer, string? stripeRefundId, long sentBack, CancellationToken cancellationToken)
    {
        int orderId = order.Id;
        DateTimeOffset refundedAt = clock.GetUtcNow();
        await db.Orders
            .Where(o => o.Id == orderId)
            .ExecuteUpdateAsync(
                s => s
                    .SetProperty(o => o.PaymentStatus, PaymentStatuses.Refunded)
                    .SetProperty(o => o.RefundedAt, refundedAt)
                    .SetProperty(o => o.RefundedCents, order.TotalCents)
                    .SetProperty(o => o.StripeRefundId, stripeRefundId),
                cancellationToken);

        await db.CustomRequests
            .Where(r => r.OrderId == orderId)
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.Status, CustomRequestStatuses.Refunded), cancellationToken);

        await Loyalty.SyncOrderAsync(db, orderId, refundedAt, cancellationToken);
        bool emailed = await notifications.SendRefundConfirmationAsync(order.Id, sentBack, cancellationToken);
        if (isCustomer)
        {
            await notifications.TellOwnerAsync(
                OwnerNotices.Cancelled,
                new OwnerNews(
                    $"Order #{order.Id} was cancelled",
                    order.TotalCents == 0 ? "The customer cancelled. It was free, so nothing was paid back." : "The customer cancelled and got their money back.",
                    OwnerNews.OrderPath(order.Id),
                    "Open the order")
                {
                    Day = ($"Order #{order.Id}", order.PickupDate),
                    Lists = [new OwnerList("Don't bake", order.Bakes.Select(i => (i.ProductName, $"× {i.Quantity}")).ToList())],
                    PhoneText = $"The customer cancelled order #{order.Id} for {Format.WeekdayAndDay(order.PickupDate)}{(order.TotalCents == 0 ? ". It was free, so nothing was paid back." : " and got their money back.")}"
                },
                cancellationToken);
        }

        return new RefundResult(
            true,
            (order.IsMoneyGone ? $"Order #{order.Id} is cancelled. The customer already has their money back." :
                order.TotalCents == 0 ? $"Order #{order.Id} is cancelled. It was free, so nothing was paid back." : $"Order #{order.Id} has been refunded ({Format.Money(sentBack)}).") +
            (emailed || isCustomer ? string.Empty : " The refund email didn't send, so please let them know yourself."),
            stripeRefundId,
            emailed);
    }

    private Task RevertClaimAsync(int orderId, CancellationToken cancellationToken) =>
        db.Orders
            // Unless Stripe has said the money did go back. Then it stays, and the timer finishes it.
            .Where(o => o.Id == orderId && o.PaymentStatus == PaymentStatuses.Refunding && o.RefundedAt == null)
            .ExecuteUpdateAsync(
                s => s.SetProperty(o => o.PaymentStatus, PaymentStatuses.Paid)
                    .SetProperty(o => o.RefundedBy, (string?)null)
                    .SetProperty(o => o.RefundReason, (string?)null),
                cancellationToken);

    /// <summary>
    /// Settles refunds the site was in the middle of when it stopped. Stripe knows whether the money went back:
    /// if it did the order is refunded. If not, a customer's cancellation is sent again, because they were told it was
    /// on its way, and an owner's refund becomes an ordinary paid order again.
    /// </summary>
    public async Task FinishInterruptedAsync(CancellationToken cancellationToken = default)
    {
        if (!stripeOptions.Value.IsConfigured)
        {
            return;
        }

        DateTimeOffset longAgo = clock.GetUtcNow() - TimeSpan.FromMinutes(10);
        List<Order> stuck = await db.Orders.AsNoTracking().Include(o => o.Items)
            .Where(o => o.PaymentStatus == PaymentStatuses.Refunding)
            .ToListAsync(cancellationToken);
        foreach (Order order in stuck.Where(o => o.RefundStartedAt is null || o.RefundStartedAt < longAgo))
        {
            if (string.IsNullOrWhiteSpace(order.StripePaymentIntentId))
            {
                await RevertClaimAsync(order.Id, cancellationToken);
                continue;
            }

            StripeList<Refund> refunds = await new RefundService(clients.Create()).ListAsync(
                new RefundListOptions { PaymentIntent = order.StripePaymentIntentId, Limit = 100 }, cancellationToken: cancellationToken);
            List<Refund> went = refunds.Data.Where(r => r.Status is not ("failed" or "canceled")).ToList();
            if (went.Sum(r => r.Amount) < order.TotalCents)
            {
                await RetryOrRevertAsync(order, cancellationToken);
                continue;
            }

            await CompleteAsync(order, order.RefundedBy == ByCustomer, went[0].Id, went[0].Amount, cancellationToken);
        }
    }

    /// <summary>For a refund Stripe knows nothing about, or that failed there.</summary>
    private async Task RetryOrRevertAsync(Order order, CancellationToken cancellationToken)
    {
        // Stripe was just asked, so an earlier note that the money went back is out of date.
        DateTimeOffset now = clock.GetUtcNow();
        int claimed = await db.Orders
            .Where(o => o.Id == order.Id && o.PaymentStatus == PaymentStatuses.Refunding && o.RefundStartedAt == order.RefundStartedAt)
            .ExecuteUpdateAsync(
                s => s.SetProperty(o => o.RefundStartedAt, now).SetProperty(o => o.RefundedAt, (DateTimeOffset?)null),
                cancellationToken);
        if (claimed == 0)
        {
            return; // Someone else is on it.
        }

        if (order.RefundedBy == ByCustomer)
        {
            RefundResult again = await SendBackAsync(order, ByCustomer, CancellationToken.None);
            if (!again.Succeeded && await db.Orders.AnyAsync(o => o.Id == order.Id && o.PaymentStatus == PaymentStatuses.Paid, CancellationToken.None))
            {
                await notifications.SendRefundRefusedAsync(order.Id, CancellationToken.None);
            }

            return;
        }

        logger.LogWarning("The refund of order {OrderId} never reached Stripe, so it is a paid order again", order.Id);
        await RevertClaimAsync(order.Id, CancellationToken.None);
        await notifications.TellOwnerAsync(
            OwnerNotices.Payment,
            new OwnerNews(
                $"The refund of order #{order.Id} didn't go through",
                $"Stripe never sent the money back for order #{order.Id}, so it is a paid order again. If you still want to refund it, do it once more on the Orders page.",
                OwnerNews.OrderPath(order.Id),
                "Open the order"),
            CancellationToken.None);
    }
}
