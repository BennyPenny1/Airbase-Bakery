using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Security;
using AirbaseBakery.Core.Services;

namespace AirbaseBakery.UI.Infrastructure;

/// <summary>The season this request shows. The owner can preview any of them with <c>?season=key</c>.</summary>
public sealed class StorefrontSeasonReader(SeasonalTheme theme, IHttpContextAccessor accessor)
{
    private Task<StorefrontSeason?>? season;

    /// <summary>The season the owner is previewing, or null when nobody is.</summary>
    public Season? Preview =>
        accessor.HttpContext is { } context && context.User.IsInRole(Roles.Owner)
            ? Seasons.Find(context.Request.Query["season"])
            : null;

    /// <summary>Read once per request, because the layout and the homepage both need it.</summary>
    public Task<StorefrontSeason?> GetAsync() =>
        season ??= theme.GetAsync(Preview?.Key, accessor.HttpContext?.RequestAborted ?? CancellationToken.None);
}
