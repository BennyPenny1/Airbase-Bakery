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

        if (!await calendar.IsAvailableAsync(pickupDate, quantities.Keys, cancellationToken))
        {
            throw new ArgumentException("That pickup date is unavailable or does not meet the minimum notice.");
        }

        CartSummary cart = await pricing.PriceAsync(quantities, cancellationToken);
        if (cart.UnavailableProductIds.Count > 0 || cart.Lines.Count != quantities.Count)
        {
            throw new ArgumentException("One or more products are no longer available. Please review your cart.");
        }

        if (cart.TotalCents > CartLimits.MaxOrderTotalCents)
        {
            throw new ArgumentException("Order total is too large.");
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
            Items = cart.Lines.Select(x => new OrderItem
                {
                    ProductId = x.ProductId, ProductName = x.Name, UnitPriceCents = x.UnitPriceCents,
                    Quantity = x.Quantity, UnitCostCents = unitCosts.GetValueOrDefault(x.ProductId)
                })
                .ToList()
        };
        db.Orders.Add(order);
        await db.SaveChangesAsync(cancellationToken);
        return order;
    }

    public async Task AttachCheckoutSessionAsync(
        Order order,
        string sessionId,
        CancellationToken cancellationToken = default)
    {
        order.StripeSessionId = sessionId;
        await db.SaveChangesAsync(cancellationToken);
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