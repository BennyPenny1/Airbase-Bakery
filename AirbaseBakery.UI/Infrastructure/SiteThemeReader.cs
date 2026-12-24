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
/// Runtime resolved Okapi Bakehouse theme carrying all 14 configurable color tokens
/// (--color-1 .. --color-14) plus uploaded logos.
/// </summary>
public sealed record ResolvedTheme(
    string Primary,
    string Secondary,
    string Tertiary,
    string Neutral,
    string AccentSunflower,
    string AccentButter,
    string AccentOrange,
    string AccentFuchsia,
    string AccentIce,
    string AccentCyan,
    string AccentBlush,
    string AccentLavender,
    string Wine,
    string Midnight,
    string? MutedOverride,
    string? LogoUrl,
    string? FaviconUrl,
    string? HeroImageUrl,
    string? PresetName)
{
    /// <summary>Browser theme-color meta value (matches Okapi primary).</summary>
    public string PrimaryDark => Tertiary;

    public string ThemeCss()
    {
        var css = new StringBuilder();

        void SetRaw(string name, string value) =>
            css.Append(CultureInfo.InvariantCulture, $"{name}:{value};");

        // 14 Okapi Bakehouse color tokens (--color-1 through --color-14)
        SetRaw("--color-1", Neutral);
        SetRaw("--color-2", Secondary);
        SetRaw("--color-3", AccentSunflower);
        SetRaw("--color-4", AccentButter);
        SetRaw("--color-5", AccentOrange);
        SetRaw("--color-6", Primary);
        SetRaw("--color-7", AccentFuchsia);
        SetRaw("--color-8", AccentIce);
        SetRaw("--color-9", AccentCyan);
        SetRaw("--color-10", AccentBlush);
        SetRaw("--color-11", Tertiary);
        SetRaw("--color-12", Wine);
        SetRaw("--color-13", AccentLavender);
        SetRaw("--color-14", Midnight);

        // Bootstrap RGB channels & legacy --ab-* aliases for seamless compatibility
        SetRaw("--bs-primary-rgb", Rgb(Primary));
        SetRaw("--bs-link-color-rgb", Rgb(Secondary));
        SetRaw("--bs-link-hover-color-rgb", Rgb(Primary));
        SetRaw("--ab-blue-700", Primary);
        SetRaw("--ab-blue-900", Secondary);
        SetRaw("--ab-blue-950", Tertiary);
        SetRaw("--ab-cream", Neutral);
        SetRaw("--ab-surface", Neutral);
        SetRaw("--ab-ink", Secondary);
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

/// <summary>Reads the owner's saved <see cref="SiteTheme"/> overrides and merges them with Okapi Bakehouse defaults.</summary>
public sealed partial class SiteThemeReader(StoreDbContext db, IOptions<BrandingOptions> branding)
{
    public const string DefaultPrimary = "#e0007a";
    public const string DefaultSecondary = "#0e0b16";
    public const string DefaultTertiary = "#3b308f";
    public const string DefaultNeutral = "#ffffff";
    public const string DefaultAccentSunflower = "#ffd24a";
    public const string DefaultAccentButter = "#faed8f";
    public const string DefaultAccentOrange = "#f9a220";
    public const string DefaultAccentFuchsia = "#fd48f2";
    public const string DefaultAccentIce = "#a6f6f8";
    public const string DefaultAccentCyan = "#1ce8ed";
    public const string DefaultAccentBlush = "#ffdbfd";
    public const string DefaultAccentLavender = "#a58bf0";
    public const string DefaultWine = "#670a2e";
    public const string DefaultMidnight = "#1b1545";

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
            ? MediaController.MediaUrl(custom.LogoImagePath)
            : defaults.SafeLogoUrl;
        string? faviconUrl = !string.IsNullOrWhiteSpace(custom?.FaviconImagePath)
            ? MediaController.MediaUrl(custom.FaviconImagePath)
            : logoUrl;
        string? heroUrl = !string.IsNullOrWhiteSpace(custom?.HeroImagePath)
            ? MediaController.MediaUrl(custom.HeroImagePath)
            : null;

        // Preserve explicit configuration override on Branding:Colors:MutedText when set
        string? mutedOverride = custom is null && IsValidHex(c.MutedText) ? c.MutedText : null;

        return new ResolvedTheme(
            Primary: Pick(custom?.PrimaryColor, c.Primary, DefaultPrimary),
            Secondary: Pick(custom?.TextColor, c.Text, DefaultSecondary),
            Tertiary: Pick(custom?.TertiaryColor, c.PrimaryDark, DefaultTertiary),
            Neutral: Pick(custom?.BackgroundColor, c.Background, DefaultNeutral),
            AccentSunflower: Pick(custom?.AccentSunflowerColor, c.Highlight, DefaultAccentSunflower),
            AccentButter: Pick(custom?.AccentButterColor, c.Sand, DefaultAccentButter),
            AccentOrange: Pick(custom?.AccentOrangeColor, null, DefaultAccentOrange),
            AccentFuchsia: Pick(custom?.AccentFuchsiaColor, c.Accent, DefaultAccentFuchsia),
            AccentIce: Pick(custom?.AccentIceColor, null, DefaultAccentIce),
            AccentCyan: Pick(custom?.AccentCyanColor, null, DefaultAccentCyan),
            AccentBlush: Pick(custom?.AccentBlushColor, null, DefaultAccentBlush),
            AccentLavender: Pick(custom?.AccentLavenderColor, null, DefaultAccentLavender),
            Wine: Pick(custom?.WineColor, c.AccentText, DefaultWine),
            Midnight: Pick(custom?.MidnightColor, null, DefaultMidnight),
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
