using System.ComponentModel.DataAnnotations;
using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Services;
using AirbaseBakery.UI.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.UI.Pages.Owner;

public class SettingsModel(StoreDbContext db, StoreConfigReader configReader) : PageModel
{
    public static readonly IReadOnlyList<(string Id, string Label)> CommonTimeZones =
    [
        ("Europe/London", "United Kingdom (Europe/London)"),
        ("Europe/Berlin", "Central Europe / Germany / Italy (Europe/Berlin)"),
        ("America/New_York", "US Eastern (America/New_York)"),
        ("America/Chicago", "US Central (America/Chicago)"),
        ("America/Denver", "US Mountain (America/Denver)"),
        ("America/Los_Angeles", "US Pacific (America/Los_Angeles)"),
        ("America/Anchorage", "US Alaska (America/Anchorage)"),
        ("Pacific/Honolulu", "US Hawaii (Pacific/Honolulu)"),
        ("Asia/Tokyo", "Japan (Asia/Tokyo)"),
        ("Asia/Seoul", "South Korea (Asia/Seoul)"),
        ("Pacific/Guam", "Guam (Pacific/Guam)"),
        ("UTC", "UTC")
    ];

    [BindProperty]
    public LocationInput Location { get; set; } = new();

    [BindProperty]
    public MaintenanceInput Maintenance { get; set; } = new();

    [BindProperty]
    public ChannelInput NewChannel { get; set; } = new();

    public IReadOnlyList<ResolvedContactChannel> Channels { get; private set; } = [];
    public bool ChannelsCustomizedInDb { get; private set; }

    public class LocationInput
    {
        [Required(ErrorMessage = "Enter where your bakery is based out of.")]
        [StringLength(200)]
        public string BasedLocation { get; set; } = string.Empty;

        [Required(ErrorMessage = "Enter your most common pickup location.")]
        [StringLength(300)]
        public string CommonPickupLocation { get; set; } = string.Empty;

        [StringLength(400)]
        public string? LocationAddress { get; set; }

        [StringLength(500)]
        public string? LocationMapUrl { get; set; }

        [Required]
        [StringLength(100)]
        public string TimeZoneId { get; set; } = "Europe/London";
    }

    public class MaintenanceInput
    {
        public bool Enabled { get; set; }
        public DateOnly? BackDate { get; set; }

        [StringLength(80)]
        public string? Badge { get; set; }

        [StringLength(160)]
        public string? Heading { get; set; }

        [StringLength(600)]
        public string? Message { get; set; }

        [StringLength(120)]
        public string? FooterNote { get; set; }
    }

    public class ChannelInput
    {
        [Required]
        public string ChannelType { get; set; } = ContactChannelTypes.Social;

        public string? Platform { get; set; } = SocialPlatforms.Facebook;

        [Required(ErrorMessage = "Enter a display label.")]
        [StringLength(120)]
        public string Name { get; set; } = string.Empty;

        [StringLength(240)]
        public string? Subtitle { get; set; }

        [Required(ErrorMessage = "Enter an email, phone number, or https:// link.")]
        [StringLength(500)]
        public string Value { get; set; } = string.Empty;
    }

    public async Task OnGetAsync()
    {
        await LoadAsync();
        ResolvedStoreConfig cfg = await configReader.GetAsync();
        Location = new LocationInput
        {
            BasedLocation = cfg.BasedLocation,
            CommonPickupLocation = cfg.CommonPickupLocation,
            LocationAddress = cfg.LocationAddress,
            LocationMapUrl = cfg.LocationMapUrl,
            TimeZoneId = cfg.TimeZoneId
        };
        Maintenance = new MaintenanceInput
        {
            Enabled = cfg.MaintenanceEnabled,
            BackDate = DateOnly.FromDateTime(cfg.MaintenanceBackDate),
            Badge = cfg.MaintenanceBadge,
            Heading = cfg.MaintenanceHeading,
            Message = cfg.MaintenanceMessage,
            FooterNote = cfg.MaintenanceFooterNote
        };
    }

    public async Task<IActionResult> OnPostSaveLocationAsync()
    {
        ModelState.Clear();
        TryValidateModel(Location, nameof(Location));

        if (!StoreConfigReader.IsValidTimeZone(Location.TimeZoneId))
        {
            ModelState.AddModelError("Location.TimeZoneId", "Choose a valid time zone.");
        }

        if (!string.IsNullOrWhiteSpace(Location.LocationMapUrl))
        {
            string trimmed = Location.LocationMapUrl.Trim();
            if (!(Uri.TryCreate(trimmed, UriKind.Absolute, out Uri? uri) && uri.Scheme == Uri.UriSchemeHttps))
            {
                ModelState.AddModelError("Location.LocationMapUrl", "Map URL must start with https://.");
            }
        }

        if (!ModelState.IsValid)
        {
            await LoadAsync();
            return Page();
        }

        StoreSettings settings = await GetOrCreateSettingsAsync();
        settings.BasedLocation = Location.BasedLocation.Trim();
        settings.CommonPickupLocation = Location.CommonPickupLocation.Trim();
        settings.LocationAddress = string.IsNullOrWhiteSpace(Location.LocationAddress) ? null : Location.LocationAddress.Trim();
        settings.LocationMapUrl = string.IsNullOrWhiteSpace(Location.LocationMapUrl) ? null : Location.LocationMapUrl.Trim();
        settings.TimeZoneId = Location.TimeZoneId.Trim();
        await db.SaveChangesAsync();

        TempData.Success("Location, pickup area, and time zone saved.");
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostSaveMaintenanceAsync()
    {
        ModelState.Clear();
        TryValidateModel(Maintenance, nameof(Maintenance));

        if (Maintenance.Enabled && Maintenance.BackDate is null)
        {
            ModelState.AddModelError("Maintenance.BackDate", "Choose an expected return date when maintenance mode is enabled.");
        }

        if (!ModelState.IsValid)
        {
            await LoadAsync();
            return Page();
        }

        StoreSettings settings = await GetOrCreateSettingsAsync();
        settings.MaintenanceEnabled = Maintenance.Enabled;
        if (Maintenance.BackDate is { } d)
        {
            settings.MaintenanceBackDate = d.ToDateTime(TimeOnly.MinValue);
        }
        settings.MaintenanceBadge = string.IsNullOrWhiteSpace(Maintenance.Badge) ? null : Maintenance.Badge.Trim();
        settings.MaintenanceHeading = string.IsNullOrWhiteSpace(Maintenance.Heading) ? null : Maintenance.Heading.Trim();
        settings.MaintenanceMessage = string.IsNullOrWhiteSpace(Maintenance.Message) ? null : Maintenance.Message.Trim();
        settings.MaintenanceFooterNote = string.IsNullOrWhiteSpace(Maintenance.FooterNote) ? null : Maintenance.FooterNote.Trim();

        await db.SaveChangesAsync();
        TempData.Success(Maintenance.Enabled
            ? "Maintenance mode enabled. Visitors now see the Back Soon page while you keep full owner access."
            : "Maintenance mode disabled. Your storefront is open to visitors.");
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostAddChannelAsync()
    {
        ModelState.Clear();
        TryValidateModel(NewChannel, nameof(NewChannel));

        string type = ContactChannelTypes.All.Contains(NewChannel.ChannelType)
            ? NewChannel.ChannelType
            : ContactChannelTypes.Social;
        string val = (NewChannel.Value ?? string.Empty).Trim();

        if (type == ContactChannelTypes.Email)
        {
            if (!new EmailAddressAttribute().IsValid(val) || val.IndexOfAny(['?', '#', ' ']) >= 0)
            {
                ModelState.AddModelError("NewChannel.Value", "Enter a valid email address.");
            }
        }
        else if (type == ContactChannelTypes.Phone)
        {
            int digits = val.Count(char.IsDigit);
            if (digits < 7 || digits > 18)
            {
                ModelState.AddModelError("NewChannel.Value", "Enter a valid phone number.");
            }
        }
        else
        {
            if (!(Uri.TryCreate(val, UriKind.Absolute, out Uri? uri) && uri.Scheme == Uri.UriSchemeHttps))
            {
                ModelState.AddModelError("NewChannel.Value", "Social and website links must start with https://.");
            }
        }

        if (!ModelState.IsValid)
        {
            await LoadAsync();
            return Page();
        }

        await EnsureDbChannelsSeededAsync();
        int nextSort = await db.ContactChannels.Select(c => (int?)c.SortOrder).MaxAsync() ?? -1;

        db.ContactChannels.Add(new ContactChannelConfig
        {
            ChannelType = type,
            Platform = type == ContactChannelTypes.Social ? (NewChannel.Platform ?? SocialPlatforms.Website) : null,
            Name = NewChannel.Name.Trim(),
            Subtitle = string.IsNullOrWhiteSpace(NewChannel.Subtitle) ? null : NewChannel.Subtitle.Trim(),
            Value = val,
            SortOrder = nextSort + 1
        });
        await db.SaveChangesAsync();

        TempData.Success($"Added {NewChannel.Name.Trim()} to your contact channels.");
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostDeleteChannelAsync(int id)
    {
        await EnsureDbChannelsSeededAsync();
        ContactChannelConfig? item = await db.ContactChannels.FirstOrDefaultAsync(c => c.Id == id);
        if (item is not null)
        {
            db.ContactChannels.Remove(item);
            await db.SaveChangesAsync();
            TempData.Success($"Removed {item.Name}.");
        }

        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostMoveChannelAsync(int id, int direction)
    {
        await EnsureDbChannelsSeededAsync();
        List<ContactChannelConfig> all = await db.ContactChannels.OrderBy(c => c.SortOrder).ThenBy(c => c.Id).ToListAsync();
        int index = all.FindIndex(c => c.Id == id);
        int target = index + (direction < 0 ? -1 : 1);
        if (index >= 0 && target >= 0 && target < all.Count)
        {
            (all[index], all[target]) = (all[target], all[index]);
            for (int i = 0; i < all.Count; i++)
            {
                all[i].SortOrder = i;
            }
            await db.SaveChangesAsync();
        }

        return RedirectToPage();
    }

    private async Task LoadAsync()
    {
        ResolvedStoreConfig cfg = await configReader.GetAsync();
        Channels = cfg.Channels;
        ChannelsCustomizedInDb = await db.ContactChannels.AnyAsync();
    }

    private async Task EnsureDbChannelsSeededAsync()
    {
        if (await db.ContactChannels.AnyAsync())
        {
            return;
        }

        ResolvedStoreConfig cfg = await configReader.GetAsync();
        int idx = 0;
        foreach (ResolvedContactChannel ch in cfg.Channels)
        {
            db.ContactChannels.Add(new ContactChannelConfig
            {
                ChannelType = ch.ChannelType,
                Platform = ch.Platform,
                Name = ch.Name,
                Subtitle = ch.Subtitle,
                Value = ch.Value,
                SortOrder = idx++
            });
        }

        await db.SaveChangesAsync();
    }

    private async Task<StoreSettings> GetOrCreateSettingsAsync()
    {
        StoreSettings? settings = await db.StoreSettings.OrderBy(x => x.Id).FirstOrDefaultAsync();
        if (settings is null)
        {
            settings = new StoreSettings { MinimumNoticeDays = StoreCalendar.DefaultNoticeDays };
            db.StoreSettings.Add(settings);
        }

        return settings;
    }
}
