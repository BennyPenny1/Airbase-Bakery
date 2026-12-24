using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using AirbaseBakery.UI.Controllers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AirbaseBakery.UI.Infrastructure;

/// <summary>
/// Runtime resolved Little Drum 3-color theme carrying the 3 configurable color tokens
/// (--color-primary, --color-surface, --color-secondary) plus uploaded logos.
/// </summary>
public sealed record ResolvedTheme(
    string Primary,
    string Surface,
    string Secondary,
    string? TextOverride,
    string? MutedOverride,
    string? LogoUrl,
    string? FaviconUrl,
    string? HeroImageUrl,
    string? PresetName)
{
    public string ThemeCss()
    {
        var css = new StringBuilder();

        void SetRaw(string name, string value) =>
            css.Append(CultureInfo.InvariantCulture, $"{name}:{value};");

        // Core 3-color system (Little Drum / Airbase Bakery)
        SetRaw("--color-primary", Primary);
        SetRaw("--color-surface", Surface);
        SetRaw("--color-secondary", Secondary);

        // Bootstrap RGB channels & legacy --ab-* aliases for compatibility
        SetRaw("--bs-primary-rgb", Rgb(Primary));
        SetRaw("--bs-link-color-rgb", Rgb(Primary));
        SetRaw("--bs-link-hover-color-rgb", Rgb(Secondary));
        SetRaw("--ab-blue-700", Primary);
        SetRaw("--ab-cream", Surface);
        SetRaw("--ab-ink", TextOverride ?? Primary);
        if (!string.IsNullOrWhiteSpace(MutedOverride))
        {
            SetRaw("--ab-muted", MutedOverride);
        }

        return ":root{" + css + "}";
    }

    private static string Rgb(string hex)
    {
        string h = hex[1..];
        if (h.Length == 3)
        {
            h = string.Concat(h.Select(x => $"{x}{x}"));
        }

        return $"{Convert.ToInt32(h[..2], 16)}, {Convert.ToInt32(h[2..4], 16)}, {Convert.ToInt32(h[4..6], 16)}";
    }
}

/// <summary>Reads the owner's saved <see cref="SiteTheme"/> overrides and merges them with Airbase Bakery defaults.</summary>
public sealed partial class SiteThemeReader(StoreDbContext db, IOptions<BrandingOptions> branding)
{
    public const string DefaultPrimary = "#1E324A";
    public const string DefaultSurface = "#F5F3EE";
    public const string DefaultSecondary = "#B87D3B";

    private ResolvedTheme? cached;

    public async Task<ResolvedTheme> GetAsync(CancellationToken cancellationToken = default)
    {
        if (cached is not null)
        {
            return cached;
        }

        SiteTheme? custom = null;
        try
        {
            custom = await db.SiteThemes.AsNoTracking()
                .FirstOrDefaultAsync(t => t.Id == SiteTheme.SettingsId, cancellationToken);
        }
        catch
        {
            // During error pages or before migrations, fall back cleanly to defaults.
        }

        cached = Merge(custom, branding.Value);
        return cached;
    }

    public ResolvedTheme GetDefault() => Merge(null, branding.Value);

    public static ResolvedTheme Merge(SiteTheme? custom, BrandingOptions defaults)
    {
        ThemeColors c = defaults.Colors;
        string Pick(string? overrideHex, string? fallbackHex, string hardcoded) =>
            IsValidHex(overrideHex) ? overrideHex! : IsValidHex(fallbackHex) ? fallbackHex! : hardcoded;

        string? logoUrl = !string.IsNullOrWhiteSpace(custom?.LogoImagePath)
            ? MediaController.MediaUrl(custom.LogoImagePath, 480)
            : defaults.SafeLogoUrl;
        string? faviconUrl = !string.IsNullOrWhiteSpace(custom?.FaviconImagePath)
            ? MediaController.MediaUrl(custom.FaviconImagePath, 160)
            : logoUrl;
        string? heroUrl = !string.IsNullOrWhiteSpace(custom?.HeroImagePath)
            ? MediaController.MediaUrl(custom.HeroImagePath)
            : null;

        string? textOverride = custom is null && IsValidHex(c.Text) ? c.Text : null;
        string? mutedOverride = custom is null && IsValidHex(c.MutedText) ? c.MutedText : null;

        return new ResolvedTheme(
            Primary: Pick(custom?.PrimaryColor, c.Primary, DefaultPrimary),
            Surface: Pick(custom?.BackgroundColor, c.Background, DefaultSurface),
            Secondary: Pick(custom?.AccentColor, c.Accent, DefaultSecondary),
            TextOverride: textOverride,
            MutedOverride: mutedOverride,
            LogoUrl: logoUrl,
            FaviconUrl: faviconUrl,
            HeroImageUrl: heroUrl,
            PresetName: custom?.PresetName);
    }

    public static bool IsValidHex(string? value) =>
        !string.IsNullOrWhiteSpace(value) && HexPattern().IsMatch(value.Trim());

    [GeneratedRegex(@"\A#([0-9a-fA-F]{3}|[0-9a-fA-F]{6})\z")]
    private static partial Regex HexPattern();
}
