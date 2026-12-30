using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Email;
using AirbaseBakery.Core.Images;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Options;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.Core.Services;

/// <summary>Finds the logo, colors and tagline for emails, so they match the site, and the owner's own words for them.</summary>
public sealed class EmailBrand(StoreDbContext db, IOptions<StripeOptions> site)
{
    /// <summary>Always a PNG, because some mail apps show neither SVG nor WebP. It also keeps working in old emails after the logo changes.</summary>
    public const string LogoPath = "/brand/logo.png";

    public async Task<EmailLook> GetLookAsync(CancellationToken cancellationToken = default)
    {
        SiteTheme? theme = await db.SiteThemes.AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == SiteTheme.SettingsId, cancellationToken);
        SitePalette colors = SiteTheme.PaletteOf(theme);
        string tagline = await GetTaglineAsync(cancellationToken);
        List<EmailWords> words = await db.EmailWords.AsNoTracking().ToListAsync(cancellationToken);

        // Mail apps load the logo from the site, so without a public address (for example on a developer's
        // computer) the email would show a broken picture.
        if (!Uri.TryCreate(site.Value.PublicOrigin, UriKind.Absolute, out Uri? origin) || origin.IsLoopback)
        {
            return new EmailLook(null, colors, tagline) { Words = words };
        }

        string path = $"{LogoPath}?v={BrandArt.Version(colors, theme?.LogoImagePath)}";
        return new EmailLook(new Uri(origin, path).AbsoluteUri, colors, tagline) { Words = words };
    }

    /// <summary>A page of the site as a link for an email. Null while the site has no public address.</summary>
    public string? PageUrl(string path) =>
        Uri.TryCreate(site.Value.PublicOrigin, UriKind.Absolute, out Uri? origin) ? new Uri(origin, path).AbsoluteUri : null;

    /// <summary>The owner's tagline, or the built-in one while it is blank.</summary>
    public async Task<string> GetTaglineAsync(CancellationToken cancellationToken = default)
    {
        string? saved = await db.SiteCopy.AsNoTracking()
            .Where(c => c.Id == SiteCopy.SettingsId)
            .Select(c => c.Tagline)
            .FirstOrDefaultAsync(cancellationToken);
        return SiteCopyField.All[nameof(SiteCopy.Tagline)].Display(saved);
    }
}
