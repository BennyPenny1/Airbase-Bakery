using System.Text.Json;
using AirbaseBakery.Core.Images;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Security;
using AirbaseBakery.UI.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AirbaseBakery.UI.Controllers;

/// <summary>The built-in logo in the site's colors, the home screen details, and the owner's "try it on the site".</summary>
public sealed class BrandController(SiteThemeReader themes) : Controller
{
    [HttpGet("/brand/icon.svg")]
    public async Task<IActionResult> Icon(CancellationToken cancellationToken)
    {
        SitePalette palette = (await themes.GetAsync(cancellationToken)).Palette;
        CacheFor(palette);
        return Content(BrandArt.Svg(palette), "image/svg+xml");
    }

    /// <summary>For emails, which mail apps open without a session, so this is always the saved theme.</summary>
    [HttpGet("/brand/logo.png")]
    public Task<IActionResult> Logo(CancellationToken cancellationToken) => PngAsync(208, false, cancellationToken);

    [HttpGet("/brand/app-{size:int}.png")]
    public Task<IActionResult> AppIcon(int size, CancellationToken cancellationToken) =>
        size is 180 or 192 or 512
            ? PngAsync(size, true, cancellationToken)
            : Task.FromResult<IActionResult>(NotFound());

    /// <summary>Lets phones add the site to the home screen with its own name, icon and color.</summary>
    [HttpGet("/site.webmanifest")]
    public async Task<IActionResult> Manifest(CancellationToken cancellationToken)
    {
        SitePalette palette = (await themes.GetSavedAsync(cancellationToken)).Palette;
        string version = BrandArt.Version(palette);
        object AppIcon(int size) => new
        {
            src = $"/brand/app-{size}.png?v={version}", sizes = $"{size}x{size}", type = "image/png", purpose = "any maskable"
        };
        return Content(
            JsonSerializer.Serialize(new
            {
                name = "Airbase Bakery",
                short_name = "Airbase Bakery",
                start_url = "/",
                display = "standalone",
                background_color = palette.Surface,
                theme_color = palette.Primary,
                icons = new[] { AppIcon(192), AppIcon(512) }
            }),
            "application/manifest+json");
    }

    /// <summary>Shows the owner, and nobody else, the site in another palette until they stop or close the browser.</summary>
    [HttpGet("/theme-preview")]
    [Authorize(Roles = Roles.Owner)]
    public async Task<IActionResult> Preview(string? palette, string? returnUrl, CancellationToken cancellationToken)
    {
        if (await themes.FindPaletteAsync(palette, cancellationToken) is { } found)
        {
            Response.Cookies.Append(SiteThemeReader.PreviewCookie, found.Key, new CookieOptions
            {
                Path = "/", HttpOnly = true, Secure = true, SameSite = SameSiteMode.Lax, IsEssential = true
            });
        }

        return LocalRedirect(Url.IsLocalUrl(returnUrl) ? returnUrl : "~/");
    }

    [HttpGet("/theme-preview/stop")]
    [Authorize(Roles = Roles.Owner)]
    public IActionResult StopPreview()
    {
        Response.Cookies.Delete(SiteThemeReader.PreviewCookie);
        return LocalRedirect("~/Owner/Theme");
    }

    private async Task<IActionResult> PngAsync(int size, bool fillSquare, CancellationToken cancellationToken)
    {
        SitePalette palette = (await themes.GetSavedAsync(cancellationToken)).Palette;
        CacheFor(palette);
        return File(BrandArt.Png(palette, size, fillSquare), "image/png");
    }

    /// <summary>Kept for good only when the address names these colors; an old address is checked again soon.</summary>
    private void CacheFor(SitePalette palette) =>
        Response.Headers.CacheControl = Request.Query["v"] == BrandArt.Version(palette)
            ? "public, max-age=31536000, immutable"
            : "public, max-age=300";
}
