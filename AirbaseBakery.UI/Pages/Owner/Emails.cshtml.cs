using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Images;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Options;
using AirbaseBakery.Core.Services;
using AirbaseBakery.UI.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AirbaseBakery.UI.Pages.Owner;

public class EmailsModel(
    StoreDbContext db,
    PickupScheduleService schedule,
    PickupBroadcastService broadcast,
    EmailSamples samples,
    SiteThemeReader theme,
    IOptions<EmailOptions> emailOptions,
    ImageUploads images) : PageModel
{
    [BindProperty]
    public ComposeInput Compose { get; set; } = new();

    [BindProperty]
    public AddSubscriberInput NewSubscriber { get; set; } = new();

    public List<PickupDaySnapshot> UpcomingPickups { get; private set; } = [];
    public List<PickupSubscriber> Subscribers { get; private set; } = [];
    public List<EmailCampaign> Campaigns { get; private set; } = [];
    public List<PickupDateWizardModel.PhotoChoice> AvailablePhotos { get; private set; } = [];
    public int ActiveSubscriberCount => Subscribers.Count(s => s.IsSubscribed);
    public bool EmailConfigured => broadcast.IsEmailConfigured;
    /// <summary>Where tests and samples go: the bakery inbox, or the signed-in owner when none is set.</summary>
    public string OwnerEmail { get; private set; } = string.Empty;
    public string? LogoUrl { get; private set; }
    public string StudioJson { get; private set; } = "{}";
    public string SubscriberRecipients => Count(ActiveSubscriberCount, "active subscriber", "active subscribers");

    /// <summary>Who a paid-customer email would reach, by pickup day id.</summary>
    public Dictionary<int, string> PaidRecipients { get; private set; } = [];

    private static readonly CultureInfo EnglishDates = CultureInfo.GetCultureInfo("en-US");

    private sealed record SuggestedText(string Subject, string Headline, string Body, string Cta);

    public class ComposeInput
    {
        [Required]
        [AllowedValues(CampaignAudiences.Subscribers, CampaignAudiences.PaidCustomers)]
        public string Audience { get; set; } = CampaignAudiences.Subscribers;

        public int? PickupDayId { get; set; }

        [Required(ErrorMessage = "Enter a subject line.")]
        [StringLength(200)]
        public string Subject { get; set; } = string.Empty;

        [StringLength(200)]
        public string? Headline { get; set; }

        [Required(ErrorMessage = "Write a message.")]
        [StringLength(5000)]
        public string MessageBody { get; set; } = string.Empty;

        [StringLength(64)]
        public string? SelectedHeroImage { get; set; }

        public IFormFile? UploadedHeroImage { get; set; }

        [StringLength(100)]
        public string? CtaLabel { get; set; }

        public bool IncludeMenu { get; set; } = true;
        public bool IncludePickupInfo { get; set; } = true;

        [EmailAddress]
        public string? TestRecipient { get; set; }
    }

    public class AddSubscriberInput
    {
        [Required]
        [EmailAddress]
        [StringLength(254)]
        public string Email { get; set; } = string.Empty;

        [StringLength(200)]
        public string? Name { get; set; }
    }

    public async Task OnGetAsync(int? pickupDayId = null, string? audience = null)
    {
        Compose.PickupDayId = pickupDayId;
        if (CampaignAudiences.All.Contains(audience))
        {
            Compose.Audience = audience!;
        }

        await LoadAsync();
        Compose.TestRecipient = OwnerEmail;

        PickupDaySnapshot? chosen = UpcomingPickups.FirstOrDefault(p => p.PickupDay.Id == pickupDayId);
        Compose.PickupDayId = chosen?.PickupDay.Id;
        SuggestedText suggested = Suggest(Compose.Audience, chosen);
        Compose.Subject = suggested.Subject;
        Compose.Headline = suggested.Headline;
        Compose.MessageBody = suggested.Body;
        Compose.CtaLabel = suggested.Cta;
    }

    public async Task<IActionResult> OnPostSendTestAsync()
    {
        ModelState.Clear();
        TryValidateModel(Compose, nameof(Compose));
        await LoadAsync();
        RequirePickupForPaidCustomers();

        string recipient = string.IsNullOrWhiteSpace(Compose.TestRecipient)
            ? OwnerEmail
            : Compose.TestRecipient.Trim();
        if (string.IsNullOrWhiteSpace(recipient))
        {
            ModelState.AddModelError("Compose.TestRecipient", "Enter an email address to send the test preview to.");
        }

        string? uploadedHero = await TrySaveHeroUploadAsync();
        if (!ModelState.IsValid)
        {
            if (uploadedHero is not null) await images.DeleteAsync(uploadedHero);
            return Page();
        }

        var draft = BuildDraft(uploadedHero ?? Clean(Compose.SelectedHeroImage));
        string origin = $"{Request.Scheme}://{Request.Host}";
        (bool success, string message) = await broadcast.SendTestAsync(draft, recipient, origin);

        if (success)
        {
            TempData.Success(message);
        }
        else
        {
            TempData.Error(message);
        }

        return RedirectToPage(new { pickupDayId = Compose.PickupDayId, audience = Compose.Audience });
    }

    public async Task<IActionResult> OnPostSendCampaignAsync()
    {
        ModelState.Clear();
        TryValidateModel(Compose, nameof(Compose));
        await LoadAsync();
        RequirePickupForPaidCustomers();

        string? uploadedHero = await TrySaveHeroUploadAsync();
        if (!ModelState.IsValid)
        {
            if (uploadedHero is not null) await images.DeleteAsync(uploadedHero);
            return Page();
        }

        var draft = BuildDraft(uploadedHero ?? Clean(Compose.SelectedHeroImage));
        string origin = $"{Request.Scheme}://{Request.Host}";
        CampaignSendResult result = await broadcast.SendCampaignAsync(draft, origin);

        string noun = draft.IsForPaidCustomers ? "customer" : "subscriber";
        if (!result.EmailConfigured)
        {
            TempData.Error("Campaign saved to history, but email sending is not configured yet (set Email:Provider in appsettings).");
        }
        else if (result.Campaign.RecipientCount == 0)
        {
            TempData.Error(draft.IsForPaidCustomers
                ? "Nobody has a paid order for that pickup date."
                : "No active subscribers to send to yet.");
        }
        else if (result.Campaign.FailedCount > 0)
        {
            TempData.Error($"Sent to {result.Campaign.SentCount} of {result.Campaign.RecipientCount} {noun}s ({result.Campaign.FailedCount} failed). {result.Campaign.ErrorSummary}");
        }
        else
        {
            TempData.Success($"Email sent to all {result.Campaign.SentCount} {noun}{(result.Campaign.SentCount == 1 ? "" : "s")}!");
        }

        return RedirectToPage();
    }

    /// <summary>Sends the owner a sample of one customer email, or of all of them when no key is given.</summary>
    public async Task<IActionResult> OnPostSendSampleAsync(string? key)
    {
        (bool success, string message) = await samples.SendAsync(
            string.IsNullOrWhiteSpace(key) ? null : key,
            OwnInbox(),
            $"{Request.Scheme}://{Request.Host}",
            HttpContext.RequestAborted);
        if (success)
        {
            TempData.Success(message);
        }
        else
        {
            TempData.Error(message);
        }

        return RedirectToPage(null, null, null, "samples");
    }

    public async Task<IActionResult> OnPostAddSubscriberAsync()
    {
        ModelState.Clear();
        TryValidateModel(NewSubscriber, nameof(NewSubscriber));
        if (!ModelState.IsValid)
        {
            await LoadAsync();
            return Page();
        }

        await broadcast.SubscribeAsync(NewSubscriber.Email, userId: null, name: NewSubscriber.Name);
        TempData.Success($"Added {NewSubscriber.Email.Trim()} to pickup date alerts.");
        return RedirectToPage(null, null, null, "subscribers");
    }

    public async Task<IActionResult> OnPostRemoveSubscriberAsync(int id)
    {
        PickupSubscriber? sub = await db.PickupSubscribers.FindAsync(id);
        if (sub is not null)
        {
            db.PickupSubscribers.Remove(sub);
            await db.SaveChangesAsync();
            TempData.Success($"Removed {sub.Email}.");
        }

        return RedirectToPage(null, null, null, "subscribers");
    }

    public async Task<IActionResult> OnGetExportSubscribersCsvAsync()
    {
        List<PickupSubscriber> subs = await db.PickupSubscribers.AsNoTracking()
            .OrderByDescending(s => s.IsSubscribed)
            .ThenBy(s => s.Email)
            .ToListAsync();
        var sb = new StringBuilder();
        sb.AppendLine("Email,Name,Status,SubscribedAt");
        foreach (PickupSubscriber s in subs)
        {
            sb.AppendLine($"{s.Email},\"{(s.Name ?? string.Empty).Replace("\"", "\"\"")}\",{(s.IsSubscribed ? "Subscribed" : "Unsubscribed")},{s.SubscribedAt:yyyy-MM-dd}");
        }

        return File(Encoding.UTF8.GetBytes(sb.ToString()), "text/csv; charset=utf-8", "airbase-bakery-subscribers.csv");
    }

    private string OwnInbox() => emailOptions.Value.Owner is { Length: > 0 } inbox
        ? inbox
        : User.FindFirstValue(ClaimTypes.Email) ?? User.Identity?.Name ?? string.Empty;

    private void RequirePickupForPaidCustomers()
    {
        if (Compose.Audience == CampaignAudiences.PaidCustomers &&
            UpcomingPickups.All(p => p.PickupDay.Id != Compose.PickupDayId))
        {
            ModelState.AddModelError("Compose.PickupDayId", "Choose the pickup date these customers paid for.");
        }
    }

    private EmailDraft BuildDraft(string? heroPath) => new(
        Subject: Compose.Subject.Trim(),
        Headline: Clean(Compose.Headline) ?? Compose.Subject.Trim(),
        MessageBody: Compose.MessageBody.Trim(),
        PickupDayId: Compose.PickupDayId,
        HeroImagePath: heroPath,
        CtaLabel: Clean(Compose.CtaLabel),
        IncludeMenu: Compose.IncludeMenu,
        IncludePickupInfo: Compose.IncludePickupInfo,
        Audience: Compose.Audience);

    private async Task<string?> TrySaveHeroUploadAsync()
    {
        if (Compose.UploadedHeroImage is not { Length: > 0 } file)
        {
            return null;
        }

        try
        {
            await using Stream stream = file.OpenReadStream();
            return await images.SaveAsync(stream, file.Length, HttpContext.RequestAborted);
        }
        catch (InvalidDataException ex)
        {
            ModelState.AddModelError("Compose.UploadedHeroImage", ex.Message);
            return null;
        }
    }

    private void ClearPrefix(string prefix)
    {
        foreach (string key in ModelState.Keys.Where(k => k.StartsWith(prefix + ".", StringComparison.Ordinal)).ToList())
        {
            ModelState.Remove(key);
        }
    }

    private async Task LoadAsync()
    {
        OwnerEmail = OwnInbox();
        LogoUrl = (await theme.GetAsync()).LogoUrl;
        UpcomingPickups = await schedule.GetUpcomingPickupDaysAsync(includeUnpublished: true);
        // Paid customers can still be written to after their pickup date has passed.
        if (Compose.PickupDayId is { } id &&
            UpcomingPickups.All(p => p.PickupDay.Id != id) &&
            await schedule.GetPickupDayByIdAsync(id) is { } past)
        {
            UpcomingPickups.Insert(0, past);
        }

        Subscribers = await db.PickupSubscribers.AsNoTracking()
            .OrderByDescending(s => s.IsSubscribed)
            .ThenByDescending(s => s.Id)
            .ToListAsync();
        Campaigns = await db.EmailCampaigns.AsNoTracking()
            .Include(c => c.PickupDay)
            .OrderByDescending(c => c.Id)
            .ToListAsync();

        var photos = new List<PickupDateWizardModel.PhotoChoice>();
        List<Product> products = await db.Products.AsNoTracking().Where(p => p.ImagePath != null).OrderBy(p => p.Name).ToListAsync();
        foreach (Product p in products)
        {
            photos.Add(new PickupDateWizardModel.PhotoChoice(p.ImagePath!, p.Name));
        }

        List<GalleryImage> gallery = await db.GalleryImages.AsNoTracking().OrderBy(g => g.SortOrder).ToListAsync();
        foreach (GalleryImage g in gallery)
        {
            if (photos.All(x => x.ImagePath != g.ImagePath))
            {
                photos.Add(new PickupDateWizardModel.PhotoChoice(g.ImagePath, string.IsNullOrWhiteSpace(g.Caption) ? g.AltText : g.Caption));
            }
        }
        AvailablePhotos = photos;

        List<DateOnly> dates = UpcomingPickups.Select(p => p.PickupDay.Date).ToList();
        Dictionary<DateOnly, int> paidCustomers = await broadcast.CountPaidCustomersAsync(dates);
        PaidRecipients = UpcomingPickups.ToDictionary(
            p => p.PickupDay.Id,
            p => Count(paidCustomers.GetValueOrDefault(p.PickupDay.Date), "customer with a paid order", "customers with paid orders"));

        StudioJson = JsonSerializer.Serialize(
            new
            {
                subscribers = SubscriberRecipients,
                suggested = SuggestForEachAudience(null),
                pickups = UpcomingPickups.ToDictionary(
                    p => p.PickupDay.Id.ToString(CultureInfo.InvariantCulture),
                    p => new
                    {
                        dateLong = p.PickupDay.Date.ToString("dddd, MMMM d, yyyy", EnglishDates),
                        window = p.PickupDay.PickupWindow ?? "Free local pickup",
                        paidCustomers = PaidRecipients[p.PickupDay.Id],
                        hasPaidCustomers = paidCustomers.ContainsKey(p.PickupDay.Date),
                        suggested = SuggestForEachAudience(p),
                        items = p.Items.Select(i => new
                        {
                            name = i.Product.Name,
                            regularCents = i.Product.PriceCents,
                            effectiveCents = i.EffectiveUnitPriceCents,
                            isOnSale = i.IsOnSale,
                            remaining = i.RemainingStock,
                            maxPerOrder = i.Item.MaxPerOrder
                        }).ToArray()
                    })
            },
            JsonSerializerOptions.Web);
    }

    private static Dictionary<string, SuggestedText> SuggestForEachAudience(PickupDaySnapshot? pickup) =>
        CampaignAudiences.All.ToDictionary(audience => audience, audience => Suggest(audience, pickup));

    /// <summary>Starting text the owner can change. The message to paid customers is left for the owner to write.</summary>
    private static SuggestedText Suggest(string audience, PickupDaySnapshot? pickup)
    {
        string? day = pickup?.PickupDay.Date.ToString("dddd, MMMM d", EnglishDates);
        if (audience == CampaignAudiences.PaidCustomers)
        {
            return new SuggestedText(
                day is null ? "About your Airbase Bakery order" : $"About your pickup on {day}",
                "An update about your order",
                string.Empty,
                "View my order");
        }

        return day is null
            ? new SuggestedText(
                "Fresh cinnamon rolls from Airbase Bakery",
                "Something warm is coming out of the oven",
                "Thank you for being part of our Airbase Bakery family! Here's what's baking next.",
                "Reserve your rolls")
            : new SuggestedText(
                $"Fresh cinnamon rolls open for pickup — {day}!",
                string.IsNullOrWhiteSpace(pickup!.PickupDay.Title) ? $"{day} Bake Is Open" : pickup.PickupDay.Title,
                $"Orders are now open for pickup on {day}! Quantities are limited for each flavor, so grab your box before they sell out.",
                "Reserve your rolls");
    }

    private static string Count(int count, string one, string many) => $"{count} {(count == 1 ? one : many)}";

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
