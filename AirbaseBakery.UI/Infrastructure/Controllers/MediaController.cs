using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Images;
using AirbaseBakery.Core.Security;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.UI.Controllers;

[ApiController]
[Route("media")]
public class MediaController(StoreDbContext db, ImageUploads images) : ControllerBase
{
    /// <summary>
    /// Serves stored images. Gallery images and visible products are public;
    /// hidden products are owner-only.
    /// </summary>
    [HttpGet("{name}")]
    public async Task<IActionResult> Get(string name, [FromQuery(Name = "w")] int? width, CancellationToken cancellationToken)
    {
        if (!ImageUploads.IsValidName(name))
        {
            return NotFound();
        }

        bool isPublic = await db.GalleryImages.AnyAsync(x => x.ImagePath == name, cancellationToken) ||
                        await db.Products.AnyAsync(x => (x.ImagePath == name || x.TopDownImagePath == name) && x.IsAvailable, cancellationToken) ||
                        await db.ProductImages.AnyAsync(
                            x => x.ImagePath == name && x.Product.IsAvailable,
                            cancellationToken) ||
                        await db.PickupDayItems.AnyAsync(
                            x => x.PickupDay.IsPublished &&
                                 (x.Product.ImagePath == name || x.Product.TopDownImagePath == name || x.Product.Images.Any(img => img.ImagePath == name)),
                            cancellationToken) ||
                        await db.EmailCampaigns.AnyAsync(x => x.HeroImagePath == name, cancellationToken) ||
                        await db.SiteCopy.AnyAsync(
                            x => x.HeroPhotoPath == name || x.DropAlertsPhotoPath == name || x.AboutPhotoPath == name || x.AboutPagePhotoPath == name,
                            cancellationToken) ||
                        await db.SiteThemes.AnyAsync(
                            x => x.LogoImagePath == name || x.WideLogoImagePath == name || x.FaviconImagePath == name,
                            cancellationToken);

        // Everything else (hidden products' photos, customers' inspiration photos, and photos added to a bake
        // with "Add files" but not saved yet) is owner-only.
        if (!isPublic && !User.IsInRole(Roles.Owner))
        {
            return NotFound();
        }

        (Stream Content, string ContentType)? image = width is { } w
            ? await images.OpenVariantAsync(name, w, cancellationToken)
            : await images.OpenAsync(name, cancellationToken) is { } original
                ? (original, ImageUploads.GetContentType(name))
                : null;
        if (image is not { } found)
        {
            return NotFound();
        }

        Response.Headers.CacheControl = isPublic ? "public, max-age=31536000, immutable" : "private, no-store";

        return File(found.Content, found.ContentType);
    }

    public static string MediaUrl(string imagePath) => "/media/" + imagePath;

    /// <summary>A smaller WebP copy; <paramref name="width"/> must be one of <see cref="ImageUploads.VariantWidths"/>.</summary>
    public static string MediaUrl(string imagePath, int width) => $"/media/{imagePath}?w={width}";

    public static string SrcSet(string imagePath) =>
        string.Join(", ", ImageUploads.VariantWidths.Select(w => $"{MediaUrl(imagePath, w)} {w}w"));
}