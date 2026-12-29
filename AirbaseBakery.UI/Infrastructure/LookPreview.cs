using AirbaseBakery.Core.Models;

namespace AirbaseBakery.UI.Infrastructure;

/// <summary>What the bar at the bottom of the storefront flips through while the owner tries out a season or theme.</summary>
/// <param name="Noun">"season" or "theme".</param>
/// <param name="Field">The name of the choice in the address.</param>
/// <param name="Action">Where a choice is sent.</param>
/// <param name="ReplaceQuestion">Asked before the choice replaces what the site has now, if that would be lost.</param>
/// <param name="ReturnUrl">The page being looked at, when <paramref name="Action"/> is somewhere else.</param>
public sealed record LookPreview(
    string Noun,
    string Field,
    string Action,
    string? ReturnUrl,
    string BackUrl,
    string CurrentKey,
    IReadOnlyList<(string Key, string Name)> Options,
    string? ReplaceQuestion = null)
{
    public bool IsTheme => Noun == "theme";

    public (string Key, string Name) Step(int by)
    {
        int index = Options.TakeWhile(option => option.Key != CurrentKey).Count();
        return Options[(index + by + Options.Count) % Options.Count];
    }

    public string UrlFor(string key) =>
        $"{Action}?{Field}={Uri.EscapeDataString(key)}" +
        (ReturnUrl is null ? string.Empty : "&returnUrl=" + Uri.EscapeDataString(ReturnUrl));

    /// <summary>Null unless the owner is trying something out. A season wins, because it is in the address.</summary>
    public static async Task<LookPreview?> CurrentAsync(
        StorefrontSeasonReader seasons, SiteThemeReader themes, HttpRequest request)
    {
        string path = request.PathBase + request.Path;
        if (seasons.Preview is { } season)
        {
            return new LookPreview(
                "season", "season", path, null, "/Owner/Season?key=" + season.Key, season.Key,
                Seasons.All.Select(s => (s.Key, s.Name)).ToList());
        }

        if (await themes.GetPreviewAsync() is { } palette)
        {
            return new LookPreview(
                "theme", "palette", "/theme-preview", path + request.QueryString, "/theme-preview/stop", palette.Key,
                (await themes.GetPalettesAsync()).Select(p => (p.Key, p.Name)).ToList(),
                await themes.ReplaceQuestionAsync());
        }

        return null;
    }
}
