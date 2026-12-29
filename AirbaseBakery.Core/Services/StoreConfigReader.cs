using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Options;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.Core.Services;

public sealed record ResolvedContactChannel(
    int? Id,
    string ChannelType,
    string? Platform,
    string Name,
    string? Subtitle,
    string Value,
    int SortOrder)
{
    public bool IsEmail => string.Equals(ChannelType, ContactChannelTypes.Email, StringComparison.OrdinalIgnoreCase);
    public bool IsPhone => string.Equals(ChannelType, ContactChannelTypes.Phone, StringComparison.OrdinalIgnoreCase);
    public bool IsSocial => string.Equals(ChannelType, ContactChannelTypes.Social, StringComparison.OrdinalIgnoreCase);

    public string IconName => ChannelType switch
    {
        ContactChannelTypes.Email => "mail",
        ContactChannelTypes.Phone => "phone",
        _ => (Platform ?? Name).Trim().ToLowerInvariant() switch
        {
            "facebook" => "facebook",
            "instagram" => "instagram",
            "tiktok" => "tiktok",
            "x" or "twitter" => "x-social",
            "youtube" => "youtube",
            "pinterest" => "pinterest",
            "whatsapp" => "whatsapp",
            _ => "globe"
        }
    };

    public string Href
    {
        get
        {
            string v = Value.Trim();
            if (IsEmail)
            {
                return "mailto:" + v;
            }

            if (IsPhone)
            {
                string digits = new(v.Where(c => char.IsDigit(c) || c == '+').ToArray());
                return "tel:" + digits;
            }

            return v;
        }
    }

    public string SmsHref
    {
        get
        {
            string digits = new(Value.Trim().Where(c => char.IsDigit(c) || c == '+').ToArray());
            return "sms:" + digits;
        }
    }

    public string DisplaySubtitle => !string.IsNullOrWhiteSpace(Subtitle) ? Subtitle : Value;
}

public sealed record ResolvedStoreConfig(
    string TimeZoneId,
    string BasedLocation,
    string CommonPickupLocation,
    string? LocationAddress,
    string? LocationMapUrl,
    DateOnly? PrivacyLastUpdated,
    bool MaintenanceEnabled,
    DateTime? MaintenanceBackDate,
    string MaintenanceBadge,
    string MaintenanceHeading,
    string MaintenanceMessage,
    string MaintenanceFooterNote,
    IReadOnlyList<ResolvedContactChannel> Channels)
{
    /// <summary>What a visitor's link must hold to get past the closed sign, or null when there is no link.</summary>
    public string? VisitorPassToken { get; init; }

    public string PrimaryEmail =>
        Channels.FirstOrDefault(c => c.IsEmail)?.Value.Trim() ?? "hq@airbasebakery.com";
}

/// <summary>
/// Reads store configuration from the database (<see cref="StoreSettings"/> &amp; <see cref="ContactChannelConfig"/>)
/// and falls back cleanly to appsettings defaults when not yet customized in the Admin UI.
/// </summary>
public sealed class StoreConfigReader(
    StoreDbContext db,
    IOptionsMonitor<StoreOptions> storeOptions,
    IOptionsMonitor<MaintenanceOptions> maintenanceOptions,
    TimeProvider clock)
{
    private ResolvedStoreConfig? cached;

    public async Task<ResolvedStoreConfig> GetAsync(CancellationToken cancellationToken = default)
    {
        if (cached is not null)
        {
            return cached;
        }

        StoreSettings? dbSettings = null;
        List<ContactChannelConfig> dbChannels = [];
        try
        {
            dbSettings = await db.StoreSettings.AsNoTracking()
                .OrderBy(x => x.Id)
                .FirstOrDefaultAsync(cancellationToken);
            dbChannels = await db.ContactChannels.AsNoTracking()
                .OrderBy(x => x.SortOrder)
                .ThenBy(x => x.Id)
                .ToListAsync(cancellationToken);
        }
        catch
        {
            // During error pages or before migrations, fall back cleanly to options/defaults.
        }

        StoreOptions opts = storeOptions.CurrentValue;
        MaintenanceOptions maint = maintenanceOptions.CurrentValue;

        string tz = !string.IsNullOrWhiteSpace(dbSettings?.TimeZoneId) && IsValidTimeZone(dbSettings.TimeZoneId)
            ? dbSettings.TimeZoneId
            : !string.IsNullOrWhiteSpace(opts.TimeZoneId) && IsValidTimeZone(opts.TimeZoneId)
                ? opts.TimeZoneId
                : "Europe/London";

        string basedLocation = !string.IsNullOrWhiteSpace(dbSettings?.BasedLocation)
            ? dbSettings.BasedLocation.Trim()
            : !string.IsNullOrWhiteSpace(opts.Location?.ShortName)
                ? opts.Location.ShortName.Trim()
                : "St. Edmund, UK";

        string commonPickup = !string.IsNullOrWhiteSpace(dbSettings?.CommonPickupLocation)
            ? dbSettings.CommonPickupLocation.Trim()
            : basedLocation;

        string? address = !string.IsNullOrWhiteSpace(dbSettings?.LocationAddress)
            ? dbSettings.LocationAddress.Trim()
            : opts.Location?.Address;

        string? mapUrl = !string.IsNullOrWhiteSpace(dbSettings?.LocationMapUrl)
            ? dbSettings.LocationMapUrl.Trim()
            : opts.Location?.MapUrl;

        List<ResolvedContactChannel> channels;
        if (dbChannels.Count > 0)
        {
            channels = dbChannels.Select(c => new ResolvedContactChannel(
                c.Id,
                c.ChannelType,
                c.Platform,
                c.Name,
                c.Subtitle,
                c.Value,
                c.SortOrder)).ToList();
        }
        else if (opts.Channels.Count > 0)
        {
            channels = opts.Channels.Select((c, idx) => new ResolvedContactChannel(
                null,
                c.IsEmail ? ContactChannelTypes.Email : ContactChannelTypes.Social,
                c.IsEmail ? null : InferPlatform(c.Name, c.Url),
                c.Name,
                c.IsEmail ? c.Url : c.Text,
                c.Url,
                idx)).ToList();
        }
        else
        {
            channels =
            [
                new(null, ContactChannelTypes.Social, SocialPlatforms.Facebook, "Facebook", "Message me on Facebook",
                    "https://www.facebook.com/p/Airbase-Bakery-61594986096476/", 0),
                new(null, ContactChannelTypes.Email, null, "Email", "hq@airbasebakery.com",
                    "hq@airbasebakery.com", 1)
            ];
        }

        // The site opens by itself on the day the owner chose, never on one from the server's settings.
        DateTime now = TimeZoneInfo.ConvertTime(clock.GetUtcNow(), TimeZoneInfo.FindSystemTimeZoneById(tz)).DateTime;
        bool maintEnabled = (dbSettings?.MaintenanceEnabled ?? maint.Enabled) && !(dbSettings?.MaintenanceBackDate?.Date <= now.Date);
        // Once the owner has put the sign up, no day means they don't know yet.
        DateTime? maintBackDate = dbSettings?.MaintenanceEnabled is not null || maint.BackDate == default ? dbSettings?.MaintenanceBackDate : dbSettings?.MaintenanceBackDate ?? maint.BackDate;
        string maintBadge = string.IsNullOrWhiteSpace(dbSettings?.MaintenanceBadge) ? "Oven warming up" : dbSettings.MaintenanceBadge.Trim();
        string maintHeading = string.IsNullOrWhiteSpace(dbSettings?.MaintenanceHeading) ? "We'll be back soon" : dbSettings.MaintenanceHeading.Trim();
        string maintMessage = string.IsNullOrWhiteSpace(dbSettings?.MaintenanceMessage)
            ? "We are undergoing a little maintenance. Thanks for your patience."
            : dbSettings.MaintenanceMessage.Trim();
        string maintFooter = string.IsNullOrWhiteSpace(dbSettings?.MaintenanceFooterNote)
            ? "see you next pickup day!"
            : dbSettings.MaintenanceFooterNote.Trim();

        cached = new ResolvedStoreConfig(
            tz,
            basedLocation,
            commonPickup,
            address,
            mapUrl,
            dbSettings?.PrivacyLastUpdated,
            maintEnabled,
            maintBackDate,
            maintBadge,
            maintHeading,
            maintMessage,
            maintFooter,
            channels)
        {
            VisitorPassToken = dbSettings?.VisitorPassToken
        };
        return cached;
    }

    public static bool IsValidTimeZone(string? id)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return false;
        }

        try
        {
            TimeZoneInfo.FindSystemTimeZoneById(id);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static string InferPlatform(string name, string url)
    {
        string combined = $"{name} {url}".ToLowerInvariant();
        if (combined.Contains("facebook")) return SocialPlatforms.Facebook;
        if (combined.Contains("instagram")) return SocialPlatforms.Instagram;
        if (combined.Contains("tiktok")) return SocialPlatforms.TikTok;
        if (combined.Contains("twitter") || combined.Contains("x.com")) return SocialPlatforms.X;
        if (combined.Contains("youtube")) return SocialPlatforms.YouTube;
        if (combined.Contains("pinterest")) return SocialPlatforms.Pinterest;
        if (combined.Contains("whatsapp") || combined.Contains("wa.me")) return SocialPlatforms.WhatsApp;
        return SocialPlatforms.Website;
    }
}
