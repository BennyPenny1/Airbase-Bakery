using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using AirbaseBakery.Core.Cart;
using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;

namespace AirbaseBakery.Core.Services;

/// <summary>Creates pending pickup orders with server-side price snapshots.</summary>
public class PickupOrders(StoreDbContext db, StoreCalendar calendar, CartPricing pricing, TimeProvider clock)
{
    // Checking stock and saving the order must happen as one step, or two people could both get the last rolls.
    /// <summary>Also held while points and rewards change hands, so a reward can't go into an order and back into points at once.</summary>
    internal static readonly SemaphoreSlim StockGate = new(1);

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

        (bool ordersPaused, string? pausedMessage) = await calendar.GetOrderPauseAsync(cancellationToken);
        if (ordersPaused)
        {
            throw new ArgumentException(
                string.IsNullOrWhiteSpace(pausedMessage)
                    ? "Online ordering is currently paused. Please check back soon!"
                    : pausedMessage);
        }

        var schedule = new PickupScheduleService(db, calendar);
        string? scheduleError = await schedule.ValidateOrderForPickupDayAsync(pickupDate, quantities, cancellationToken);
        if (scheduleError is not null)
        {
            throw new ArgumentException(scheduleError);
        }

        pricing.CurrentCustomerId = null;
        CartSummary cart = await pricing.PriceAsync(quantities, pickupDate, cancellationToken);
        if (cart.UnavailableProductIds.Count > 0 || cart.Lines.Count != quantities.Count)
        {
            throw new ArgumentException("One or more products are no longer available. Please review your cart.");
        }

        if (cart.TotalCents > CartLimits.MaxOrderTotalCents)
        {
            throw new ArgumentException("Order total is too large.");
        }

        var promotions = new Promotions(db, calendar);
        DateOrders earlier = await promotions.OnDateAsync(customerId, pickupDate, cancellationToken);
        PromoOffer? offer = string.IsNullOrWhiteSpace(promoCode)
            ? null
            : await promotions.CheckCodeAsync(customerId, guest?.Email, promoCode, cart, pickupDate, earlier, cancellationToken, switchOffer);
        if (offer is { Applies: false })
        {
            throw new ArgumentException(offer.Hint);
        }

        if (offer is not null && await promotions.IsInAnotherCheckoutAsync(offer.Promo, customerId, cancellationToken))
        {
            throw new ArgumentException($"{offer.Promo.DisplayName} is in another checkout you started. Finish that one, or try again in {CheckoutHolds.HoldMinutes} minutes.");
        }

        if (await promotions.ClashesWithCheckoutAsync(offer?.Promo, customerId, pickupDate, cancellationToken))
        {
            throw new ArgumentException($"You have another checkout open for this pickup date, and each date gets one code or reward. Finish that one, or try again in {CheckoutHolds.HoldMinutes} minutes.");
        }

        if (guest is not null && offer is not null && offer.DiscountCents == cart.TotalCents + (offer.Switch?.Cents ?? 0))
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
        if (offer?.Switch is { } old)
        {
            order.Items.Add(new OrderItem { ProductName = old.Name, UnitPriceCents = (int)old.Cents, Quantity = 1, LineTotalCents = old.Cents, IsFee = true });
        }
        else if (await promotions.RewardChangeAsync(earlier, cart, cancellationToken) is { } change)
        {
            order.Items.Add(new OrderItem { ProductName = change.Name, UnitPriceCents = (int)change.Cents, Quantity = 1, LineTotalCents = change.Cents, IsFee = true });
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

    public async Task AttachPaymentIntentAsync(
        Order order,
        string paymentIntentId,
        CancellationToken cancellationToken = default)
    {
        order.StripePaymentIntentId = paymentIntentId;
        await db.SaveChangesAsync(cancellationToken);
    }
}