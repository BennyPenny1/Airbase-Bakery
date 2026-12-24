using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Options;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.Core.Services;

/// <summary>Finds the logo for customer emails: the main brand logo from Theme &amp; Logos, or the built-in one.</summary>
public sealed class EmailBrand(StoreDbContext db, IOptions<StripeOptions> site)
{
    /// <summary>A PNG, because most mail apps don't show SVG images.</summary>
    public const string DefaultLogoPath = "/img/email-logo.png";

    /// <summary>
    /// Null when the site has no public address (for example on a developer's computer): mail apps load the logo
    /// from the site, so the email would show a broken picture.
    /// </summary>
    public async Task<string?> GetLogoUrlAsync(CancellationToken cancellationToken = default)
    {
        if (!Uri.TryCreate(site.Value.PublicOrigin, UriKind.Absolute, out Uri? origin) || origin.IsLoopback)
        {
            return null;
        }

        string? uploaded = await db.SiteThemes.AsNoTracking()
            .Where(t => t.Id == SiteTheme.SettingsId)
            .Select(t => t.LogoImagePath)
            .FirstOrDefaultAsync(cancellationToken);
        return new Uri(origin, string.IsNullOrWhiteSpace(uploaded) ? DefaultLogoPath : $"/media/{uploaded}").AbsoluteUri;
    }
}
