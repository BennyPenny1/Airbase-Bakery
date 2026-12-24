using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Images;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Services;
using AirbaseBakery.UI.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.UI.Pages.Owner;

public class EmailsModel(
    StoreDbContext db,
    PickupScheduleService schedule,
    PickupBroadcastService broadcast,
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
    public string OwnerEmail { get; private set; } = string.Empty;
    public string PickupsJson { get; private set; } = "{}";

    public class ComposeInput
    {
        public int? PickupDayId { get; set; }

        [Required(ErrorMessage = "Enter a subject line.")]
        [StringLength(200)]
        public string Subject { get; set; } = string.Empty;

        [StringLength(200)]
        public string? Headline { get; set; }

        [Required(ErrorMessage = "Write a message for your subscribers.")]
        [StringLength(5000)]
        public string MessageBody { get; set; } = string.Empty;

        [StringLength(64)]
        public string? SelectedHeroImage { get; set; }

        public IFormFile? UploadedHeroImage { get; set; }

        [StringLength(100)]
        public string CtaLabel { get; set; } = "Reserve your rolls";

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

    public async Task OnGetAsync(int? pickupDayId = null)
    {
        await LoadAsync();
        Compose.TestRecipient = OwnerEmail;

        if (pickupDayId is int pid)
        {
            PickupDaySnapshot? chosen = UpcomingPickups.FirstOrDefault(p => p.PickupDay.Id == pid);
            if (chosen is not null)
            {
                Compose.PickupDayId = chosen.PickupDay.Id;
                string dayText = chosen.PickupDay.Date.ToString("dddd, MMMM d", CultureInfo.GetCultureInfo("en-US"));
                Compose.Subject = $"Fresh cinnamon rolls open for pickup — {dayText}!";
                Compose.Headline = !string.IsNullOrWhiteSpace(chosen.PickupDay.Title)
                    ? chosen.PickupDay.Title
                    : $"{dayText} Bake Is Open";
                Compose.MessageBody = $"Orders are now open for pickup on {dayText}! Quantities are limited for each flavor, so grab your box before they sell out.";
            }
        }
        else if (string.IsNullOrWhiteSpace(Compose.Subject))
        {
            Compose.Subject = "Fresh cinnamon rolls from Airbase Bakery";
            Compose.Headline = "Something warm is coming out of the oven";
            Compose.MessageBody = "Thank you for being part of our Airbase Bakery family! Here's what's baking next.";
        }
    }

    public async Task<IActionResult> OnPostSendTestAsync()
    {
        ModelState.Clear();
        TryValidateModel(Compose, nameof(Compose));
        await LoadAsync();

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

        return RedirectToPage(new { pickupDayId = Compose.PickupDayId });
    }

    public async Task<IActionResult> OnPostSendCampaignAsync()
    {
        ModelState.Clear();
        TryValidateModel(Compose, nameof(Compose));
        await LoadAsync();

        string? uploadedHero = await TrySaveHeroUploadAsync();
        if (!ModelState.IsValid)
        {
            if (uploadedHero is not null) await images.DeleteAsync(uploadedHero);
            return Page();
        }

        var draft = BuildDraft(uploadedHero ?? Clean(Compose.SelectedHeroImage));
        string origin = $"{Request.Scheme}://{Request.Host}";
        CampaignSendResult result = await broadcast.SendCampaignAsync(draft, origin);

        if (!result.EmailConfigured)
        {
            TempData.Error("Campaign saved to history, but email sending is not configured yet (set Email:Provider in appsettings).");
        }
        else if (result.Campaign.RecipientCount == 0)
        {
            TempData.Error("No active subscribers to send to yet.");
        }
        else if (result.Campaign.FailedCount > 0)
        {
            TempData.Error($"Sent to {result.Campaign.SentCount} of {result.Campaign.RecipientCount} subscribers ({result.Campaign.FailedCount} failed). Check logs.");
        }
        else
        {
            TempData.Success($"Email sent to all {result.Campaign.SentCount} subscriber{(result.Campaign.SentCount == 1 ? "" : "s")}!");
        }

        return RedirectToPage();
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

    private EmailDraft BuildDraft(string? heroPath) => new(
        Subject: Compose.Subject.Trim(),
        Headline: Clean(Compose.Headline) ?? Compose.Subject.Trim(),
        MessageBody: Compose.MessageBody.Trim(),
        PickupDayId: Compose.PickupDayId,
        HeroImagePath: heroPath,
        CtaLabel: Clean(Compose.CtaLabel) ?? "Reserve your rolls",
        IncludeMenu: Compose.IncludeMenu,
        IncludePickupInfo: Compose.IncludePickupInfo);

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
        OwnerEmail = User.FindFirstValue(ClaimTypes.Email) ?? User.Identity?.Name ?? string.Empty;
        UpcomingPickups = await schedule.GetUpcomingPickupDaysAsync(includeUnpublished: true);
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

        var pickupMap = UpcomingPickups.ToDictionary(
            p => p.PickupDay.Id.ToString(CultureInfo.InvariantCulture),
            p => new
            {
                dateLong = p.PickupDay.Date.ToString("dddd, MMMM d, yyyy", CultureInfo.GetCultureInfo("en-US")),
                dateShort = p.PickupDay.Date.ToString("dddd, MMMM d", CultureInfo.GetCultureInfo("en-US")),
                title = p.PickupDay.Title ?? string.Empty,
                window = p.PickupDay.PickupWindow ?? "Free local pickup",
                items = p.Items.Select(i => new
                {
                    name = i.Product.Name,
                    regularCents = i.Product.PriceCents,
                    effectiveCents = i.EffectiveUnitPriceCents,
                    isOnSale = i.IsOnSale,
                    remaining = i.RemainingStock,
                    maxPerOrder = i.Item.MaxPerOrder
                }).ToArray()
            });
        PickupsJson = JsonSerializer.Serialize(pickupMap);
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
