using System.Globalization;
using System.Text;
using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Images;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Security;
using AirbaseBakery.UI.Controllers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AirbaseBakery.UI.Infrastructure;

/// <summary>The colors and logos one request is drawn with.</summary>
/// <param name="LogoUrl">Null uses the built-in logo.</param>
/// <param name="WideLogoUrl">Null uses the main logo.</param>
/// <param name="IconUrl">The browser tab icon.</param>
/// <param name="LogoPicture">The uploaded picture behind <paramref name="LogoUrl"/>, if any.</param>
/// <param name="IconPicture">The uploaded picture for tabs and phone home screens, if any.</param>
public sealed record ResolvedTheme(
    SitePalette Palette,
    string? LogoUrl,
    string? WideLogoUrl,
    string IconUrl,
    string? LogoPicture,
    string? IconPicture)
{
    /// <summary>The icon phones put on the home screen.</summary>
    public string AppIconUrl(int size, bool masked = false) => $"/brand/app-{(masked ? "mask-" : null)}{size}.png?v={BrandArt.Version(Palette, IconPicture)}";

    /// <summary>Sets the three colors, plus the ones worked out from them so text always stays readable.</summary>
    public string ThemeCss()
    {
        var css = new StringBuilder(":root{");
        void Set(string name, string value) => css.Append(CultureInfo.InvariantCulture, $"{name}:{value};");

        Set("--color-primary", Palette.Primary);
        Set("--color-surface", Palette.Surface);
        Set("--color-secondary", Palette.ReadableAccent);
        Set("--color-muted", Palette.Muted);
        Set("--bs-primary-rgb", SitePalette.Channels(Palette.Primary));
        Set("--bs-link-color-rgb", SitePalette.Channels(Palette.Primary));
        Set("--bs-link-hover-color-rgb", SitePalette.Channels(Palette.ReadableAccent));
        return css.Append('}').ToString();
    }
}

/// <summary>Reads the owner's saved <see cref="SiteTheme"/>, or the palette they are trying out.</summary>
public sealed class SiteThemeReader(
    StoreDbContext db,
    IOptions<BrandingOptions> branding,
    IHttpContextAccessor accessor)
{
    public const string PreviewCookie = "ab_theme_preview";

    private ResolvedTheme? saved;
    private ResolvedTheme? shown;
    private SitePalette? preview;

    /// <summary>What visitors see. The owner sees the palette they are trying out, if any.</summary>
    public async Task<ResolvedTheme> GetAsync(CancellationToken cancellationToken = default)
    {
        if (shown is not null)
        {
            return shown;
        }

        ResolvedTheme theme = await GetSavedAsync(cancellationToken);
        return shown = await GetPreviewAsync(cancellationToken) is { } trying ? Resolve(trying, theme) : theme;
    }

    /// <summary>The saved theme, whatever is being tried out.</summary>
    public async Task<ResolvedTheme> GetSavedAsync(CancellationToken cancellationToken = default)
    {
        if (saved is not null)
        {
            return saved;
        }

        SiteTheme? custom = null;
        try
        {
            custom = await db.SiteThemes.AsNoTracking()
                .FirstOrDefaultAsync(t => t.Id == SiteTheme.SettingsId, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Error pages still need colors when the database is what failed.
        }

        return saved = Resolve(custom);
    }

    public ResolvedTheme GetDefault() => Resolve(null);

    /// <summary>The palette the owner is trying out on the site, or null when nobody is.</summary>
    public async Task<SitePalette?> GetPreviewAsync(CancellationToken cancellationToken = default)
    {
        if (preview is null &&
            accessor.HttpContext is { } context &&
            context.User.IsInRole(Roles.Owner) &&
            context.Request.Cookies[PreviewCookie] is { Length: > 0 } key)
        {
            preview = await FindPaletteAsync(key, cancellationToken);
        }

        return preview;
    }

    /// <summary>The built-in palettes, then the owner's own.</summary>
    public async Task<List<SitePalette>> GetPalettesAsync(CancellationToken cancellationToken = default)
    {
        List<SavedThemePalette> own = await db.SavedThemePalettes.AsNoTracking()
            .OrderBy(p => p.Id)
            .ToListAsync(cancellationToken);
        return [.. SitePalette.BuiltIn, .. own.Select(p => p.ToPalette())];
    }

    public async Task<SitePalette?> FindPaletteAsync(string? key, CancellationToken cancellationToken = default) =>
        (await GetPalettesAsync(cancellationToken)).FirstOrDefault(p => p.Key == key);

    /// <summary>What to ask before a palette replaces the saved colors. Null when they are in a palette, so nothing is lost.</summary>
    public async Task<string?> ReplaceQuestionAsync(CancellationToken cancellationToken = default)
    {
        SitePalette current = (await GetSavedAsync(cancellationToken)).Palette;
        return (await GetPalettesAsync(cancellationToken)).Any(p => p.LooksLike(current))
            ? null
            : "Replace the colors on the site? They aren't saved as a palette, so you'd lose them.";
    }

    private ResolvedTheme Resolve(SiteTheme? custom)
    {
        SitePalette palette = SiteTheme.PaletteOf(custom);
        string? logoPicture = Uploaded(custom?.LogoImagePath);
        string? widePicture = Uploaded(custom?.WideLogoImagePath);
        string? ownIcon = Uploaded(custom?.FaviconImagePath);
        string? logo = logoPicture is null ? branding.Value.SafeLogoUrl : MediaController.MediaUrl(logoPicture, 480);
        return new ResolvedTheme(
            palette,
            logo,
            widePicture is null ? null : MediaController.MediaUrl(widePicture, 480),
            ownIcon is null ? logo ?? BuiltInIcon(palette) : MediaController.MediaUrl(ownIcon, 160),
            logoPicture,
            ownIcon ?? logoPicture);
    }

    private static string? Uploaded(string? picture) => string.IsNullOrWhiteSpace(picture) ? null : picture;

    private static ResolvedTheme Resolve(SitePalette trying, ResolvedTheme theme) => theme with
    {
        Palette = trying,
        IconUrl = theme.IconUrl == BuiltInIcon(theme.Palette) ? BuiltInIcon(trying) : theme.IconUrl
    };

    private static string BuiltInIcon(SitePalette palette) => "/brand/icon.svg?v=" + BrandArt.Version(palette);
}
