using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Images;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.UI.Infrastructure;

public static class PhotoCleanup
{
    /// <summary>
    /// Deletes photo files nothing uses any more. One file can be shared: the owner can put a bake's photo on the
    /// homepage or in an email. Call after saving, because this looks at what the database still refers to.
    /// </summary>
    public static async Task DeleteUnusedAsync(this ImageUploads images, StoreDbContext db, IEnumerable<string?> paths)
    {
        foreach (string path in paths.OfType<string>().Where(ImageUploads.IsValidName).Distinct())
        {
            bool used = await db.SiteCopy.AnyAsync(c => c.HeroPhotoPath == path || c.DropAlertsPhotoPath == path ||
                                                        c.AboutPhotoPath == path || c.AboutPagePhotoPath == path) ||
                        await db.Products.AnyAsync(p => p.ImagePath == path || p.TopDownImagePath == path) ||
                        await db.ProductImages.AnyAsync(i => i.ImagePath == path) ||
                        await db.EmailCampaigns.AnyAsync(c => c.HeroImagePath == path);
            if (!used)
            {
                await images.DeleteAsync(path);
            }
        }
    }
}
