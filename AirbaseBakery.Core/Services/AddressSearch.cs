using System.Net.Http.Json;
using System.Text.Json;
using AirbaseBakery.Core.Options;

namespace AirbaseBakery.Core.Services;

/// <summary>Suggests real addresses while the owner types where customers pick up.</summary>
public sealed class AddressSearch(IHttpClientFactory httpClients, IOptions<MapsOptions> options, StoreConfigReader store)
{
    public const string HttpClientName = "Maps";
    public const int MinLength = 3;
    public const int MaxLength = 200; // the longest pickup place

    public bool IsOn => !string.IsNullOrWhiteSpace(options.Value.Key);

    /// <summary>Up to five addresses or named places in the country the store's time zone is in, best match first.</summary>
    public async Task<IReadOnlyList<string>> FindAsync(string? typed, CancellationToken cancellationToken = default)
    {
        string query = typed?.Trim() ?? string.Empty;
        if (!IsOn || query.Length is < MinLength or > MaxLength)
        {
            return [];
        }

        string url = $"{options.Value.Endpoint.TrimEnd('/')}/geocode:autocomplete?api-version=2026-01-01&top=5&query={Uri.EscapeDataString(query)}";
        // Azure Maps needs a point to search near: closer matches come first, but the rest of the country is found too.
        string timeZone = (await store.GetAsync()).TimeZoneId;
        url += timeZone == "Europe/London" ? "&countryRegion=GB&coordinates=0.71,52.25" // Bury St Edmunds
            : timeZone.StartsWith("America/", StringComparison.Ordinal) ? "&countryRegion=US&coordinates=-98.5,39.8"
            : "&coordinates=10,50"; // the middle of Europe

        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Add("subscription-key", options.Value.Key!.Trim());
        using HttpResponseMessage response = await httpClients.CreateClient(HttpClientName).SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();
        JsonElement answer = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken);
        return answer.GetProperty("features").EnumerateArray()
            .Select(f => Describe(f.GetProperty("properties")))
            .Where(a => a.Length is > 0 and <= MaxLength)
            .Distinct()
            .ToList();
    }

    private static string Describe(JsonElement place)
    {
        string? name = Text(place, "name");
        string? address = place.TryGetProperty("address", out JsonElement a) ? Text(a, "formattedAddress") : null;
        // The town and postcode are enough in the UK.
        foreach (string ending in new[] { ", United Kingdom", ", England" })
        {
            if (address?.EndsWith(ending, StringComparison.Ordinal) == true)
            {
                address = address[..^ending.Length];
            }
        }

        return string.Join(", ", new[] { name, address }.Where(part => !string.IsNullOrWhiteSpace(part)).Distinct());
    }

    private static string? Text(JsonElement parent, string name) =>
        parent.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
