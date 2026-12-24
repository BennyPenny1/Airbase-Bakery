using AirbaseBakery.Core.Security;
using AirbaseBakery.Core.Services;

namespace AirbaseBakery.UI.Infrastructure;

/// <summary>The season this request shows. The owner can preview any of them with <c>?season=key</c>.</summary>
public sealed class StorefrontSeasonReader(SeasonalTheme theme, IHttpContextAccessor accessor)
{
    private Task<StorefrontSeason?>? season;

    /// <summary>Read once per request, because the layout and the homepage both need it.</summary>
    public Task<StorefrontSeason?> GetAsync() => season ??= ReadAsync();

    private Task<StorefrontSeason?> ReadAsync()
    {
        HttpContext? context = accessor.HttpContext;
        string? previewKey = context?.User.IsInRole(Roles.Owner) == true ? context.Request.Query["season"].ToString() : null;
        return theme.GetAsync(previewKey, context?.RequestAborted ?? CancellationToken.None);
    }
}
