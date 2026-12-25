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
/// <param name="IconUrl">The browser tab icon.</param>
public sealed record ResolvedTheme(SitePalette Palette, string? LogoUrl, string IconUrl)
{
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

    private ResolvedTheme Resolve(SiteTheme? custom)
    {
        SitePalette palette = SiteTheme.PaletteOf(custom);
        string? logo = string.IsNullOrWhiteSpace(custom?.LogoImagePath)
            ? branding.Value.SafeLogoUrl
            : MediaController.MediaUrl(custom.LogoImagePath, 480);
        string? icon = string.IsNullOrWhiteSpace(custom?.FaviconImagePath)
            ? logo
            : MediaController.MediaUrl(custom.FaviconImagePath, 160);
        return new ResolvedTheme(palette, logo, icon ?? BuiltInIcon(palette));
    }

    private static ResolvedTheme Resolve(SitePalette trying, ResolvedTheme theme) => theme with
    {
        Palette = trying,
        IconUrl = theme.IconUrl == BuiltInIcon(theme.Palette) ? BuiltInIcon(trying) : theme.IconUrl
    };

    private static string BuiltInIcon(SitePalette palette) => "/brand/icon.svg?v=" + BrandArt.Version(palette);
}
