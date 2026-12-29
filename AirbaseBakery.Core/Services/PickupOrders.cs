using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using AirbaseBakery.Core.Cart;
using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;

namespace AirbaseBakery.Core.Services;

/// <summary>Creates pending pickup orders with server-side price snapshots.</summary>
public class PickupOrders(StoreDbContext db, StoreCalendar calendar, CartPricing pricing, Promotions promotions, TimeProvider clock)
{
    public const string AnotherCheckout = "You have another checkout open. Finish that one, or try again to start over.";

    /// <summary>Throws <see cref="ArgumentException"/> with a customer-facing message when the order is not allowed.</summary>
    public async Task<Order> CreateAsync(
        string customerId,
        DateOnly pickupDate,
        IReadOnlyDictionary<int, int> quantities,
        CancellationToken cancellationToken = default) =>
        await CreateAsync(customerId, pickupDate, quantities, customerNotes: null, promoCode: null, cancellationToken);

    /// <summary>Throws <see cref="ArgumentException"/> with a customer-facing message when the order is not allowed.</summary>
    public async Task<Order> CreateAsync(
        string customerId,
        DateOnly pickupDate,
        IReadOnlyDictionary<int, int> quantities,
        string? customerNotes,
        string? promoCode,
        CancellationToken cancellationToken = default,
        GuestDetails? guest = null,
        IReadOnlyCollection<(int ProductId, ItemNote Note)>? itemNotes = null,
        bool switchOffer = false)
    {
        await StockGate.WaitAsync(cancellationToken);
        try
        {
            if (!db.Database.IsSqlServer())
            {
                return await CreateCoreAsync(customerId, pickupDate, quantities, customerNotes, promoCode, guest, itemNotes, switchOffer, cancellationToken);
            }

            // SQL Server means there may be several web servers, so the database has to serialize this step too.
            return await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
            {
                await using var transaction = await db.Database.BeginTransactionAsync(
                    System.Data.IsolationLevel.Serializable,
                    cancellationToken);
                Order order = await CreateCoreAsync(customerId, pickupDate, quantities, customerNotes, promoCode, guest, itemNotes, switchOffer, cancellationToken);
                await transaction.CommitAsync(cancellationToken);
                return order;
            });
        }
        finally
        {
            StockGate.Release();
        }
    }

    private async Task<Order> CreateCoreAsync(
        string customerId,
        DateOnly pickupDate,
        IReadOnlyDictionary<int, int> quantities,
        string? customerNotes,
        string? promoCode,
        GuestDetails? guest,
        IReadOnlyCollection<(int ProductId, ItemNote Note)>? itemNotes,
        bool switchOffer,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(customerId) ||
            quantities.Count == 0 ||
            quantities.Count > CartLimits.MaxDistinctProducts ||
            quantities.Any(x => x.Key <= 0 || x.Value < 1 || x.Value > CartLimits.MaxQuantityPerProduct))
        {
            throw new ArgumentException(
                $"Choose between 1 and {CartLimits.MaxQuantityPerProduct} of at least one available product.");
        }

        // Starting checkout closes their earlier one first, so this is for two started at the same moment. Both could be paid,
        // each priced as if the other weren't there.
        if (await db.Orders.AnyAsync(o => o.CustomerId == customerId && o.PaymentStatus == PaymentStatuses.Pending && !o.IsCustomOrder, cancellationToken))
        {
            throw new ArgumentException(AnotherCheckout);
        }

        (bool ordersPaused, string? pausedMessage) = await calendar.GetOrderPauseAsync(cancellationToken);
        if (ordersPaused)
        {
            throw new ArgumentException(
                string.IsNullOrWhiteSpace(pausedMessage)
                    ? "Online ordering is currently paused. Please check back soon!"
                    : pausedMessage);
        }

        var schedule = new PickupScheduleService(db, calendar)
        {
            CurrentCustomerId = customerId,
            CurrentEmail = await promotions.AddressAsync(customerId, guest?.Email, cancellationToken)
        };
        string? scheduleError = await schedule.ValidateOrderForPickupDayAsync(pickupDate, quantities, cancellationToken);
        if (scheduleError is not null)
        {
            throw new ArgumentException(scheduleError);
        }

        pricing.CurrentCustomerId = customerId; // what they already ordered counts toward the lower price for extras
        CartSummary cart = await pricing.PriceAsync(quantities, pickupDate, cancellationToken);
        if (cart.UnavailableProductIds.Count > 0 || cart.Lines.Count != quantities.Count)
        {
            throw new ArgumentException("One or more products are no longer available. Please review your cart.");
        }

        if (cart.TotalCents > CartLimits.MaxOrderTotalCents)
        {
            throw new ArgumentException("Order total is too large.");
        }

        DateOrders earlier = await promotions.OnDateAsync(customerId, pickupDate, cancellationToken);
        OfferQuote quote = await promotions.QuoteAsync(customerId, guest?.Email, promoCode, cart, earlier, switchOffer, cancellationToken);
        PromoOffer? offer = quote.Offer;
        if (offer is { Applies: false })
        {
            throw new ArgumentException(offer.Hint);
        }

        if (guest is not null && offer is not null && quote.TotalCents == 0)
        {
            // Nothing is charged, so there's no card to stop someone from doing this over and over.
            throw new ArgumentException("This order is free. Please sign in or make an account to place it.");
        }

        string? cleanedNotes = string.IsNullOrWhiteSpace(customerNotes) ? null : customerNotes.Trim();
        if (cleanedNotes is { Length: > 500 })
        {
            cleanedNotes = cleanedNotes[..500];
        }

        var productIds = cart.Lines.Select(line => line.ProductId).ToList();
        Dictionary<int, int?> unitCosts = await db.Products.AsNoTracking()
            .Where(product => productIds.Contains(product.Id))
            .ToDictionaryAsync(product => product.Id, product => product.UnitCostCents, cancellationToken);

        var order = new Order
        {
            CustomerId = customerId,
            GuestName = guest?.Name,
            GuestEmail = guest?.Email,
            GuestKey = guest is null ? null : RandomNumberGenerator.GetHexString(40, lowercase: true),
            PickupDate = pickupDate,
            CreatedAt = clock.GetUtcNow(),
            CustomerNotes = cleanedNotes,
            PromoCode = offer?.Promo.Code,
            PromoName = offer is null ? null : NameOnOrder(offer.Promo),
            IsReward = offer?.Promo.RewardId is not null,
            DiscountCents = offer?.DiscountCents ?? 0,
            GiftName = offer?.Gift,
            GiftCostCents = offer?.Gift is null ? null : offer.Promo.GiftCostCents,
            Items = cart.Lines.Select(x => new OrderItem
                {
                    ProductId = x.ProductId,
                    ProductName = x.Name,
                    UnitPriceCents = x.UnitPriceCents,
                    Quantity = x.Quantity,
                    LineTotalCents = x.LineTotalCents,
                    UnitCostCents = unitCosts.GetValueOrDefault(x.ProductId),
                    Notes = ItemNote.Clean(itemNotes?.Where(n => n.ProductId == x.ProductId).Select(n => n.Note), x.Quantity)
                })
                .ToList()
        };
        if (quote.Charge is { } charge)
        {
            order.Items.Add(new OrderItem
            {
                ProductName = charge.Name, UnitPriceCents = (int)charge.Cents, Quantity = 1, LineTotalCents = charge.Cents, IsFee = true, Charge = charge.Kind
            });
        }

        db.Orders.Add(order);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch
        {
            db.Entry(order).State = EntityState.Detached;
            throw;
        }

        return order;
    }

    /// <summary>A plain code is only known by its code.</summary>
    public static string? NameOnOrder(PromoCode promo) =>
        promo.RewardId is not null ? promo.DisplayName
        : promo.Title is null && promo.Kind is PromoKinds.Percent or PromoKinds.Amount ? null
        : $"{promo.DisplayName} ({promo.Code})";

    /// <returns>False when another checkout replaced the order in the meantime, so this payment has to be closed.</returns>
    public async Task<bool> AttachPaymentIntentAsync(
        Order order,
        string paymentIntentId,
        CancellationToken cancellationToken = default)
    {
        bool isOpen = await db.Orders.Where(o => o.Id == order.Id && o.PaymentStatus == PaymentStatuses.Pending)
            .ExecuteUpdateAsync(s => s.SetProperty(o => o.StripePaymentIntentId, paymentIntentId), cancellationToken) > 0;
        order.StripePaymentIntentId = paymentIntentId;
        db.Entry(order).State = EntityState.Unchanged; // saved above, if it still could be
        return isOpen;
    }
}