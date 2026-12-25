using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Images;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Security;
using AirbaseBakery.UI.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.UI.Controllers;

/// <summary>Owner-only: frames an uploaded photo again (photo-framer.js).</summary>
[ApiController]
[Authorize(Roles = Roles.Owner)]
[Route("owner/photos")]
public sealed class PhotosController(StoreDbContext db, ImageUploads images, SiteCopyReader siteCopy) : ControllerBase
{
    /// <summary>The whole photo as it was uploaded, or the framed one if that is all there is.</summary>
    [HttpGet("{name}/full")]
    public async Task<IActionResult> Full(string name, CancellationToken cancellationToken)
    {
        if (await images.OpenFullAsync(name, cancellationToken) is not { } photo)
        {
            return NotFound();
        }

        Response.Headers.CacheControl = "private, no-store";
        return File(photo, ImageUploads.GetContentType(name));
    }

    /// <summary>
    /// Replaces a photo with a newly framed one, only in the place it was opened from: the same photo can be used
    /// elsewhere in another shape. It gets a new name, because browsers keep pictures for a year.
    /// </summary>
    [HttpPost("adjust")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Adjust(
        [FromForm] string photo,
        [FromForm] string place,
        IFormFile file,
        CancellationToken cancellationToken)
    {
        if (!ImageUploads.IsValidName(photo))
        {
            return NotFound();
        }

        string adjusted;
        try
        {
            await using Stream stream = file.OpenReadStream();
            adjusted = await images.SaveAsync(stream, file.Length, cancellationToken);
        }
        catch (InvalidDataException ex)
        {
            return BadRequest(new { error = ex.Message });
        }

        if (!await ReplaceAsync(place, photo, adjusted, cancellationToken))
        {
            await images.DeleteAsync(adjusted, cancellationToken);
            return NotFound();
        }

        await images.CopyFullAsync(photo, adjusted, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        await images.DeleteUnusedAsync(db, [photo]);
        return Ok(new { photo = adjusted });
    }

    private async Task<bool> ReplaceAsync(string place, string old, string adjusted, CancellationToken cancellationToken)
    {
        switch (place)
        {
            case "new": // Added with "Add files" but not saved yet, so only the form knows about it.
                return !await db.ProductImages.AnyAsync(i => i.ImagePath == old, cancellationToken) &&
                       await images.OpenAsync(old, cancellationToken) is { } stream && await CloseAsync(stream);
            case "bake":
                List<ProductImage> photos = await db.ProductImages.Include(i => i.Product)
                    .Where(i => i.ImagePath == old).ToListAsync(cancellationToken);
                foreach (ProductImage photo in photos)
                {
                    photo.ImagePath = adjusted;
                    if (photo.Product.ImagePath == old)
                    {
                        photo.Product.ImagePath = adjusted;
                    }
                }

                return photos.Count > 0;
            case "above":
                List<Product> products = await db.Products.Where(p => p.TopDownImagePath == old).ToListAsync(cancellationToken);
                products.ForEach(p => p.TopDownImagePath = adjusted);
                return products.Count > 0;
        }

        SiteCopy copy = await siteCopy.GetForEditAsync(cancellationToken);
        switch (place)
        {
            case "hero" when copy.HeroPhotoPath == old:
                copy.HeroPhotoPath = adjusted;
                return true;
            case "drop" when copy.DropAlertsPhotoPath == old:
                copy.DropAlertsPhotoPath = adjusted;
                return true;
            case "about" when copy.AboutPhotoPath == old:
                copy.AboutPhotoPath = adjusted;
                return true;
            case "aboutpage" when copy.AboutPagePhotoPath == old:
                copy.AboutPagePhotoPath = adjusted;
                return true;
            default:
                return false;
        }
    }

    private static async Task<bool> CloseAsync(Stream stream)
    {
        await stream.DisposeAsync();
        return true;
    }
}
