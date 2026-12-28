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
    int? RemainingStock,
    int? EffectiveCap,
    int MaxOrderableQuantity)
{
    /// <summary>Fewer left, or fewer for each customer, than the smallest order counts too, because nobody could buy those.</summary>
    public bool IsSoldOut => Math.Clamp(Product.MinimumQuantity, 1, CartLimits.MaxQuantityPerProduct) is var least && (RemainingStock < least || Item.MaxPerOrder < least);
    public bool IsLowStock => !IsSoldOut && RemainingStock is > 0 && (RemainingStock.Value <= 6 || (EffectiveCap is > 0 && RemainingStock.Value * 4 <= EffectiveCap.Value));
    public int PercentRemaining => EffectiveCap is not > 0 ? 100 : Math.Clamp((int)Math.Round((RemainingStock ?? EffectiveCap.Value) * 100.0 / EffectiveCap.Value), 0, 100);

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
    int TotalReserved)
{
    /// <summary>A day with custom orders only, which was never opened to everyone.</summary>
    public static PickupDaySnapshot Private(DateOnly date) =>
        new(new PickupDay { Date = date, Title = "Private pickups only" }, [], 0, true, 0);

    /// <summary>Paid custom orders for the day. They don't use up its limits, but they are orders to bake.</summary>
    public int CustomOrderCount { get; init; }
    public int CustomRolls { get; init; }
    public int AllPaidOrders => PaidOrderCount + CustomOrderCount;

    public bool IsPrivate => PickupDay.Id == 0;

    public int? TotalStockLimit
    {
        get
        {
            if (PickupDay.MaxTotalRolls is > 0)
            {
                if (Items.Count > 0 && Items.All(x => x.Item.StockLimit is > 0))
                {
                    return Math.Min(PickupDay.MaxTotalRolls.Value, Items.Sum(x => x.Item.StockLimit!.Value));
                }

                return PickupDay.MaxTotalRolls.Value;
            }

            if (Items.Count > 0 && Items.All(x => x.Item.StockLimit is > 0))
            {
                return Items.Sum(x => x.Item.StockLimit!.Value);
            }

            return null;
        }
    }

    public int? TotalRemaining
    {
        get
        {
            if (PickupDay.MaxTotalRolls is > 0)
            {
                int dayRemaining = Math.Max(0, PickupDay.MaxTotalRolls.Value - TotalReserved);
                if (Items.Count > 0 && Items.All(x => x.Item.StockLimit is > 0))
                {
                    return Math.Min(dayRemaining, Items.Sum(x => Math.Max(0, x.Item.StockLimit!.Value - x.ReservedQuantity)));
                }

                return dayRemaining;
            }

            if (Items.Count > 0 && Items.All(x => x.Item.StockLimit is > 0))
            {
                return Items.Sum(x => x.RemainingStock ?? 0);
            }

            return null;
        }
    }

    public bool IsSoldOut => Items.Count == 0 || TotalRemaining is <= 0 || Items.All(x => x.IsSoldOut);
    public bool IsOrderable => PickupDay.IsPublished && !IsOrderCutoffPassed && !IsSoldOut;
}

/// <summary>
/// Manages scheduled pickup dates ("bake drops"), per-day menus, live remaining stock,
/// per-order maximums, and day-specific sale pricing.
/// </summary>
public class PickupScheduleService(StoreDbContext db, StoreCalendar calendar)
{
    /// <summary>
    /// The shopper this availability is for. Rolls held by their own unfinished checkout still count as available
    /// to them, so going back to the cart never tells them their own rolls are sold out.
    /// </summary>
    public string? CurrentCustomerId { get; set; }

    /// <summary>Whether anything can be ordered right now. If not, nobody is sent to the shop or told about a code.</summary>
    public async Task<bool> IsTakingOrdersAsync(CancellationToken cancellationToken = default) =>
        !(await calendar.GetOrderPauseAsync(cancellationToken)).IsPaused &&
        (await GetUpcomingPickupDaysAsync(cancellationToken: cancellationToken)).Any(d => d.IsOrderable && d.Items.Any(i => !i.IsSoldOut));

    /// <summary>Whether anything can be ordered that the promo is for.</summary>
    public async Task<bool> CanUseAsync(PromoCode promo, CancellationToken cancellationToken = default)
    {
        if (promo.BakeIds.Count == 0 && promo.GiftProductId is null)
        {
            return true;
        }

        List<Product> open = (await GetUpcomingPickupDaysAsync(cancellationToken: cancellationToken))
            .Where(d => d.IsOrderable).SelectMany(d => d.Items).Where(i => !i.IsSoldOut).Select(i => i.Product).ToList();
        return (promo.BakeIds.Count == 0 || open.Exists(p => promo.BakeIds.Contains(p.Id))) &&
               (promo.GiftProductId is not { } gift || open.Exists(p => p.Id == gift));
    }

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
            query = OpenToCustomers(query);
        }

        List<PickupDay> days = await query.OrderBy(d => d.Date).ToListAsync(cancellationToken);
        if (!includeUnpublished)
        {
            days.ForEach(RemoveUnavailableFlavors);
        }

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
            query = OpenToCustomers(query);
        }

        PickupDay? day = await query.FirstOrDefaultAsync(cancellationToken);
        if (day is null)
        {
            return null;
        }

        if (!includeUnpublished)
        {
            RemoveUnavailableFlavors(day);
        }

        List<PickupDaySnapshot> snapshots = await BuildSnapshotsAsync([day], cancellationToken);
        return snapshots.FirstOrDefault();
    }

    /// <summary>The pickup date with the lineup customers can order, for emails about it.</summary>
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

        RemoveUnavailableFlavors(day);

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
            return $"Ordering for {Format.WeekdayAndDay(pickupDate)} has closed. Please choose another pickup date.";
        }

        if (snapshot.PickupDay.MaxTotalRolls is > 0)
        {
            int requestedTotalRolls = quantities.Values.Sum();
            int dayRemaining = Math.Max(0, snapshot.PickupDay.MaxTotalRolls.Value - snapshot.TotalReserved);
            if (requestedTotalRolls > dayRemaining)
            {
                return dayRemaining == 0
                    ? $"Pickup for {Format.WeekdayAndDay(pickupDate)} is sold out. Please choose another pickup date."
                    : $"Only {dayRemaining} left in total for {Format.MonthDay(pickupDate)}.";
            }
        }

        Dictionary<int, PickupDayItemSnapshot> byProduct = snapshot.Items.ToDictionary(x => x.Product.Id);
        foreach ((int productId, int qty) in quantities)
        {
            if (!byProduct.TryGetValue(productId, out PickupDayItemSnapshot? item))
            {
                return "One or more items in your cart are not on the lineup for that pickup date.";
            }

            int minimum = Math.Clamp(item.Product.MinimumQuantity, 1, CartLimits.MaxQuantityPerProduct);
            if (qty < minimum)
            {
                return $"{item.Product.Name} requires a minimum order of {BakeCount.Of(minimum, item.Product.Type)}.";
            }

            if (CartLimits.RoundDown(qty, item.Product.QuantityStep) != qty)
            {
                return $"{item.Product.Name} is sold in sets of {item.Product.QuantityStep}.";
            }

            if (item.IsSoldOut)
            {
                return $"Sorry, someone beat you to the last {item.Product.Name} for {Format.MonthDay(pickupDate)}. You haven't been charged.";
            }

            if (item.Item.MaxPerOrder is > 0 && qty > item.Item.MaxPerOrder.Value)
            {
                return $"{item.Product.Name} is limited to {BakeCount.Of(item.Item.MaxPerOrder.Value, item.Product.Type)} per order on {Format.MonthDay(pickupDate)}.";
            }

            if (item.RemainingStock is int rem && qty > rem)
            {
                return $"Only {BakeCount.Of(rem, item.Product.Type)} of {item.Product.Name} left for {Format.MonthDay(pickupDate)}.";
            }
        }

        return null;
    }

    /// <summary>On the website, and not on a day the owner has taken off.</summary>
    private IQueryable<PickupDay> OpenToCustomers(IQueryable<PickupDay> days) =>
        days.Where(d => d.IsPublished && !db.BlockedDates.Any(b => b.Date == d.Date));

    /// <summary>Customers never see a bake without a price. An archived one, or one without a photo, is there because the owner chose it, so it sells like any other.</summary>
    private static void RemoveUnavailableFlavors(PickupDay day) =>
        day.Items = day.Items.Where(i => i.Product.PriceCents > 0).ToList();

    /// <summary>A date as it would be with this setup, before it is saved. Its items need their products.</summary>
    public async Task<PickupDaySnapshot> PlannedAsync(PickupDay day, CancellationToken cancellationToken = default) =>
        (await BuildSnapshotsAsync([day], cancellationToken))[0];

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

        // What a customer added later is part of the same order, as in the orders list.
        Dictionary<DateOnly, int> orderCountsByDate = (await Handover.DatesAsync(
                db.Orders.Where(o => o.PaymentStatus == PaymentStatuses.Paid && !o.IsCustomOrder && dates.Contains(o.PickupDate)),
                cancellationToken))
            .CountBy(d => d)
            .ToDictionary();

        var reservedLines = await db.OrderItems.AsNoTracking()
            .Where(i => (i.Order.PaymentStatus == PaymentStatuses.Paid ||
                         i.Order.PaymentStatus == PaymentStatuses.Refunding ||
                         (i.Order.PaymentStatus == PaymentStatuses.Pending && i.Order.CustomerId != CurrentCustomerId)) &&
                        !i.Order.IsCustomOrder &&
                        dates.Contains(i.Order.PickupDate))
            .Select(i => new { i.Order.PickupDate, i.ProductId, i.Quantity })
            .ToListAsync(cancellationToken);

        Dictionary<DateOnly, int> reservedByDate = reservedLines
            .GroupBy(x => x.PickupDate)
            .ToDictionary(g => g.Key, g => g.Sum(x => x.Quantity));
        Dictionary<(DateOnly Date, int? ProductId), int> reservedByDateAndProduct = reservedLines
            .GroupBy(x => (x.PickupDate, x.ProductId))
            .ToDictionary(g => g.Key, g => g.Sum(x => x.Quantity));

        var customOrders = (await db.Orders.AsNoTracking()
                .Where(o => o.PaymentStatus == PaymentStatuses.Paid && o.IsCustomOrder && dates.Contains(o.PickupDate))
                .Select(o => new { o.PickupDate, Rolls = o.Items.Where(i => !i.IsFee).Sum(i => i.Quantity) })
                .ToListAsync(cancellationToken))
            .ToLookup(o => o.PickupDate, o => o.Rolls);

        var result = new List<PickupDaySnapshot>(days.Count);
        foreach (PickupDay day in days)
        {
            int paidCount = orderCountsByDate.GetValueOrDefault(day.Date);
            bool cutoffPassed = day.OrdersClosedManually || day.Date < today || (day.OrderCutoffDate is { } cutoff && today > cutoff);

            // Every roll sold or held for the date counts, even a flavor since taken off the lineup.
            int dayReservedTotal = reservedByDate.GetValueOrDefault(day.Date);
            int? dayRemainingRolls = day.MaxTotalRolls is > 0 ? Math.Max(0, day.MaxTotalRolls.Value - dayReservedTotal) : null;

            var itemSnapshots = day.Items
                .OrderBy(i => i.SortOrder)
                .ThenBy(i => i.Product.DisplayOrder ?? int.MaxValue)
                .ThenBy(i => i.Product.Name)
                .Select(item =>
                {
                    int reserved = reservedByDateAndProduct.GetValueOrDefault((day.Date, item.ProductId));
                    int? flavorRemaining = item.StockLimit is > 0 ? Math.Max(0, item.StockLimit.Value - reserved) : null;
                    int? remaining = Fewer(dayRemainingRolls, flavorRemaining);
                    int? effectiveCap = Fewer(day.MaxTotalRolls is > 0 ? day.MaxTotalRolls : null, item.StockLimit is > 0 ? item.StockLimit : null);
                    int perOrderCap = item.MaxPerOrder is > 0
                        ? Math.Min(item.MaxPerOrder.Value, CartLimits.MaxQuantityPerProduct)
                        : CartLimits.MaxQuantityPerProduct;
                    int maxOrderable = CartLimits.RoundDown(remaining is int rem ? Math.Min(rem, perOrderCap) : perOrderCap, item.Product.QuantityStep);
                    bool isOnSale = item.IsOnSale(item.Product);
                    int effectivePrice = item.GetEffectiveUnitPriceCents(item.Product);

                    return new PickupDayItemSnapshot(
                        item,
                        item.Product,
                        effectivePrice,
                        isOnSale,
                        reserved,
                        remaining,
                        effectiveCap,
                        maxOrderable);
                })
                .ToList();

            result.Add(new PickupDaySnapshot(day, itemSnapshots, paidCount, cutoffPassed, dayReservedTotal)
            {
                CustomOrderCount = customOrders[day.Date].Count(),
                CustomRolls = customOrders[day.Date].Sum()
            });
        }

        return result;

        // No limit on one side leaves the other.
        static int? Fewer(int? a, int? b) => a is null ? b : b is null ? a : Math.Min(a.Value, b.Value);
    }
}
