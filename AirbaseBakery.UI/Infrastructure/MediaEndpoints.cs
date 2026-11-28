using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Images;
using AirbaseBakery.Core.Security;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.UI.Infrastructure;

/// <summary>Serves stored images. Gallery images and visible products are public; hidden products are owner-only.</summary>
public static class MediaEndpoints
{
    public static IEndpointRouteBuilder MapMedia(this IEndpointRouteBuilder app)
    {
        app.MapGet("/media/{name}", async (string name, HttpContext http, StoreDbContext db, ImageUploads images, CancellationToken ct) =>
        {
            if (!ImageUploads.IsValidName(name)) return Results.NotFound();
            var isPublic = await db.GalleryImages.AnyAsync(x => x.ImagePath == name, ct)
                || await db.Products.AnyAsync(x => x.ImagePath == name && x.IsAvailable, ct);
            if (!isPublic && !(http.User.IsInRole(Roles.Owner) && await db.Products.AnyAsync(x => x.ImagePath == name, ct)))
                return Results.NotFound();
            var stream = await images.OpenAsync(name, ct);
            if (stream is null) return Results.NotFound();
            // Names are random and never reused, so public images can be cached for a long time.
            http.Response.Headers.CacheControl = isPublic ? "public, max-age=31536000, immutable" : "private, no-store";
            return Results.Stream(stream, "image/png");
        });
        return app;
    }

    public static string Url(string imagePath) => "/media/" + imagePath;
}
