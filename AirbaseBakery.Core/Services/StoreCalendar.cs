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

    public DateOnly Today => DayOf(clock.GetUtcNow());

    /// <summary>The day it was at the bakery.</summary>
    public DateOnly DayOf(DateTimeOffset moment) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(moment, GetTimeZone()).DateTime);

    public async Task<int> GetNoticeDaysAsync(CancellationToken cancellationToken = default) =>
        (await db.StoreSettings.AsNoTracking().OrderBy(x => x.Id).FirstOrDefaultAsync(cancellationToken))
        ?.MinimumNoticeDays ??
        DefaultNoticeDays;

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

    /// <summary>Fewest bakes in all for a private pickup date. 1 when the owner hasn't set one.</summary>
    public async Task<int> GetPrivateMinimumAsync(CancellationToken cancellationToken = default) =>
        Math.Max(1, await db.StoreSettings.AsNoTracking().OrderBy(x => x.Id).Select(x => x.PrivatePickupMinimum).FirstOrDefaultAsync(cancellationToken) ?? 1);

    public async Task SetPrivateMinimumAsync(int? minimum, CancellationToken cancellationToken = default)
    {
        StoreSettings? settings = await db.StoreSettings.OrderBy(x => x.Id).FirstOrDefaultAsync(cancellationToken);
        if (settings is null)
        {
            db.StoreSettings.Add(settings = new StoreSettings { MinimumNoticeDays = DefaultNoticeDays, });
        }

        settings.PrivatePickupMinimum = minimum > 1 ? minimum : null;
        await db.SaveChangesAsync(cancellationToken);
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