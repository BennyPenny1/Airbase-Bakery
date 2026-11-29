namespace AirbaseBakery.UI.Infrastructure;

/// <summary>Details used in the privacy notice. Bound from "Privacy".</summary>
public sealed class PrivacyOptions
{
    public const string Section = "Privacy";

    /// <summary>Who runs the site (the data controller), as you want it shown.</summary>
    public string BusinessName { get; set; } = string.Empty;

    public string? OwnerName { get; set; }
    public string Location { get; set; } = string.Empty;

    /// <summary>Email for privacy requests; falls back to the first email contact channel.</summary>
    public string? Email { get; set; }

    public DateOnly LastUpdated { get; set; }
}