using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Options;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AirbaseBakery.Core.Services;

/// <summary>Pickup availability rules: minimum notice in store calendar days and owner-blocked dates.</summary>
public class StoreCalendar(StoreDbContext db, TimeProvider clock, IOptions<StoreOptions>? options = null)
{
    public const int DefaultNoticeDays = 3;

    private readonly TimeZoneInfo fallbackTimeZone =
        TimeZoneInfo.FindSystemTimeZoneById(options?.Value.TimeZoneId ?? new StoreOptions().TimeZoneId);

    private TimeZoneInfo? resolvedTimeZone;

    private TimeZoneInfo GetTimeZone()
    {
        if (resolvedTimeZone is not null)
        {
            return resolvedTimeZone;
        }

        try
        {
            string? dbTz = db.StoreSettings.AsNoTracking()
                .OrderBy(x => x.Id)
                .Select(x => x.TimeZoneId)
                .FirstOrDefault();
            if (!string.IsNullOrWhiteSpace(dbTz) && StoreConfigReader.IsValidTimeZone(dbTz))
            {
                return resolvedTimeZone = TimeZoneInfo.FindSystemTimeZoneById(dbTz);
            }
        }
        catch
        {
            // Fall back cleanly before migrations.
        }

        return resolvedTimeZone = fallbackTimeZone;
    }

    /// <summary>A stored time as the bakery's own clock showed it.</summary>
    public DateTimeOffset Local(DateTimeOffset time) => TimeZoneInfo.ConvertTime(time, GetTimeZone());

    /// <summary>The moment a calendar day starts at the bakery.</summary>
    public DateTimeOffset StartOf(DateOnly day)
    {
        DateTime midnight = day.ToDateTime(TimeOnly.MinValue);
        return new DateTimeOffset(midnight, GetTimeZone().GetUtcOffset(midnight));
    }

    public DateOnly Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(clock.GetUtcNow(), GetTimeZone()).DateTime);

    public async Task<int> GetNoticeDaysAsync(CancellationToken cancellationToken = default) =>
        (await db.StoreSettings.AsNoTracking().OrderBy(x => x.Id).FirstOrDefaultAsync(cancellationToken))
        ?.MinimumNoticeDays ??
        DefaultNoticeDays;

    public async Task SetNoticeDaysAsync(int days, CancellationToken cancellationToken = default)
    {
        StoreSettings? settings = await db.StoreSettings.OrderBy(x => x.Id).FirstOrDefaultAsync(cancellationToken);
        if (settings is null)
        {
            db.StoreSettings.Add(settings = new StoreSettings());
        }

        settings.MinimumNoticeDays = days;
        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>
    /// Notice needed for a cart: the longest of each bake's own notice (its override, or the store default).
    /// With no products, the store default.
    /// </summary>
    public async Task<int> GetNoticeDaysAsync(
        IEnumerable<int>? productIds,
        CancellationToken cancellationToken = default)
    {
        int defaultDays = await GetNoticeDaysAsync(cancellationToken);
        List<int> ids = productIds?.Distinct().ToList() ?? [];
        if (ids.Count == 0)
        {
            return defaultDays;
        }

        List<int?> overrides = await db.Products.AsNoTracking()
            .Where(p => ids.Contains(p.Id))
            .Select(p => p.NoticeDaysOverride)
            .ToListAsync(cancellationToken);
        return overrides.Count == 0 ? defaultDays : overrides.Max(o => o ?? defaultDays);
    }

    public async Task<DateOnly> EarliestPickupAsync(
        IEnumerable<int>? productIds = null,
        CancellationToken cancellationToken = default) =>
        Today.AddDays(await GetNoticeDaysAsync(productIds, cancellationToken));

    public async Task<bool> IsAvailableAsync(
        DateOnly date,
        IEnumerable<int>? productIds = null,
        CancellationToken cancellationToken = default)
    {
        if (date < await EarliestPickupAsync(productIds, cancellationToken) ||
            await db.BlockedDates.AnyAsync(x => x.Date == date, cancellationToken))
        {
            return false;
        }

        int? maxOrders = await GetMaxOrdersPerDayAsync(cancellationToken);
        if (maxOrders is > 0)
        {
            int paidCount = await db.Orders.CountAsync(
                o => o.PickupDate == date && o.PaymentStatus == PaymentStatuses.Paid,
                cancellationToken);
            if (paidCount >= maxOrders.Value)
            {
                return false;
            }
        }

        return true;
    }

    public async Task<(bool IsPaused, string? Message)> GetOrderPauseAsync(
        CancellationToken cancellationToken = default)
    {
        StoreSettings? settings =
            await db.StoreSettings.AsNoTracking().OrderBy(x => x.Id).FirstOrDefaultAsync(cancellationToken);
        return settings is null ? (false, null) : (settings.OrdersPaused, settings.OrdersPausedMessage);
    }

    public async Task SetOrderPauseAsync(
        bool paused,
        string? message,
        CancellationToken cancellationToken = default)
    {
        StoreSettings? settings = await db.StoreSettings.OrderBy(x => x.Id).FirstOrDefaultAsync(cancellationToken);
        if (settings is null)
        {
            db.StoreSettings.Add(settings = new StoreSettings { MinimumNoticeDays = DefaultNoticeDays, });
        }

        settings.OrdersPaused = paused;
        settings.OrdersPausedMessage = string.IsNullOrWhiteSpace(message) ? null : message.Trim();
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task<int?> GetMaxOrdersPerDayAsync(CancellationToken cancellationToken = default) =>
        (await db.StoreSettings.AsNoTracking().OrderBy(x => x.Id).FirstOrDefaultAsync(cancellationToken))
        ?.MaxOrdersPerDay;

    public async Task SetMaxOrdersPerDayAsync(int? maxOrders, CancellationToken cancellationToken = default)
    {
        StoreSettings? settings = await db.StoreSettings.OrderBy(x => x.Id).FirstOrDefaultAsync(cancellationToken);
        if (settings is null)
        {
            db.StoreSettings.Add(settings = new StoreSettings { MinimumNoticeDays = DefaultNoticeDays, });
        }

        settings.MaxOrdersPerDay = maxOrders is > 0 ? maxOrders : null;
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task<List<DateOnly>> UpcomingFullDatesAsync(CancellationToken cancellationToken = default)
    {
        int? maxOrders = await GetMaxOrdersPerDayAsync(cancellationToken);
        if (maxOrders is not > 0)
        {
            return [];
        }

        return await db.Orders.AsNoTracking()
            .Where(o => o.PaymentStatus == PaymentStatuses.Paid && o.PickupDate >= Today)
            .GroupBy(o => o.PickupDate)
            .Where(g => g.Count() >= maxOrders.Value)
            .OrderBy(g => g.Key)
            .Select(g => g.Key)
            .ToListAsync(cancellationToken);
    }

    /// <summary>Returns the calendar feed token, creating one on first use.</summary>
    public async Task<string> GetOrCreateFeedTokenAsync(
        bool regenerate = false,
        CancellationToken cancellationToken = default)
    {
        StoreSettings? settings = await db.StoreSettings.OrderBy(x => x.Id).FirstOrDefaultAsync(cancellationToken);
        if (settings is null)
        {
            db.StoreSettings.Add(settings = new StoreSettings { MinimumNoticeDays = DefaultNoticeDays, });
        }

        if (regenerate || string.IsNullOrEmpty(settings.CalendarFeedToken))
        {
            settings.CalendarFeedToken = Convert
                .ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(24))
                .ToLowerInvariant();
            await db.SaveChangesAsync(cancellationToken);
        }

        return settings.CalendarFeedToken;
    }

    public Task<List<DateOnly>> UpcomingBlockedDatesAsync(CancellationToken cancellationToken = default) =>
        db.BlockedDates.AsNoTracking()
            .Where(x => x.Date >= Today)
            .OrderBy(x => x.Date)
            .Select(x => x.Date)
            .ToListAsync(cancellationToken);
}