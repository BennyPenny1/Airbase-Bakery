using System.Text.Json;
using AirbaseBakery.Core.Services;

namespace AirbaseBakery.UI.Infrastructure;

/// <summary>Describes the bakery the way search engines read it, using only what the site already shows publicly.</summary>
public static class BakeryListing
{
    public static string Json(ResolvedStoreConfig store, string origin, string description, string? photo)
    {
        var listing = new Dictionary<string, object>
        {
            ["@context"] = "https://schema.org",
            ["@type"] = "Bakery",
            ["name"] = "Airbase Bakery",
            ["url"] = origin + "/",
            ["description"] = description,
            ["image"] = photo ?? origin + "/brand/logo.png",
            ["servesCuisine"] = "Cinnamon rolls",
            ["areaServed"] = store.BasedLocation
        };
        string[] profiles = store.Channels.Where(c => c.IsSocial).Select(c => c.Href).ToArray();
        if (profiles.Length > 0)
        {
            listing["sameAs"] = profiles;
        }

        // The default encoder writes < and > as codes, so nothing typed into settings can end the script block.
        return JsonSerializer.Serialize(listing);
    }
}
