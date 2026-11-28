using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace AirbaseBakery.UI.Infrastructure;

/// <summary>
/// Logo, favicon and theme colors. Bound from "Branding" in appsettings.json.
/// Anything left blank keeps the built-in olive theme and roundel emblem.
/// </summary>
public sealed partial class BrandingOptions
{
    public const string Section = "Branding";

    /// <summary>Logo image replacing the built-in emblem everywhere, e.g. "/img/logo.png" (file in wwwroot/img) or an https:// URL. Square images look best.</summary>
    public string? LogoUrl { get; set; }
    /// <summary>Browser tab icon, e.g. "/img/favicon.png". Defaults to /favicon.ico.</summary>
    public string? FaviconUrl { get; set; }
    public ThemeColors Colors { get; set; } = new();

    public string? Logo => SafeUrl(LogoUrl);
    public string Favicon => SafeUrl(FaviconUrl) ?? "/favicon.ico";

    /// <summary>CSS overriding the theme variables for every configured (valid #hex) color; empty when nothing is configured.</summary>
    public string ThemeCss()
    {
        var css = new StringBuilder();
        void Set(string variable, string? value) { if (IsHex(value)) css.Append(CultureInfo.InvariantCulture, $"--ab-{variable}:{value};"); }
        void Mix(string variable, string? baseColor, string with, int percent)
        {
            if (IsHex(baseColor)) css.Append(CultureInfo.InvariantCulture, $"--ab-{variable}:color-mix(in srgb,{baseColor} {percent}%,{with});");
        }
        var c = Colors;
        if (IsHex(c.Primary))
        {
            Set("olive-700", c.Primary);
            Mix("olive-950", c.Primary, "black", 40);
            Mix("olive-800", c.Primary, "black", 80);
            Mix("olive-600", c.Primary, "white", 85);
            Mix("olive-200", c.Primary, "white", 25);
            Mix("olive-100", c.Primary, "white", 10);
            if (!IsHex(c.PrimaryDark)) Mix("olive-900", c.Primary, "black", 60);
            css.Append(CultureInfo.InvariantCulture, $"--bs-primary-rgb:{Rgb(c.Primary!)};--bs-link-color-rgb:{Rgb(c.Primary!)};");
        }
        if (IsHex(c.PrimaryDark))
        {
            Set("olive-900", c.PrimaryDark);
            css.Append(CultureInfo.InvariantCulture, $"--bs-link-hover-color-rgb:{Rgb(c.PrimaryDark!)};");
        }
        Set("brass", c.Accent);
        Set("brass-700", c.AccentText);
        Set("gold", c.Highlight);
        Set("khaki", c.Sand);
        Mix("khaki-100", c.Sand, "white", 30);
        Set("cream", c.Background);
        Set("ink", c.Text);
        return css.Length == 0 ? "" : ":root{" + css + "}";
    }

    /// <summary>Browser UI color (mobile address bar).</summary>
    public string ThemeColor => IsHex(Colors.PrimaryDark) ? Colors.PrimaryDark! : "#2b3519";

    private static bool IsHex(string? value) => value is not null && HexPattern().IsMatch(value);

    private static string Rgb(string hex)
    {
        var h = hex[1..];
        if (h.Length == 3) h = string.Concat(h.Select(x => $"{x}{x}"));
        return $"{Convert.ToInt32(h[..2], 16)}, {Convert.ToInt32(h[2..4], 16)}, {Convert.ToInt32(h[4..6], 16)}";
    }

    /// <summary>Allows site-relative paths and https URLs only.</summary>
    private static string? SafeUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        url = url.Trim();
        if (url.StartsWith('/') && !url.StartsWith("//", StringComparison.Ordinal) && !url.Contains('\\')) return url;
        return Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps ? uri.AbsoluteUri : null;
    }

    [GeneratedRegex("^#([0-9a-fA-F]{3}|[0-9a-fA-F]{6})$")]
    private static partial Regex HexPattern();
}

/// <summary>Theme colors as #hex. Blank = built-in olive theme value.</summary>
public sealed class ThemeColors
{
    /// <summary>Main brand color: buttons, links, emblem disc (default olive #4a5a2c). Lighter/darker shades are derived from it.</summary>
    public string? Primary { get; set; }
    /// <summary>Header, footer and dark sections (default #2b3519).</summary>
    public string? PrimaryDark { get; set; }
    /// <summary>Decorative accent (default brass #a87d2a).</summary>
    public string? Accent { get; set; }
    /// <summary>Accent used for text and buttons; keep it dark enough to read on white (default #7d5c1c).</summary>
    public string? AccentText { get; set; }
    /// <summary>Emblem star (default #c99a3d).</summary>
    public string? Highlight { get; set; }
    /// <summary>Soft secondary color: emblem ring, light panels (default khaki #d8c9a0).</summary>
    public string? Sand { get; set; }
    /// <summary>Page background (default cream #fcfaf4).</summary>
    public string? Background { get; set; }
    /// <summary>Body text (default #23281b).</summary>
    public string? Text { get; set; }
}

/// <summary>Details used in the privacy notice. Bound from "Privacy".</summary>
public sealed class PrivacyOptions
{
    public const string Section = "Privacy";
    /// <summary>Who runs the site (the data controller), as you want it shown.</summary>
    public string BusinessName { get; set; } = "Airbase Bakery";
    public string? OwnerName { get; set; }
    public string Location { get; set; } = "Suffolk, England";
    /// <summary>Email for privacy requests; falls back to the first email contact channel.</summary>
    public string? Email { get; set; }
    public DateOnly LastUpdated { get; set; } = new(2026, 11, 28);
}
