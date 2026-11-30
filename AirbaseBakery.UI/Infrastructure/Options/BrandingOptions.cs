using Microsoft.Extensions.Options;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace AirbaseBakery.UI.Infrastructure;

/// <summary>
/// Favicon and theme colors. Bound from "Branding" in appsettings.json.
/// The logo URL is optional and the theme palette is required.
/// </summary>
public sealed class BrandingOptions
{
    public const string Section = "Branding";

    public ThemeColors Colors { get; set; } = new();

    /// <summary>Optional logo image (a site-relative path like "/img/logo.png", or an https URL) shown instead of the emblem.</summary>
    public string? LogoUrl { get; set; }

    /// <summary><see cref="LogoUrl"/> when it is a safe image URL, otherwise null.</summary>
    public string? SafeLogoUrl => IsSafeUrl(LogoUrl) ? LogoUrl : null;

    private static bool IsSafeUrl(string? url) =>
        !string.IsNullOrWhiteSpace(url) &&
        (url.StartsWith('/') && !url.StartsWith("//", StringComparison.Ordinal) && !url.Contains('\\') ||
         Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) && uri.Scheme == Uri.UriSchemeHttps);

    /// <summary>CSS variables for the validated theme palette.</summary>
    public string ThemeCss()
    {
        var css = new StringBuilder();

        void Set(string variable, string? value)
        {
            css.Append(CultureInfo.InvariantCulture, $"--ab-{variable}:{value};");
        }

        void Mix(string variable, string? baseColor, string with, int percent)
        {
            css.Append(
                CultureInfo.InvariantCulture,
                $"--ab-{variable}:color-mix(in srgb,{baseColor} {percent}%,{with});");
        }

        ThemeColors c = Colors;
        Set("blue-700", c.Primary);
        Set("blue-900", c.PrimaryDark);
        Mix("blue-950", c.Primary, "black", 40);
        Mix("blue-800", c.Primary, "black", 80);
        Mix("blue-600", c.Primary, "white", 85);
        Mix("blue-200", c.Primary, "white", 25);
        Mix("blue-100", c.Primary, "white", 10);
        css.Append(
            CultureInfo.InvariantCulture,
            $"--bs-primary-rgb:{Rgb(c.Primary!)};--bs-link-color-rgb:{Rgb(c.Primary!)};--bs-link-hover-color-rgb:{Rgb(c.PrimaryDark!)};");

        Set("red", c.Accent);
        Set("red-700", c.AccentText);
        Set("gold", c.Highlight);
        Set("silver", c.Sand);
        Mix("silver-100", c.Sand, "white", 30);
        Set("cream", c.Background);
        Set("ink", c.Text);
        Set("muted", c.MutedText);
        Set("border", c.Border);
        return ":root{" + css + "}";
    }

    /// <summary>Browser UI color (mobile address bar).</summary>
    public string ThemeColor => Colors.PrimaryDark!;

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

internal sealed partial class BrandingOptionsValidator : IValidateOptions<BrandingOptions>
{
    public ValidateOptionsResult Validate(string? name, BrandingOptions options)
    {
        ThemeColors c = options.Colors;
        (string Name, string? Value)[] colors =
        [
            (nameof(c.Primary), c.Primary),
            (nameof(c.PrimaryDark), c.PrimaryDark),
            (nameof(c.Accent), c.Accent),
            (nameof(c.AccentText), c.AccentText),
            (nameof(c.Highlight), c.Highlight),
            (nameof(c.Sand), c.Sand),
            (nameof(c.Background), c.Background),
            (nameof(c.Text), c.Text),
            (nameof(c.MutedText), c.MutedText),
            (nameof(c.Border), c.Border)
        ];

        string[] errors = colors.Where(color => color.Value is null || !HexPattern().IsMatch(color.Value))
            .Select(color => $"Branding:Colors:{color.Name} must be a hex color in #RGB or #RRGGBB format.")
            .ToArray();

        return errors.Length == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
    }

    [GeneratedRegex(@"\A#([0-9a-fA-F]{3}|[0-9a-fA-F]{6})\z")]
    private static partial Regex HexPattern();
}

/// <summary>Required theme colors as #RGB or #RRGGBB.</summary>
public sealed class ThemeColors
{
    /// <summary>Main brand color: buttons, links, emblem disc (default Air Force blue #24477e). Lighter/darker shades are derived from it.</summary>
    public string? Primary { get; set; }

    /// <summary>Header, footer and dark sections (default navy #16284a).</summary>
    public string? PrimaryDark { get; set; }

    /// <summary>Decorative accent (default insignia red #c0272d).</summary>
    public string? Accent { get; set; }

    /// <summary>Accent used for text and buttons; keep it dark enough to read on white (default #a01f25).</summary>
    public string? AccentText { get; set; }

    /// <summary>Gold highlight, e.g. the star on the homepage badge (default #d4a937).</summary>
    public string? Highlight { get; set; }

    /// <summary>Soft secondary color: emblem ring, light panels (default silver #c9d3de).</summary>
    public string? Sand { get; set; }

    /// <summary>Page background (default #f7f9fc).</summary>
    public string? Background { get; set; }

    /// <summary>Body text (default #172033).</summary>
    public string? Text { get; set; }

    public string? MutedText { get; set; }

    public string? Border { get; set; }
}
