using System.Text.Json;
using AirbaseBakery.Core.Images;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Security;
using AirbaseBakery.UI.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AirbaseBakery.UI.Controllers;

/// <summary>The logo as a plain picture, the home screen details, and the owner's "try it on the site".</summary>
public sealed class BrandController(SiteThemeReader themes, ImageUploads images, IWebHostEnvironment host) : Controller
{
    [HttpGet("/brand/icon.svg")]
    public async Task<IActionResult> Icon(CancellationToken cancellationToken)
    {
        SitePalette palette = (await themes.GetAsync(cancellationToken)).Palette;
        CacheFor(BrandArt.Version(palette));
        return Content(BrandArt.Svg(palette), "image/svg+xml");
    }

    /// <summary>The sender picture in inboxes. The domain's BIMI record points here, so keep the address.</summary>
    [HttpGet("/brand/sender.svg")]
    public async Task<IActionResult> Sender(CancellationToken cancellationToken)
    {
        SitePalette palette = (await themes.GetSavedAsync(cancellationToken)).Palette;
        CacheFor(BrandArt.Version(palette));
        return Content(BrandArt.SenderSvg(palette), "image/svg+xml");
    }

    /// <summary>For emails, which mail apps open without a session, so this is always the saved theme.</summary>
    [HttpGet("/brand/logo.png")]
    public Task<IActionResult> Logo(CancellationToken cancellationToken) =>
        PngAsync(208, theme => theme.LogoPicture, false, false, cancellationToken);

    /// <summary>A season's border, for the top of its email.</summary>
    [HttpGet("/brand/season/{key}.png")]
    public async Task<IActionResult> Season(string key, CancellationToken cancellationToken)
    {
        if (Seasons.Find(key) is not { } season)
        {
            return NotFound();
        }

        SitePalette palette = (await themes.GetSavedAsync(cancellationToken)).Palette;
        CacheFor(BrandArt.SeasonVersion(palette));
        using var drawing = new StreamReader(host.WebRootFileProvider.GetFileInfo($"img/seasons/{season.Key}.svg").CreateReadStream());
        return File(BrandArt.Season(await drawing.ReadToEndAsync(cancellationToken), palette), "image/png");
    }

    [HttpGet("/brand/app-{size:int}.png")]
    public Task<IActionResult> AppIcon(int size, CancellationToken cancellationToken) =>
        size is 180 or 192 or 512
            ? PngAsync(size, theme => theme.IconPicture, true, false, cancellationToken)
            : Task.FromResult<IActionResult>(NotFound());

    /// <summary>For phones that cut icons to their own shape, so nothing of the picture is lost.</summary>
    [HttpGet("/brand/app-mask-{size:int}.png")]
    public Task<IActionResult> MaskedAppIcon(int size, CancellationToken cancellationToken) =>
        size is 192 or 512
            ? PngAsync(size, theme => theme.IconPicture, true, true, cancellationToken)
            : Task.FromResult<IActionResult>(NotFound());

    [HttpGet("/brand/badge.png")]
    public IActionResult Badge()
    {
        CacheFor("1");
        return File(BrandArt.Badge(96), "image/png");
    }

    /// <summary>Lets phones add the site to the home screen with its own name, icon and color.</summary>
    [HttpGet("/site.webmanifest")]
    public async Task<IActionResult> Manifest(CancellationToken cancellationToken)
    {
        ResolvedTheme theme = await themes.GetSavedAsync(cancellationToken);
        object AppIcon(int size, bool masked) => new
        {
            src = theme.AppIconUrl(size, masked), sizes = $"{size}x{size}", type = "image/png", purpose = masked ? "maskable" : "any"
        };
        return Content(
            JsonSerializer.Serialize(new
            {
                name = "Airbase Bakery",
                short_name = "Airbase Bakery",
                description = "Home-baked cinnamon rolls. Order ahead for local pickup.",
                id = "/",
                start_url = "/",
                scope = "/",
                lang = "en-US",
                categories = new[] { "food", "shopping" },
                display = "standalone",
                background_color = theme.Palette.Surface,
                theme_color = theme.Palette.Primary,
                icons = new[] { AppIcon(192, false), AppIcon(512, false), AppIcon(192, true), AppIcon(512, true) }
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
            AdminModeMiddleware.StartEditing(HttpContext);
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

    private async Task<IActionResult> PngAsync(
        int size, Func<ResolvedTheme, string?> pictureOf, bool fillSquare, bool keepInside, CancellationToken cancellationToken)
    {
        ResolvedTheme theme = await themes.GetSavedAsync(cancellationToken);
        string? picture = pictureOf(theme);
        CacheFor(BrandArt.Version(theme.Palette, picture));
        await using Stream? stored = await images.OpenAsync(picture, cancellationToken);
        byte[]? own = null;
        if (stored is not null)
        {
            using var bytes = new MemoryStream();
            await stored.CopyToAsync(bytes, cancellationToken);
            own = BrandArt.Png(bytes.ToArray(), theme.Palette, size, fillSquare, keepInside);
        }

        return File(own ?? BrandArt.Png(theme.Palette, size, fillSquare), "image/png");
    }

    /// <summary>Kept for good only when the address names this look; an old address is checked again soon.</summary>
    private void CacheFor(string version) =>
        Response.Headers.CacheControl = Request.Query["v"] == version
            ? "public, max-age=31536000, immutable"
            : "public, max-age=300";
}
