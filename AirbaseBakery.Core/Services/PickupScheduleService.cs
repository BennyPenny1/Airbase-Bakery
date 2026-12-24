using AirbaseBakery.Core.Cart;
using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.Core.Services;

public sealed record PickupDayItemSnapshot(
    PickupDayItem Item,
    Product Product,
    int EffectiveUnitPriceCents,
    bool IsOnSale,
    int ReservedQuantity,
    int RemainingStock,
    int MaxOrderableQuantity)
{
    public bool IsSoldOut => RemainingStock <= 0;
    public bool IsLowStock => !IsSoldOut && (RemainingStock <= 6 || (Item.StockLimit > 0 && RemainingStock * 4 <= Item.StockLimit));
    public int PercentRemaining => Item.StockLimit <= 0 ? 0 : Math.Clamp((int)Math.Round(RemainingStock * 100.0 / Item.StockLimit), 0, 100);

    public int? EffectiveRollingStartQuantity =>
        Item.DisableRollingPricing
            ? null
            : Item.RollingPriceStartQuantityOverride ?? Product.RollingPriceStartQuantity;

    public int? EffectiveRollingAdditionalPriceCents =>
        Item.DisableRollingPricing
            ? null
            : Item.RollingAdditionalPriceCentsOverride ?? Product.RollingAdditionalPriceCents;

    public bool HasRollingPricing =>
        EffectiveRollingStartQuantity is >= 1 &&
        EffectiveRollingAdditionalPriceCents is > 0 &&
        EffectiveRollingAdditionalPriceCents < EffectiveUnitPriceCents;

    public long CalculateLineTotalCents(int quantity)
    {
        if (quantity <= 0)
        {
            return 0;
        }

        if (!HasRollingPricing || quantity <= EffectiveRollingStartQuantity!.Value)
        {
            return (long)EffectiveUnitPriceCents * quantity;
        }

        int baseQty = EffectiveRollingStartQuantity.Value;
        int extraQty = quantity - baseQty;
        return (long)EffectiveUnitPriceCents * baseQty + (long)EffectiveRollingAdditionalPriceCents!.Value * extraQty;
    }

    public long CalculateSavingsCents(int quantity) =>
        Math.Max(0, (long)EffectiveUnitPriceCents * Math.Max(0, quantity) - CalculateLineTotalCents(quantity));
}

public sealed record PickupDaySnapshot(
    PickupDay PickupDay,
    IReadOnlyList<PickupDayItemSnapshot> Items,
    int PaidOrderCount,
    bool IsOrderCutoffPassed,
    bool IsAtOrderCapacity)
{
    public int TotalStockLimit => Items.Sum(x => x.Item.StockLimit);
    public int TotalReserved => Items.Sum(x => x.ReservedQuantity);
    public int TotalRemaining => Items.Sum(x => x.RemainingStock);
    public bool IsSoldOut => Items.Count == 0 || TotalRemaining <= 0 || IsAtOrderCapacity;
    public bool IsOrderable => PickupDay.IsPublished && !IsOrderCutoffPassed && !IsSoldOut;
    public bool IsFreeRefundOpen(DateOnly today) =>
        PickupDay.FreeRefundDeadlineDate is { } deadline && today <= deadline && today <= PickupDay.Date;
}

/// <summary>
/// Manages scheduled pickup dates ("bake drops"), per-day menus, live remaining stock,
/// per-order maximums, and day-specific sale pricing.
/// </summary>
public class PickupScheduleService(StoreDbContext db, StoreCalendar calendar)
{
    /// <summary>
    /// True once the owner has scheduled at least one pickup date.
    /// When false, the storefront gracefully supports legacy open-calendar mode.
    /// </summary>
    public Task<bool> UsesScheduledPickupDaysAsync(CancellationToken cancellationToken = default) =>
        db.PickupDays.AsNoTracking().AnyAsync(cancellationToken);

    public async Task<List<PickupDaySnapshot>> GetUpcomingPickupDaysAsync(
        bool includeUnpublished = false,
        CancellationToken cancellationToken = default)
    {
        DateOnly today = calendar.Today;
        IQueryable<PickupDay> query = db.PickupDays.AsNoTracking()
            .Include(d => d.Items)
            .ThenInclude(i => i.Product)
            .ThenInclude(p => p.Images)
            .Where(d => d.Date >= today);

        if (!includeUnpublished)
        {
            query = query.Where(d => d.IsPublished);
        }

        List<PickupDay> days = await query.OrderBy(d => d.Date).ToListAsync(cancellationToken);
        return await BuildSnapshotsAsync(days, cancellationToken);
    }

    public async Task<List<PickupDaySnapshot>> GetAllPickupDaysAsync(CancellationToken cancellationToken = default)
    {
        List<PickupDay> days = await db.PickupDays.AsNoTracking()
            .Include(d => d.Items)
            .ThenInclude(i => i.Product)
            .ThenInclude(p => p.Images)
            .OrderByDescending(d => d.Date)
            .ToListAsync(cancellationToken);
        return await BuildSnapshotsAsync(days, cancellationToken);
    }

    public async Task<PickupDaySnapshot?> GetPickupDayAsync(
        DateOnly date,
        bool includeUnpublished = false,
        CancellationToken cancellationToken = default)
    {
        IQueryable<PickupDay> query = db.PickupDays.AsNoTracking()
            .Include(d => d.Items)
            .ThenInclude(i => i.Product)
            .ThenInclude(p => p.Images)
            .Where(d => d.Date == date);

        if (!includeUnpublished)
        {
            query = query.Where(d => d.IsPublished);
        }

        PickupDay? day = await query.FirstOrDefaultAsync(cancellationToken);
        if (day is null)
        {
            return null;
        }

        List<PickupDaySnapshot> snapshots = await BuildSnapshotsAsync([day], cancellationToken);
        return snapshots.FirstOrDefault();
    }

    public async Task<PickupDaySnapshot?> GetPickupDayByIdAsync(
        int id,
        CancellationToken cancellationToken = default)
    {
        PickupDay? day = await db.PickupDays.AsNoTracking()
            .Include(d => d.Items)
            .ThenInclude(i => i.Product)
            .ThenInclude(p => p.Images)
            .FirstOrDefaultAsync(d => d.Id == id, cancellationToken);
        if (day is null)
        {
            return null;
        }

        List<PickupDaySnapshot> snapshots = await BuildSnapshotsAsync([day], cancellationToken);
        return snapshots.FirstOrDefault();
    }

    /// <summary>
    /// Validates whether a customer's cart can be ordered for <paramref name="pickupDate"/> when scheduled pickup days are in use.
    /// Returns null if valid, or a customer-facing error message.
    /// </summary>
    public async Task<string?> ValidateOrderForPickupDayAsync(
        DateOnly pickupDate,
        IReadOnlyDictionary<int, int> quantities,
        CancellationToken cancellationToken = default)
    {
        PickupDaySnapshot? snapshot = await GetPickupDayAsync(pickupDate, includeUnpublished: false, cancellationToken);
        if (snapshot is null)
        {
            return "That pickup date is not currently open for orders. Please choose an available pickup date.";
        }

        if (pickupDate < calendar.Today)
        {
            return "That pickup date has already passed. Please choose an upcoming pickup date.";
        }

        if (snapshot.IsOrderCutoffPassed)
        {
            return $"Ordering for {pickupDate:dddd, MMMM d} has closed. Please choose another pickup date.";
        }

        if (snapshot.IsAtOrderCapacity)
        {
            return $"Pickup for {pickupDate:dddd, MMMM d} is full. Please choose another pickup date.";
        }

        if (await db.BlockedDates.AnyAsync(x => x.Date == pickupDate, cancellationToken))
        {
            return "That pickup date is closed.";
        }

        Dictionary<int, PickupDayItemSnapshot> byProduct = snapshot.Items.ToDictionary(x => x.Product.Id);
        foreach ((int productId, int qty) in quantities)
        {
            if (!byProduct.TryGetValue(productId, out PickupDayItemSnapshot? item))
            {
                return "One or more items in your cart are not on the menu for that pickup date.";
            }

            int minimum = Math.Clamp(item.Product.MinimumQuantity, 1, CartLimits.MaxQuantityPerProduct);
            if (qty < minimum)
            {
                return $"{item.Product.Name} requires a minimum order of {minimum} rolls.";
            }

            if (item.IsSoldOut)
            {
                return $"{item.Product.Name} is sold out for {pickupDate:MMMM d}.";
            }

            if (item.Item.MaxPerOrder is > 0 && qty > item.Item.MaxPerOrder.Value)
            {
                return $"{item.Product.Name} is limited to {item.Item.MaxPerOrder.Value} rolls per order on {pickupDate:MMMM d}.";
            }

            if (qty > item.RemainingStock)
            {
                return $"Only {item.RemainingStock} {(item.RemainingStock == 1 ? "roll" : "rolls")} of {item.Product.Name} left for {pickupDate:MMMM d}.";
            }
        }

        return null;
    }

    private async Task<List<PickupDaySnapshot>> BuildSnapshotsAsync(
        List<PickupDay> days,
        CancellationToken cancellationToken)
    {
        if (days.Count == 0)
        {
            return [];
        }

        DateOnly today = calendar.Today;
        List<DateOnly> dates = days.Select(d => d.Date).Distinct().ToList();
        int? globalMaxOrders = await calendar.GetMaxOrdersPerDayAsync(cancellationToken);

        var paidOrders = await db.Orders.AsNoTracking()
            .Where(o => o.PaymentStatus == PaymentStatuses.Paid && !o.IsCustomOrder && dates.Contains(o.PickupDate))
            .Select(o => new { o.PickupDate, o.Id })
            .ToListAsync(cancellationToken);

        Dictionary<DateOnly, int> orderCountsByDate = paidOrders
            .GroupBy(o => o.PickupDate)
            .ToDictionary(g => g.Key, g => g.Count());

        var reservedLines = await db.OrderItems.AsNoTracking()
            .Where(i => i.ProductId != null &&
                        i.Order.PaymentStatus == PaymentStatuses.Paid &&
                        !i.Order.IsCustomOrder &&
                        dates.Contains(i.Order.PickupDate))
            .Select(i => new { i.Order.PickupDate, ProductId = i.ProductId!.Value, i.Quantity })
            .ToListAsync(cancellationToken);

        Dictionary<(DateOnly Date, int ProductId), int> reservedByDateAndProduct = reservedLines
            .GroupBy(x => (x.PickupDate, x.ProductId))
            .ToDictionary(g => g.Key, g => g.Sum(x => x.Quantity));

        var result = new List<PickupDaySnapshot>(days.Count);
        foreach (PickupDay day in days)
        {
            int paidCount = orderCountsByDate.GetValueOrDefault(day.Date);
            int? effectiveMaxOrders = day.MaxTotalOrders is > 0 ? day.MaxTotalOrders : globalMaxOrders;
            bool isAtCapacity = effectiveMaxOrders is > 0 && paidCount >= effectiveMaxOrders.Value;
            bool cutoffPassed = day.OrdersClosedManually || day.Date < today || (day.OrderCutoffDate is { } cutoff && today > cutoff);

            var itemSnapshots = day.Items
                .OrderBy(i => i.SortOrder)
                .ThenBy(i => i.Product.DisplayOrder ?? int.MaxValue)
                .ThenBy(i => i.Product.Name)
                .Select(item =>
                {
                    int reserved = reservedByDateAndProduct.GetValueOrDefault((day.Date, item.ProductId));
                    int remaining = Math.Max(0, item.StockLimit - reserved);
                    int perOrderCap = item.MaxPerOrder is > 0
                        ? Math.Min(item.MaxPerOrder.Value, CartLimits.MaxQuantityPerProduct)
                        : CartLimits.MaxQuantityPerProduct;
                    int maxOrderable = Math.Min(remaining, perOrderCap);
                    bool isOnSale = item.IsOnSale(item.Product);
                    int effectivePrice = item.GetEffectiveUnitPriceCents(item.Product);

                    return new PickupDayItemSnapshot(
                        item,
                        item.Product,
                        effectivePrice,
                        isOnSale,
                        reserved,
                        remaining,
                        maxOrderable);
                })
                .ToList();

            result.Add(new PickupDaySnapshot(day, itemSnapshots, paidCount, cutoffPassed, isAtCapacity));
        }

        return result;
    }
}
