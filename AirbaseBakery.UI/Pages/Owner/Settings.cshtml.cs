using System.ComponentModel.DataAnnotations;
using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Options;
using AirbaseBakery.Core.Services;
using AirbaseBakery.UI.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AirbaseBakery.UI.Pages.Owner;

public class SettingsModel(StoreDbContext db, StoreConfigReader configReader, StoreCalendar calendar, IOptions<EmailOptions> email) : PageModel
{
    /// <summary>Where the site emails the owner. Null when email isn't set up.</summary>
    public string? OwnerInbox => string.IsNullOrWhiteSpace(email.Value.Provider) ? null : email.Value.Owner.TrimToNull();

    /// <summary>Every email the site sends the owner. Keep it in step with OrderNotifications and Conversations.</summary>
    public static readonly IReadOnlyList<(string When, string What)> OwnerEmails =
    [
        ("Someone sends you a message", "One email, then no more about that conversation until you reply."),
        ("Someone asks for something", "Custom bakes, other pickup dates and requests for the next order."),
        ("A custom order is paid", "What to bake and when they pick it up."),
        ("A custom order falls through", "They said no to the price, or didn't pay in time."),
        ("A customer cancels their order", "What not to bake. Their money goes back by itself."),
        ("Orders close for a pickup date", "The final count of every roll to bake."),
        ("Something is wrong with a payment", "A refund that failed, or a bank asking for money back.")
    ];

    public DateOnly Today => calendar.Today;

    public static readonly IReadOnlyList<(string Id, string Label)> CommonTimeZones =
    [
        ("Europe/London", "United Kingdom"),
        ("Europe/Berlin", "Central Europe / Germany / Italy"),
        ("America/New_York", "US Eastern"),
        ("America/Chicago", "US Central"),
        ("America/Denver", "US Mountain"),
        ("America/Los_Angeles", "US Pacific"),
        ("America/Anchorage", "US Alaska"),
        ("Pacific/Honolulu", "US Hawaii"),
        ("Asia/Tokyo", "Japan"),
        ("Asia/Seoul", "South Korea"),
        ("Pacific/Guam", "Guam"),
        ("UTC", "UTC")
    ];

    [BindProperty]
    public LocationInput Location { get; set; } = new();

    [BindProperty]
    public MaintenanceInput Maintenance { get; set; } = new();

    [BindProperty]
    public ChannelInput NewChannel { get; set; } = new();

    public IReadOnlyList<ResolvedContactChannel> Channels { get; private set; } = [];
    public bool SiteClosed { get; private set; }

    /// <summary>The secret in the link that lets someone past the closed sign, if there is one.</summary>
    public string? VisitorPassToken { get; private set; }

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

        [StringLength(120)]
        public string? Name { get; set; }

        [StringLength(240)]
        public string? Subtitle { get; set; }

        [Required(ErrorMessage = "Enter the email, phone number or link.")]
        [StringLength(500)]
        public string Value { get; set; } = string.Empty;
    }

    public Task OnGetAsync() => LoadAsync();

    public async Task<IActionResult> OnPostSaveLocationAsync()
    {
        ModelState.Clear();
        TryValidateModel(Location, nameof(Location));

        if (!StoreConfigReader.IsValidTimeZone(Location.TimeZoneId))
        {
            ModelState.AddModelError("Location.TimeZoneId", "Choose a time zone from the list.");
        }

        string? mapLink = WebLink(Location.LocationMapUrl);
        if (mapLink is null && !string.IsNullOrWhiteSpace(Location.LocationMapUrl))
        {
            ModelState.AddModelError("Location.LocationMapUrl", LinkHelp);
        }

        if (!ModelState.IsValid)
        {
            return await NotSavedAsync(Location);
        }

        StoreSettings settings = await GetOrCreateSettingsAsync();
        settings.BasedLocation = Location.BasedLocation.Trim();
        settings.CommonPickupLocation = Location.CommonPickupLocation.Trim();
        settings.LocationAddress = Location.LocationAddress.TrimToNull();
        settings.LocationMapUrl = mapLink;
        settings.TimeZoneId = Location.TimeZoneId.Trim();
        await db.SaveChangesAsync();

        TempData.Success("Location and time zone saved.");
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostSaveMaintenanceAsync()
    {
        ModelState.Clear();
        TryValidateModel(Maintenance, nameof(Maintenance));

        if (Maintenance.Enabled && Maintenance.BackDate is null)
        {
            ModelState.AddModelError("Maintenance.BackDate", "Choose the day you expect to reopen.");
        }
        else if (Maintenance.Enabled && Maintenance.BackDate < calendar.Today)
        {
            ModelState.AddModelError("Maintenance.BackDate", "That day has passed. Choose today or later.");
        }

        if (!ModelState.IsValid)
        {
            return await NotSavedAsync(Maintenance);
        }

        StoreSettings settings = await GetOrCreateSettingsAsync();
        settings.MaintenanceEnabled = Maintenance.Enabled;
        if (Maintenance.BackDate is { } d)
        {
            settings.MaintenanceBackDate = d.ToDateTime(TimeOnly.MinValue);
        }
        settings.MaintenanceBadge = Maintenance.Badge.TrimToNull();
        settings.MaintenanceHeading = Maintenance.Heading.TrimToNull();
        settings.MaintenanceMessage = Maintenance.Message.TrimToNull();
        settings.MaintenanceFooterNote = Maintenance.FooterNote.TrimToNull();

        await db.SaveChangesAsync();
        TempData.Success(Maintenance.Enabled
            ? "Your site is closed. Visitors see the sign, and you can still look around while signed in."
            : "Saved. Your site is open to visitors.");
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostVisitorLinkAsync(bool on)
    {
        StoreSettings settings = await GetOrCreateSettingsAsync();
        bool replaced = settings.VisitorPassToken is not null;
        settings.VisitorPassToken = on ? VisitorPass.NewToken() : null;
        await db.SaveChangesAsync();
        TempData.Success(
            !on ? "The link is off. Whoever used it sees the closed sign again."
            : replaced ? "New link made. The old one no longer works."
            : "Your link is ready to copy.");
        return RedirectToPage(null, null, null, "settings-visitor-heading");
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
            if (WebLink(val) is { } link)
            {
                val = link;
            }
            else
            {
                ModelState.AddModelError("NewChannel.Value", LinkHelp);
            }
        }

        if (!ModelState.IsValid)
        {
            return await NotSavedAsync(NewChannel);
        }

        string? platform = type == ContactChannelTypes.Social ? NewChannel.Platform ?? SocialPlatforms.Website : null;
        string name = NewChannel.Name.TrimToNull() ?? platform ?? type;
        await EnsureDbChannelsSeededAsync();
        int nextSort = await db.ContactChannels.Select(c => (int?)c.SortOrder).MaxAsync() ?? -1;

        db.ContactChannels.Add(new ContactChannelConfig
        {
            ChannelType = type,
            Platform = platform,
            Name = name,
            Subtitle = NewChannel.Subtitle.TrimToNull(),
            Value = val,
            SortOrder = nextSort + 1
        });
        await db.SaveChangesAsync();

        TempData.Success($"Added {name} to your Contact page.");
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostDeleteChannelAsync(int? id, int position)
    {
        await EnsureDbChannelsSeededAsync();
        List<ContactChannelConfig> all = await OrderedChannelsAsync();
        ContactChannelConfig? item = all.ElementAtOrDefault(IndexOf(all, id, position));
        if (item is not null && all.Count == 1)
        {
            // With none left, the built-in ones would come back.
            TempData.Error("Keep at least one way for customers to reach you. Add the new one first.");
        }
        else if (item is not null)
        {
            db.ContactChannels.Remove(item);
            await db.SaveChangesAsync();
            TempData.Success($"Removed {item.Name}.");
        }

        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostMoveChannelAsync(int? id, int position, int direction)
    {
        await EnsureDbChannelsSeededAsync();
        List<ContactChannelConfig> all = await OrderedChannelsAsync();
        int index = IndexOf(all, id, position);
        int target = index + (direction < 0 ? -1 : 1);
        if (index >= 0 && index < all.Count && target >= 0 && target < all.Count)
        {
            (all[index], all[target]) = (all[target], all[index]);
            for (int i = 0; i < all.Count; i++)
            {
                all[i].SortOrder = i;
            }
            await db.SaveChangesAsync();
        }

        return RedirectToPage(null, null, null, "settings-channels-heading");
    }

    private const string LinkHelp = "Copy the whole link from your browser and paste it here. It should start with https://.";

    /// <summary>The link with https:// added when it was left off, or null when it isn't a safe web link.</summary>
    private static string? WebLink(string? value)
    {
        if (value.TrimToNull() is not { } link)
        {
            return null;
        }

        if (!link.Contains("://"))
        {
            link = "https://" + link;
        }

        return Uri.TryCreate(link, UriKind.Absolute, out Uri? uri) &&
               uri.Scheme == Uri.UriSchemeHttps && uri.UserInfo.Length == 0 && uri.Host.Contains('.')
            ? link
            : null;
    }

    private Task<List<ContactChannelConfig>> OrderedChannelsAsync() =>
        db.ContactChannels.OrderBy(c => c.SortOrder).ThenBy(c => c.Id).ToListAsync();

    /// <summary>Built-in channels have no id until they are first saved, so those are found by their place in the list.</summary>
    private static int IndexOf(List<ContactChannelConfig> all, int? id, int position) =>
        id is null ? position : all.FindIndex(c => c.Id == id);

    private async Task<IActionResult> NotSavedAsync(object posted)
    {
        await LoadAsync(posted);
        TempData.Error("Not saved yet. Fix the part marked in red below, then save again.");
        return Page();
    }

    /// <summary>Fills every form from what is saved, except the one that was just posted.</summary>
    private async Task LoadAsync(object? posted = null)
    {
        ResolvedStoreConfig cfg = await configReader.GetAsync();
        Channels = cfg.Channels;
        SiteClosed = cfg.MaintenanceEnabled;
        VisitorPassToken = cfg.VisitorPassToken;
        if (posted is not LocationInput)
        {
            Location = new LocationInput
            {
                BasedLocation = cfg.BasedLocation,
                CommonPickupLocation = cfg.CommonPickupLocation,
                LocationAddress = cfg.LocationAddress,
                LocationMapUrl = cfg.LocationMapUrl,
                TimeZoneId = cfg.TimeZoneId
            };
        }

        if (posted is not MaintenanceInput)
        {
            Maintenance = new MaintenanceInput
            {
                Enabled = cfg.MaintenanceEnabled,
                BackDate = DateOnly.FromDateTime(cfg.MaintenanceBackDate) is var back && back >= Today ? back : null,
                Badge = cfg.MaintenanceBadge,
                Heading = cfg.MaintenanceHeading,
                Message = cfg.MaintenanceMessage,
                FooterNote = cfg.MaintenanceFooterNote
            };
        }

        if (posted is not ChannelInput)
        {
            NewChannel = new ChannelInput();
        }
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
