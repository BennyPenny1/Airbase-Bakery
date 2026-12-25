using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Email;
using AirbaseBakery.Core.Images;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Options;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.Core.Services;

/// <summary>Finds the logo and colors for customer emails, so they match the site.</summary>
public sealed class EmailBrand(StoreDbContext db, IOptions<StripeOptions> site)
{
    /// <summary>A PNG in the site's colors, because most mail apps don't show SVG images.</summary>
    public const string DefaultLogoPath = "/brand/logo.png";

    public async Task<EmailLook> GetLookAsync(CancellationToken cancellationToken = default)
    {
        SiteTheme? theme = await db.SiteThemes.AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == SiteTheme.SettingsId, cancellationToken);
        SitePalette colors = SiteTheme.PaletteOf(theme);

        // Mail apps load the logo from the site, so without a public address (for example on a developer's
        // computer) the email would show a broken picture.
        if (!Uri.TryCreate(site.Value.PublicOrigin, UriKind.Absolute, out Uri? origin) || origin.IsLoopback)
        {
            return new EmailLook(null, colors);
        }

        string path = string.IsNullOrWhiteSpace(theme?.LogoImagePath)
            ? $"{DefaultLogoPath}?v={BrandArt.Version(colors)}"
            : $"/media/{theme.LogoImagePath}";
        return new EmailLook(new Uri(origin, path).AbsoluteUri, colors);
    }
}
