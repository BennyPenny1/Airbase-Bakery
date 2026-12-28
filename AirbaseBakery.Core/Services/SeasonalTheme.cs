using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.Core.Services;

/// <summary>The season the storefront is showing, and the first pickup date one of its bakes can be ordered for.</summary>
public sealed record StorefrontSeason(Season Season, DateOnly? BakesOn);

/// <summary>Which season's banner and effect the storefront shows, and the owner's switches for them.</summary>
public class SeasonalTheme(StoreDbContext db, StoreCalendar calendar, PickupScheduleService schedule)
{
    /// <summary>Today's season unless the owner turned it off. <paramref name="previewKey"/> shows any season instead.</summary>
    public async Task<StorefrontSeason?> GetAsync(string? previewKey = null, CancellationToken cancellationToken = default)
    {
        Season? season = Seasons.Find(previewKey) ?? await TodaysSeasonAsync(cancellationToken);
        if (season is null)
        {
            return null;
        }

        if ((await calendar.GetOrderPauseAsync(cancellationToken)).IsPaused)
        {
            return new StorefrontSeason(season, null);
        }

        // Only dates in the season itself, and only while one of its bakes can still be bought.
        DateOnly today = calendar.Today;
        SeasonDates run = (await calendar.GetSeasonsAsync(cancellationToken)).CurrentOrNext(season, today);
        List<DateOnly> candidates = await db.PickupDays
            .Where(d => d.IsPublished && !d.OrdersClosedManually && d.Date >= today &&
                        (d.OrderCutoffDate == null || d.OrderCutoffDate >= today) &&
                        d.Items.Any(i => i.Product!.ImagePath != null && i.Product.PriceCents > 0 && i.Product.SeasonKeys.Contains(season.Key)))
            .Where(d => d.Date >= run.Start && d.Date <= run.End)
            .OrderBy(d => d.Date)
            .Select(d => d.Date)
            .ToListAsync(cancellationToken);
        foreach (DateOnly date in candidates)
        {
            if (await schedule.GetPickupDayAsync(date, cancellationToken: cancellationToken) is { IsOrderable: true } day &&
                day.Items.Any(i => !i.IsSoldOut && i.Product.SeasonKeys.Contains(season.Key)))
            {
                return new StorefrontSeason(season, date);
            }
        }

        return new StorefrontSeason(season, null);
    }

    public async Task<(bool Enabled, IReadOnlyList<string> DisabledSeasonKeys)> GetSwitchesAsync(
        CancellationToken cancellationToken = default)
    {
        StoreSettings settings = await db.StoreSettings.AsNoTracking().OrderBy(x => x.Id)
            .FirstOrDefaultAsync(cancellationToken) ?? new StoreSettings();
        return (settings.SeasonalThemeEnabled, settings.DisabledSeasonKeys);
    }

    /// <summary>Turns the look of every season on or off.</summary>
    public Task SetEnabledAsync(bool enabled, CancellationToken cancellationToken = default) =>
        SaveAsync(settings => settings.SeasonalThemeEnabled = enabled, cancellationToken);

    /// <summary>Turns the look of one season on or off.</summary>
    public Task SetSeasonAsync(string seasonKey, bool enabled, CancellationToken cancellationToken = default) =>
        SaveAsync(settings => settings.DisabledSeasonKeys = [.. settings.DisabledSeasonKeys.Where(k => k != seasonKey), .. enabled ? [] : new[] { seasonKey }], cancellationToken);

    private async Task SaveAsync(Action<StoreSettings> change, CancellationToken cancellationToken)
    {
        StoreSettings? settings = await db.StoreSettings.OrderBy(x => x.Id).FirstOrDefaultAsync(cancellationToken);
        if (settings is null)
        {
            db.StoreSettings.Add(settings = new StoreSettings { MinimumNoticeDays = StoreCalendar.DefaultNoticeDays, });
        }

        change(settings);
        await db.SaveChangesAsync(cancellationToken);
    }

    private async Task<Season?> TodaysSeasonAsync(CancellationToken cancellationToken)
    {
        if ((await calendar.GetSeasonsAsync(cancellationToken)).On(calendar.Today) is not { } season)
        {
            return null;
        }

        (bool enabled, IReadOnlyList<string> disabled) = await GetSwitchesAsync(cancellationToken);
        return enabled && !disabled.Contains(season.Key) ? season : null;
    }
}
