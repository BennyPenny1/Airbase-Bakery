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
    private static readonly SemaphoreSlim StockGate = new(1);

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
        GuestDetails? guest = null)
    {
        await StockGate.WaitAsync(cancellationToken);
        try
        {
            if (!db.Database.IsSqlServer())
            {
                return await CreateCoreAsync(customerId, pickupDate, quantities, customerNotes, promoCode, guest, cancellationToken);
            }

            // SQL Server means there may be several web servers, so the database has to serialize this step too.
            return await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
            {
                await using var transaction = await db.Database.BeginTransactionAsync(
                    System.Data.IsolationLevel.Serializable,
                    cancellationToken);
                Order order = await CreateCoreAsync(customerId, pickupDate, quantities, customerNotes, promoCode, guest, cancellationToken);
                await transaction.CommitAsync(cancellationToken);
                return order;
            });
        }
        finally
        {
            StockGate.Release();
        }
    }

    /// <summary>The discount a promo code gives this customer, without placing an order. Pass no customer for a guest.</summary>
    /// <exception cref="ArgumentException">The code can't be used. The message is for the customer.</exception>
    public async Task<(PromoCode Promo, long DiscountCents)> CheckPromoAsync(
        string? customerId,
        string promoCode,
        long totalCents,
        CancellationToken cancellationToken = default)
    {
        string normalized = promoCode.Trim().ToUpperInvariant();
        PromoCode? promo = await db.PromoCodes
            .Include(x => x.Recipients)
            .FirstOrDefaultAsync(x => x.Code == normalized, cancellationToken);
        if (promo is null || !promo.IsActive)
        {
            throw new ArgumentException("That promo code is not valid.");
        }

        if (promo.ExpiresOn is { } expires && expires < calendar.Today)
        {
            throw new ArgumentException("That promo code has expired.");
        }

        if (promo.MaxUses is > 0)
        {
            // Checkouts other customers are paying for right now count too, or a one-use code could be used by several.
            int inCheckout = await db.Orders.CountAsync(
                o => o.PromoCode == normalized &&
                     o.PaymentStatus == PaymentStatuses.Pending &&
                     o.CustomerId != customerId,
                cancellationToken);
            if (promo.TimesUsed + inCheckout >= promo.MaxUses.Value)
            {
                throw new ArgumentException("That promo code has reached its usage limit.");
            }
        }

        if (promo.IsRestrictedToRecipients)
        {
            // The address a guest types isn't proof of who they are.
            if (customerId is null || customerId.StartsWith(Order.GuestPrefix, StringComparison.Ordinal))
            {
                throw new ArgumentException("Sign in to use that promo code.");
            }

            string? userEmail = await db.Users.AsNoTracking()
                .Where(u => u.Id == customerId)
                .Select(u => u.Email)
                .FirstOrDefaultAsync(cancellationToken);
            bool allowed = promo.Recipients.Any(r =>
                (!string.IsNullOrEmpty(r.UserId) && string.Equals(r.UserId, customerId, StringComparison.Ordinal)) ||
                // An address alone isn't proof of who someone is, so it only counts when no account was picked.
                (string.IsNullOrEmpty(r.UserId) && !string.IsNullOrWhiteSpace(userEmail) && string.Equals(r.Email, userEmail, StringComparison.OrdinalIgnoreCase)));
            if (!allowed)
            {
                throw new ArgumentException("This promo code is reserved for specific customers.");
            }
        }

        return (promo, promo.CalculateDiscountCents(totalCents));
    }

    private async Task<Order> CreateCoreAsync(
        string customerId,
        DateOnly pickupDate,
        IReadOnlyDictionary<int, int> quantities,
        string? customerNotes,
        string? promoCode,
        GuestDetails? guest,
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

        PromoCode? appliedPromo = null;
        long discountCents = 0;
        if (!string.IsNullOrWhiteSpace(promoCode))
        {
            (appliedPromo, discountCents) = await CheckPromoAsync(customerId, promoCode, cart.TotalCents, cancellationToken);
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
            PromoCode = appliedPromo?.Code,
            DiscountCents = discountCents,
            Items = cart.Lines.Select(x => new OrderItem
                {
                    ProductId = x.ProductId,
                    ProductName = x.Name,
                    UnitPriceCents = x.UnitPriceCents,
                    Quantity = x.Quantity,
                    LineTotalCents = x.LineTotalCents,
                    UnitCostCents = unitCosts.GetValueOrDefault(x.ProductId)
                })
                .ToList()
        };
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

    public async Task AttachPaymentIntentAsync(
        Order order,
        string paymentIntentId,
        CancellationToken cancellationToken = default)
    {
        order.StripePaymentIntentId = paymentIntentId;
        await db.SaveChangesAsync(cancellationToken);
    }
}