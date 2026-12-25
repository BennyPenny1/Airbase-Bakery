using System.Globalization;
using System.Text.RegularExpressions;

namespace AirbaseBakery.Core.Models;

/// <summary>
/// The three colors the whole site is drawn in: ink (text, rules, dark panels), paper (background) and one accent.
/// The built-in palettes, and the site's default, are declared here and nowhere else.
/// </summary>
public sealed partial record SitePalette(string Key, string Name, string Primary, string Surface, string Accent)
{
    /// <summary>The smallest contrast that keeps small text easy to read (WCAG AA).</summary>
    public const double ReadableContrast = 4.5;

    private const double AccentTint = 0.11;
    private const double InkTint = 0.05;

    public static readonly SitePalette Default = new("airbase", "Airbase", "#1B2F4B", "#FBF6EC", "#A34E24");

    public static readonly IReadOnlyList<SitePalette> BuiltIn =
    [
        Default,
        new("wing-brass", "Wing Brass", "#1E324A", "#F5F3EE", "#8A5A1C"),
        new("evergreen", "Evergreen", "#1F3B2F", "#FBF6EC", "#A3282F"),
        new("maple", "Maple", "#3B2318", "#FAF3E6", "#A04A0C"),
        new("berry", "Berry", "#33213F", "#FAF5F2", "#A33A5E"),
        new("holly", "Holly", "#4A1C2C", "#FFF7E8", "#3F7350")
    ];

    /// <summary>
    /// The accent as the site draws it. When the chosen accent is too faint to read on the paper color, it is moved
    /// toward the ink color just far enough.
    /// </summary>
    public string ReadableAccent
    {
        get
        {
            for (double ink = 0; ink < 1; ink += 0.04)
            {
                string candidate = Mix(Primary, Accent, ink);
                if (IsReadable(candidate, Surface) &&
                    IsReadable(candidate, Mix(candidate, Surface, AccentTint)) &&
                    IsReadable(candidate, Mix(Primary, Surface, InkTint)))
                {
                    return candidate;
                }
            }

            return Primary;
        }
    }

    /// <summary>Quieter text: the ink softened toward the paper, as far as it stays readable on every panel.</summary>
    public string Muted
    {
        get
        {
            string panel = Mix(Primary, Surface, InkTint);
            string accentPanel = Mix(ReadableAccent, Surface, AccentTint);
            for (double ink = 0.7; ink < 1; ink += 0.05)
            {
                string candidate = Mix(Primary, Surface, ink);
                if (IsReadable(candidate, panel) && IsReadable(candidate, accentPanel))
                {
                    return candidate;
                }
            }

            return Primary;
        }
    }

    public string Panel => Mix(Primary, Surface, InkTint);
    public string AccentPanel => Mix(ReadableAccent, Surface, AccentTint);
    public string SoftRule => Mix(Primary, Surface, 0.2);

    /// <summary>Whether two palettes are drawn in the same colors, whatever they are called.</summary>
    public bool LooksLike(SitePalette other) =>
        (Canonical(Primary), Canonical(Surface), Canonical(Accent)) ==
        (Canonical(other.Primary), Canonical(other.Surface), Canonical(other.Accent));

    public static bool IsHex(string? value) => value is not null && HexPattern().IsMatch(value);

    /// <summary>#RRGGBB in capitals, from any color that passes <see cref="IsHex"/>.</summary>
    public static string Canonical(string hex) =>
        hex.Length == 4
            ? string.Concat("#", hex[1], hex[1], hex[2], hex[2]).ToUpperInvariant() + $"{hex[3]}{hex[3]}".ToUpperInvariant()
            : hex.ToUpperInvariant();

    /// <summary>"r, g, b", for the Bootstrap variables that need separate channels.</summary>
    public static string Channels(string hex)
    {
        (int r, int g, int b) = Parse(hex);
        return $"{r}, {g}, {b}";
    }

    public static double Contrast(string a, string b)
    {
        double first = Luminance(a), second = Luminance(b);
        return (Math.Max(first, second) + 0.05) / (Math.Min(first, second) + 0.05);
    }

    public static bool IsReadable(string text, string background) => Contrast(text, background) >= ReadableContrast;

    private static string Mix(string color, string into, double amount)
    {
        (int r, int g, int b) = Parse(color);
        (int r2, int g2, int b2) = Parse(into);
        int Blend(int x, int y) => (int)Math.Round(x * amount + y * (1 - amount));
        return $"#{Blend(r, r2):X2}{Blend(g, g2):X2}{Blend(b, b2):X2}";
    }

    private static double Luminance(string hex)
    {
        static double Channel(int value)
        {
            double c = value / 255d;
            return c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        }

        (int r, int g, int b) = Parse(hex);
        return 0.2126 * Channel(r) + 0.7152 * Channel(g) + 0.0722 * Channel(b);
    }

    private static (int R, int G, int B) Parse(string hex)
    {
        string h = Canonical(hex);
        int At(int i) => int.Parse(h.AsSpan(i, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return (At(1), At(3), At(5));
    }

    [GeneratedRegex(@"\A#([0-9a-fA-F]{3}|[0-9a-fA-F]{6})\z")]
    private static partial Regex HexPattern();
}
