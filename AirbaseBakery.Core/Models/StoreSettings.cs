using System.ComponentModel.DataAnnotations;

namespace AirbaseBakery.Core.Models;

public class StoreSettings
{
    public int Id { get; set; }

    /// <summary>No longer used. Kept so what was saved before isn't erased.</summary>
    public int MinimumNoticeDays { get; set; } = 3;

    /// <summary>Blank until the owner saves one in Settings: the configured zone is used.</summary>
    public string TimeZoneId { get; set; } = string.Empty;

    /// <summary>Secret token in the owner's calendar subscription URL (.ics). Regenerate to revoke.</summary>
    [MaxLength(64)]
    public string? CalendarFeedToken { get; set; }

    /// <summary>Secret in the link that lets someone past the closed sign. Null when no link is in use; clearing it shuts out everyone who used it.</summary>
    [MaxLength(64)]
    public string? VisitorPassToken { get; set; }

    /// <summary>When true, customers cannot place new online orders.</summary>
    public bool OrdersPaused { get; set; }

    [MaxLength(400)]
    public string? OrdersPausedMessage { get; set; }

    /// <summary>
    /// Not used any more: each bake has its own smallest order for private pickups. It stays until the version that read it is
    /// no longer live, because a deploy changes the database first.
    /// </summary>
    public int? PrivatePickupMinimum { get; set; }

    /// <summary>Whether the storefront shows seasonal banners and effects at all.</summary>
    public bool SeasonalThemeEnabled { get; set; } = true;

    /// <summary>Keys of <see cref="Seasons"/> whose banner and effect the owner turned off.</summary>
    public List<string> DisabledSeasonKeys { get; set; } = [];

    /// <summary>Keys of the OwnerNotices that are emailed to the owner. Null until they choose: each has its own starting point.</summary>
    public List<string>? OwnerEmailNotices { get; set; }

    /// <summary>The same for the owner's phone.</summary>
    public List<string>? OwnerPhoneNotices { get; set; }

    /// <summary>City/area where the bakery is based out of (e.g. "St. Edmund, UK").</summary>
    [MaxLength(200)]
    public string? BasedLocation { get; set; }

    /// <summary>Most common pickup location/spot (exact details shared once confirmed).</summary>
    [MaxLength(300)]
    public string? CommonPickupLocation { get; set; }

    [MaxLength(400)]
    public string? LocationAddress { get; set; }

    [MaxLength(500)]
    public string? LocationMapUrl { get; set; }

    /// <summary>Date the privacy notice was last updated (editable in Site Content).</summary>
    public DateOnly? PrivacyLastUpdated { get; set; }

    /// <summary>Owner-controlled maintenance toggle. Null falls back to appsettings Maintenance:Enabled.</summary>
    public bool? MaintenanceEnabled { get; set; }

    /// <summary>Expected return date displayed on the maintenance page.</summary>
    public DateTime? MaintenanceBackDate { get; set; }

    [MaxLength(80)]
    public string? MaintenanceBadge { get; set; }

    [MaxLength(160)]
    public string? MaintenanceHeading { get; set; }

    [MaxLength(600)]
    public string? MaintenanceMessage { get; set; }

    [MaxLength(120)]
    public string? MaintenanceFooterNote { get; set; }

    /// <summary>Auto-generated 256-bit secret (Base64) for HMAC-SHA256 order confirmation verification codes and QR signatures.</summary>
    [MaxLength(128)]
    public string? OrderVerificationSecret { get; set; }
}
