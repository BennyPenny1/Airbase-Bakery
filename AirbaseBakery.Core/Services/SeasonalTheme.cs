using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.Core.Services;

/// <summary>The season the storefront is showing, and the first pickup date one of its bakes can be ordered for.</summary>
public sealed record StorefrontSeason(Season Season, DateOnly? BakesOn);

/// <summary>Which season's banner and effect the storefront shows, and the owner's switches for them.</summary>
public class SeasonalTheme(StoreDbContext db, StoreCalendar calendar)
{
    /// <summary>Today's season unless the owner turned it off. <paramref name="previewKey"/> shows any season instead.</summary>
    public async Task<StorefrontSeason?> GetAsync(string? previewKey = null, CancellationToken cancellationToken = default)
    {
        Season? season = Seasons.Find(previewKey) ?? await TodaysSeasonAsync(cancellationToken);
        if (season is null)
        {
            return null;
        }

        DateOnly today = calendar.Today;
        DateOnly? bakesOn = await db.PickupDays
            .Where(d => d.IsPublished && !d.OrdersClosedManually && d.Date >= today &&
                        (d.OrderCutoffDate == null || d.OrderCutoffDate >= today) &&
                        d.Items.Any(i => i.Product!.IsAvailable && i.Product.PriceCents > 0 && i.Product.SeasonKeys.Contains(season.Key)))
            .MinAsync(d => (DateOnly?)d.Date, cancellationToken);
        return new StorefrontSeason(season, bakesOn);
    }

    public async Task<(bool Enabled, IReadOnlyList<string> DisabledSeasonKeys)> GetSwitchesAsync(
        CancellationToken cancellationToken = default)
    {
        StoreSettings settings = await db.StoreSettings.AsNoTracking().OrderBy(x => x.Id)
            .FirstOrDefaultAsync(cancellationToken) ?? new StoreSettings();
        return (settings.SeasonalThemeEnabled, settings.DisabledSeasonKeys);
    }

    public async Task SaveSwitchesAsync(
        bool enabled,
        IReadOnlyCollection<string> enabledSeasonKeys,
        CancellationToken cancellationToken = default)
    {
        StoreSettings? settings = await db.StoreSettings.OrderBy(x => x.Id).FirstOrDefaultAsync(cancellationToken);
        if (settings is null)
        {
            db.StoreSettings.Add(settings = new StoreSettings { MinimumNoticeDays = StoreCalendar.DefaultNoticeDays, });
        }

        settings.SeasonalThemeEnabled = enabled;
        settings.DisabledSeasonKeys = Seasons.All.Select(s => s.Key).Except(enabledSeasonKeys).ToList();
        await db.SaveChangesAsync(cancellationToken);
    }

    private async Task<Season?> TodaysSeasonAsync(CancellationToken cancellationToken)
    {
        if (Seasons.On(calendar.Today) is not { } season)
        {
            return null;
        }

        (bool enabled, IReadOnlyList<string> disabled) = await GetSwitchesAsync(cancellationToken);
        return enabled && !disabled.Contains(season.Key) ? season : null;
    }
}
