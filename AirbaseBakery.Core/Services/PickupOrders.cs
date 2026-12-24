using Microsoft.EntityFrameworkCore;
using AirbaseBakery.Core.Cart;
using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;

namespace AirbaseBakery.Core.Services;

/// <summary>Creates pending pickup orders with server-side price snapshots.</summary>
public class PickupOrders(StoreDbContext db, StoreCalendar calendar, CartPricing pricing, TimeProvider clock)
{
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
        CancellationToken cancellationToken = default)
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
        bool usesScheduledDays = await schedule.UsesScheduledPickupDaysAsync(cancellationToken);
        if (usesScheduledDays)
        {
            string? scheduleError = await schedule.ValidateOrderForPickupDayAsync(pickupDate, quantities, cancellationToken);
            if (scheduleError is not null)
            {
                throw new ArgumentException(scheduleError);
            }
        }
        else if (!await calendar.IsAvailableAsync(pickupDate, quantities.Keys, cancellationToken))
        {
            throw new ArgumentException("That pickup date is unavailable or does not meet the minimum notice.");
        }

        CartSummary cart = await pricing.PriceAsync(quantities, usesScheduledDays ? pickupDate : null, cancellationToken);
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
            string normalized = promoCode.Trim().ToUpperInvariant();
            appliedPromo = await db.PromoCodes
                .Include(x => x.Recipients)
                .FirstOrDefaultAsync(x => x.Code == normalized, cancellationToken);
            if (appliedPromo is null || !appliedPromo.IsActive)
            {
                throw new ArgumentException("That promo code is not valid.");
            }

            if (appliedPromo.ExpiresOn is { } expires && expires < calendar.Today)
            {
                throw new ArgumentException("That promo code has expired.");
            }

            if (appliedPromo.MaxUses is > 0 && appliedPromo.TimesUsed >= appliedPromo.MaxUses.Value)
            {
                throw new ArgumentException("That promo code has reached its usage limit.");
            }

            if (appliedPromo.IsRestrictedToRecipients)
            {
                string? userEmail = await db.Users.AsNoTracking()
                    .Where(u => u.Id == customerId)
                    .Select(u => u.Email)
                    .FirstOrDefaultAsync(cancellationToken);
                bool allowed = appliedPromo.Recipients.Any(r =>
                    (!string.IsNullOrEmpty(r.UserId) && string.Equals(r.UserId, customerId, StringComparison.Ordinal)) ||
                    (!string.IsNullOrWhiteSpace(userEmail) && string.Equals(r.Email, userEmail, StringComparison.OrdinalIgnoreCase)));
                if (!allowed)
                {
                    throw new ArgumentException("This promo code is reserved for specific customers.");
                }
            }

            discountCents = appliedPromo.CalculateDiscountCents(cart.TotalCents);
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
        await db.SaveChangesAsync(cancellationToken);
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