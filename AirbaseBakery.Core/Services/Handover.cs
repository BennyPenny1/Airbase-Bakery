using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.Core.Services;

/// <summary>
/// What a customer adds to their order later is paid for on its own, so refunds and sales stay exact, but it's all handed over at once:
/// one box label, one confirmation code, one "picked up". The first order's number and code stand for all of it.
/// </summary>
public static class Handover
{
    /// <summary>The same for orders that are handed over together. An order that began as a request can have its own time and place, so it's always alone.</summary>
    private static (string Customer, string? Email, DateOnly Date, string Progress, int Alone) KeyOf(int id, string customerId, string? email, DateOnly date, bool isCustom, string progress) =>
        isCustom || customerId.Length == 0
            ? (string.Empty, null, date, string.Empty, id)
            // Two people can order as guests on one computer, so their email has to match too. And what is bought after a pickup is picked up on its own.
            : (customerId, email?.Trim().ToLowerInvariant(), date, FulfillmentStatuses.Open.Contains(progress) ? FulfillmentStatuses.Pending : progress, 0);

    /// <summary>Orders handed over together, each group with its first order first. Give it only paid ones.</summary>
    public static List<List<Order>> Group(IEnumerable<Order> orders) =>
        orders.OrderBy(o => o.Id)
            .GroupBy(o => KeyOf(o.Id, o.CustomerId, o.GuestEmail, o.PickupDate, o.IsCustomOrder, o.FulfillmentStatus))
            .Select(g => g.ToList())
            .ToList();

    /// <summary>The date of each handover: one for all that a customer picks up at once.</summary>
    public static async Task<List<DateOnly>> DatesAsync(IQueryable<Order> orders, CancellationToken cancellationToken = default) =>
        (await orders.Select(o => new { o.Id, o.CustomerId, o.GuestEmail, o.PickupDate, o.IsCustomOrder, o.FulfillmentStatus }).ToListAsync(cancellationToken))
        .Select(o => KeyOf(o.Id, o.CustomerId, o.GuestEmail, o.PickupDate, o.IsCustomOrder, o.FulfillmentStatus))
        .Distinct()
        .Select(k => k.Date)
        .ToList();

    /// <summary>The paid orders handed over with this one, itself included, first one first. Only itself when there are none.</summary>
    public static async Task<List<Order>> WithAsync(StoreDbContext db, Order order, CancellationToken cancellationToken = default)
    {
        if (order.IsCustomOrder || order.CustomerId.Length == 0)
        {
            return [order];
        }

        List<Order> sameDay = await db.Orders.Include(o => o.Items)
            .Where(o => o.CustomerId == order.CustomerId && o.PickupDate == order.PickupDate && !o.IsCustomOrder && o.PaymentStatus == PaymentStatuses.Paid)
            .ToListAsync(cancellationToken);
        List<Order> together = Group(sameDay.Append(order).DistinctBy(o => o.Id))
            .First(g => g.Any(o => o.Id == order.Id))
            .Where(o => o.PaymentStatus == PaymentStatuses.Paid)
            .ToList();
        return together.Count == 0 ? [order] : together;
    }

    /// <summary>All of it as one order, only to show. Never save it, or make a confirmation code from it.</summary>
    public static Order Merge(IReadOnlyList<Order> orders)
    {
        if (orders.Count == 1)
        {
            return orders[0];
        }

        Order first = orders[0];
        return new Order
        {
            Id = first.Id,
            CustomerId = first.CustomerId,
            GuestName = first.GuestName,
            GuestEmail = first.GuestEmail,
            GuestKey = first.GuestKey,
            PickupDate = first.PickupDate,
            CreatedAt = first.CreatedAt,
            PaidAt = first.PaidAt,
            PaymentStatus = first.PaymentStatus,
            FulfillmentStatus = first.FulfillmentStatus,
            ConfirmationCode = first.ConfirmationCode,
            Boxes = first.Boxes,
            CustomerNotes = Joined(orders.Select(o => o.CustomerNotes), "\n"),
            GiftName = Joined(orders.Select(o => o.GiftName), " + "),
            PromoName = Joined(orders.Where(o => o.DiscountCents > 0).Select(o => o.PromoLabel), ", "),
            DiscountCents = orders.Sum(o => o.DiscountCents),
            RefundedCents = orders.Sum(o => o.RefundedCents),
            RefundedBy = first.RefundedBy,
            Items = orders.SelectMany(o => o.Items)
                .GroupBy(i => (i.ProductId, i.ProductName, i.IsFee, i.Charge))
                .Select(g => new OrderItem
                {
                    Id = g.First().Id,
                    OrderId = first.Id,
                    ProductId = g.Key.ProductId,
                    ProductName = g.Key.ProductName,
                    IsFee = g.Key.IsFee,
                    Charge = g.Key.Charge,
                    UnitPriceCents = g.First().UnitPriceCents,
                    UnitCostCents = g.First().UnitCostCents,
                    Quantity = g.Sum(i => i.Quantity),
                    LineTotalCents = g.Sum(i => i.GetLineTotalCents()),
                    Notes = g.SelectMany(i => i.Notes).ToList()
                })
                .ToList()
        };
    }

    private static string? Joined(IEnumerable<string?> parts, string between)
    {
        string all = string.Join(between, parts.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p!.Trim()).Distinct(StringComparer.OrdinalIgnoreCase));
        return all.Length == 0 ? null : all;
    }
}
