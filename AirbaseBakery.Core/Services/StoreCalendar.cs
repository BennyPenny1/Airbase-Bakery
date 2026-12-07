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

    private readonly TimeZoneInfo timeZone =
        TimeZoneInfo.FindSystemTimeZoneById(options?.Value.TimeZoneId ?? new StoreOptions().TimeZoneId);

    public DateOnly Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(clock.GetUtcNow(), timeZone).DateTime);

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
        CancellationToken cancellationToken = default) =>
        date >= await EarliestPickupAsync(productIds, cancellationToken) &&
        !await db.BlockedDates.AnyAsync(x => x.Date == date, cancellationToken);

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