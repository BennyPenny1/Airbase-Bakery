namespace AirbaseBakery.UI.Infrastructure;

/// <summary>
/// Optional "Branding" settings. The owner normally sets the logo and colors in Theme &amp; Logos, which wins over these.
/// </summary>
public sealed class BrandingOptions
{
    public const string Section = "Branding";

    /// <summary>A site-relative path like "/img/logo.png", or an https address, shown instead of the built-in logo.</summary>
    public string? LogoUrl { get; set; }

    /// <summary><see cref="LogoUrl"/> when it is safe to use, otherwise null.</summary>
    public string? SafeLogoUrl => IsSafeUrl(LogoUrl) ? LogoUrl : null;

    private static bool IsSafeUrl(string? url) =>
        !string.IsNullOrWhiteSpace(url) &&
        (url.StartsWith('/') && !url.StartsWith("//", StringComparison.Ordinal) && !url.Contains('\\') ||
         Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) && uri.Scheme == Uri.UriSchemeHttps);
}
