namespace AirbaseBakery.Core.Options;

/// <summary>Azure Maps, which suggests addresses in the owner's pickup forms. Bound from "Maps".</summary>
public sealed class MapsOptions
{
    public const string Section = "Maps";

    /// <summary>Without a key the pickup place is a plain text box.</summary>
    public string? Key { get; set; }

    public string Endpoint { get; set; } = "https://atlas.microsoft.com";
}
