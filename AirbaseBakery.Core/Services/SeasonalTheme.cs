using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.Core.Services;

/// <summary>The season the storefront is showing. <paramref name="HasBakes"/> is true when one of its bakes is available.</summary>
public sealed record StorefrontSeason(Season Season, bool HasBakes)
{
    public string BannerText => HasBakes ? Season.BakesMessage : Season.Greeting;
}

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

        bool hasBakes = await db.Products.AnyAsync(
            p => p.IsAvailable && p.PriceCents > 0 && p.SeasonKeys.Contains(season.Key),
            cancellationToken);
        return new StorefrontSeason(season, hasBakes);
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
