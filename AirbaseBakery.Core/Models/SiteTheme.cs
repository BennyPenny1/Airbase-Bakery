using System.ComponentModel.DataAnnotations;

namespace AirbaseBakery.Core.Models;

/// <summary>
/// The owner's three colors and logos, always a single row (Id = 1). Blank colors fall back to <see cref="SitePalette.Default"/>.
/// </summary>
public class SiteTheme
{
    public const int SettingsId = 1;

    public int Id { get; set; } = SettingsId;

    [MaxLength(7)] public string? PrimaryColor { get; set; }
    [MaxLength(7)] public string? SurfaceColor { get; set; }
    [MaxLength(7)] public string? AccentColor { get; set; }

    /// <summary>Main logo, shown in a circle.</summary>
    [MaxLength(64)] public string? LogoImagePath { get; set; }

    /// <summary>Wide logo for the footer, sign-in and photo-less spots. Blank uses the main logo.</summary>
    [MaxLength(64)] public string? WideLogoImagePath { get; set; }

    /// <summary>Browser tab and phone home screen icon. Blank uses the main logo.</summary>
    [MaxLength(64)] public string? FaviconImagePath { get; set; }

    /// <summary>The colors in use, including while no theme has been saved.</summary>
    public static SitePalette PaletteOf(SiteTheme? theme)
    {
        static string Pick(string? saved, string fallback) => SitePalette.IsHex(saved) ? saved! : fallback;
        return new SitePalette(
            string.Empty,
            string.Empty,
            Pick(theme?.PrimaryColor, SitePalette.Default.Primary),
            Pick(theme?.SurfaceColor, SitePalette.Default.Surface),
            Pick(theme?.AccentColor, SitePalette.Default.Accent));
    }
}

/// <summary>Three colors the owner named and kept, listed beside <see cref="SitePalette.BuiltIn"/>.</summary>
public class SavedThemePalette
{
    public int Id { get; set; }

    [Required]
    [MaxLength(80)]
    public string Name { get; set; } = string.Empty;

    [Required, MaxLength(7)] public string PrimaryColor { get; set; } = string.Empty;
    [Required, MaxLength(7)] public string SurfaceColor { get; set; } = string.Empty;
    [Required, MaxLength(7)] public string AccentColor { get; set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; set; }

    public SitePalette ToPalette() => new($"saved-{Id}", Name, PrimaryColor, SurfaceColor, AccentColor);
}
