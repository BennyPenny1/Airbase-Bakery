using AirbaseBakery.UI.Controllers;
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
    ImageUploads images,
    PhoneNotices phones) : PageModel
{
    [BindProperty]
    public ComposeInput Compose { get; set; } = new();

    [BindProperty]
    public AddSubscriberInput NewSubscriber { get; set; } = new();

    public List<PickupDaySnapshot> UpcomingPickups { get; private set; } = [];
    public List<PickupSubscriber> Subscribers { get; private set; } = [];
    public List<EmailCampaign> Campaigns { get; private set; } = [];
    public EmailPhotos Photos => EmailPhotos.Of(nameof(Compose), Compose.SelectedHeroImage, bakes);
    private List<Product> bakes = [];
    /// <summary>Everyone who signed up, by email, on their phone, or both.</summary>
    public int SignedUpCount { get; private set; }
    public int ActiveSubscriberCount => Subscribers.Count(s => s.IsSubscribed);
    public bool EmailConfigured => broadcast.IsEmailConfigured;
    /// <summary>Where tests and samples go: the bakery inbox, or the signed-in owner when none is set.</summary>
    public string OwnerEmail { get; private set; } = string.Empty;
    public string? AppIconUrl { get; private set; }
    public bool PhonesConfigured => phones.IsConfigured;

    /// <summary>How many people would see it on their phone, for the audience and date chosen now.</summary>
    public string PhonePeople { get; private set; } = string.Empty;
    public string StudioJson { get; private set; } = "{}";
    /// <summary>Leaves out accounts that never signed up. They have a row from when offers went to every account.</summary>
    private static readonly System.Linq.Expressions.Expression<Func<PickupSubscriber, bool>> OnTheList = s => s.IsSubscribed || s.UnsubscribedAt != null;

    public string SubscriberRecipients => Count(ActiveSubscriberCount, "person who signed up", "people who signed up");

    /// <summary>Who a paid-customer email would reach, by pickup day id.</summary>
    public Dictionary<int, string> PaidRecipients { get; private set; } = [];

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
        public bool AlsoPhones { get; set; } = true;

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

    /// <summary>The sample picked in the dropdown; it stays picked after sending one.</summary>
    public EmailSample ChosenSample { get; private set; } = EmailSamples.All[0];

    public Task OnGetAsync(int? pickupDayId = null, string? audience = null, string? sample = null)
    {
        ChosenSample = EmailSamples.All.FirstOrDefault(s => s.Key == sample) ?? ChosenSample;
        return StartEmailAsync(pickupDayId, audience);
    }

    private async Task StartEmailAsync(int? pickupDayId = null, string? audience = null)
    {
        Compose = new ComposeInput { PickupDayId = pickupDayId };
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

    /// <summary>The email with what is on the page now.</summary>
    public async Task<IActionResult> OnPostPreviewAsync() =>
        new JsonResult(await broadcast.PreviewAsync(BuildDraft(), SearchEngineController.Origin(Request)));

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

        await SaveHeroUploadAsync();
        if (!ModelState.IsValid)
        {
            return Page();
        }

        EmailDraft draft = BuildDraft();
        string origin = SearchEngineController.Origin(Request);
        (bool success, string message) = await broadcast.SendTestAsync(draft, recipient, origin);

        if (success)
        {
            TempData.Success(message);
        }
        else
        {
            TempData.Error(message);
        }

        return Page();
    }

    public async Task<IActionResult> OnPostSendCampaignAsync()
    {
        ModelState.Clear();
        TryValidateModel(Compose, nameof(Compose));
        await LoadAsync();
        RequirePickupForPaidCustomers();
        if (ModelState.IsValid && await broadcast.WhyNotAsync(BuildDraft()) is { } why)
        {
            ModelState.AddModelError("Compose.PickupDayId", $"It can't go out yet, because {why}.");
        }

        await SaveHeroUploadAsync();
        if (!ModelState.IsValid)
        {
            return Page();
        }

        EmailDraft draft = BuildDraft();
        string origin = SearchEngineController.Origin(Request);
        CampaignSendResult result = await broadcast.SendCampaignAsync(draft, origin);

        if (result.IsDone)
        {
            TempData.Success(result.InWords);
        }
        else
        {
            TempData.Error(result.InWords);
            if (!result.EmailConfigured || result.Campaign.RecipientCount == 0)
            {
                return Page(); // nobody got it, so what was written stays
            }
        }

        return RedirectToPage();
    }

    /// <summary>Sends an earlier email to the people it didn't reach.</summary>
    public async Task<IActionResult> OnPostSendRestAsync(int id)
    {
        CampaignSendResult? result = await broadcast.SendRestAsync(id, SearchEngineController.Origin(Request));
        if (result is null)
        {
            TempData.Error("That email can't be sent right now. It may still be going out, or its pickup date or season isn't open.");
        }
        else if (!result.EmailConfigured)
        {
            TempData.Error("Nothing was sent: email isn't set up yet. Ask whoever looks after the site to connect it.");
        }
        else if (result.Campaign.FailedCount > 0)
        {
            TempData.Error($"It has now reached {result.Campaign.SentCount} of {result.Campaign.RecipientCount}. {result.Campaign.ErrorSummary}");
        }
        else
        {
            TempData.Success($"Done. It reached all {result.Campaign.SentCount}.");
        }

        return RedirectToPage();
    }

    public bool CanSendRest(EmailCampaign campaign) => broadcast.CanSendRest(campaign);

    /// <summary>Sends the owner a sample of one customer email.</summary>
    public async Task<IActionResult> OnPostSendSampleAsync(string? key)
    {
        (bool success, string message) = await samples.SendAsync(
            key,
            OwnInbox(),
            SearchEngineController.Origin(Request),
            HttpContext.RequestAborted);
        if (success)
        {
            TempData.Success(message);
        }
        else
        {
            TempData.Error(message);
        }

        return RedirectToPage(null, null, new { sample = key }, "samples");
    }

    public async Task<IActionResult> OnPostAddSubscriberAsync()
    {
        ModelState.Clear();
        TryValidateModel(NewSubscriber, nameof(NewSubscriber));
        if (!ModelState.IsValid)
        {
            await StartEmailAsync();
            return Page();
        }

        await broadcast.SubscribeAsync(NewSubscriber.Email, userId: null, name: NewSubscriber.Name, byOwner: true);
        TempData.Success($"Added {NewSubscriber.Email.Trim()} to news and offers.");
        return RedirectToPage(null, null, null, "subscribers");
    }

    public async Task<IActionResult> OnPostRemoveSubscriberAsync(int id)
    {
        PickupSubscriber? sub = await db.PickupSubscribers.FindAsync(id);
        if (sub is not null)
        {
            // Kept as unsubscribed, so nobody can sign them up again by typing their address.
            await broadcast.StopNewsAsync(sub);
            TempData.Success($"{sub.Email} won't get any more news or offers.");
        }

        return RedirectToPage(null, null, null, "subscribers");
    }

    public async Task<IActionResult> OnGetExportSubscribersCsvAsync()
    {
        List<PickupSubscriber> subs = await db.PickupSubscribers.AsNoTracking().Where(OnTheList)
            .OrderByDescending(s => s.IsSubscribed)
            .ThenBy(s => s.Email)
            .ToListAsync();
        var sb = new StringBuilder();
        sb.AppendLine("Email,Name,Status,SubscribedAt");
        foreach (PickupSubscriber s in subs)
        {
            sb.AppendLine($"{Format.Csv(s.Email)},{Format.Csv(s.Name)},{(s.IsSubscribed ? "Subscribed" : "Unsubscribed")},{s.SubscribedAt:yyyy-MM-dd}");
        }

        return File(Encoding.UTF8.GetBytes(sb.ToString()), "text/csv; charset=utf-8", "airbase-bakery-subscribers.csv");
    }

    private string OwnInbox() => emailOptions.Value.Owner is { Length: > 0 } inbox
        ? inbox
        : User.Email() ?? string.Empty;

    private void RequirePickupForPaidCustomers()
    {
        if (Compose.Audience == CampaignAudiences.PaidCustomers &&
            UpcomingPickups.All(p => p.PickupDay.Id != Compose.PickupDayId))
        {
            ModelState.AddModelError("Compose.PickupDayId", "Choose the pickup date these customers paid for.");
        }
    }

    private EmailDraft BuildDraft() => new(
        Subject: Compose.Subject?.Trim() ?? string.Empty,
        Headline: Compose.Headline.TrimToNull() ?? Compose.Subject?.Trim() ?? string.Empty,
        MessageBody: Compose.MessageBody?.Trim() ?? string.Empty,
        PickupDayId: Compose.PickupDayId,
        HeroImagePath: Compose.SelectedHeroImage.TrimToNull(),
        CtaLabel: Compose.CtaLabel.TrimToNull(),
        IncludeMenu: Compose.IncludeMenu,
        IncludePickupInfo: Compose.IncludePickupInfo,
        Audience: Compose.Audience,
        AlsoPhones: Compose.AlsoPhones);

    /// <summary>Keeps an uploaded photo as the chosen one, so it is still there if the page comes back.</summary>
    private async Task SaveHeroUploadAsync()
    {
        if (Compose.UploadedHeroImage is not { Length: > 0 } file)
        {
            return;
        }

        try
        {
            await using Stream stream = file.OpenReadStream();
            Compose.SelectedHeroImage = await images.SaveAsync(stream, file.Length, HttpContext.RequestAborted);
        }
        catch (InvalidDataException ex)
        {
            ModelState.AddModelError("Compose.UploadedHeroImage", ex.Message);
        }
    }

    private async Task LoadAsync()
    {
        OwnerEmail = OwnInbox();
        ResolvedTheme look = await theme.GetAsync();
        AppIconUrl = look.AppIconUrl(192);
        UpcomingPickups = await schedule.GetUpcomingPickupDaysAsync(includeUnpublished: true);
        // Paid customers can still be written to after their pickup date has passed.
        if (Compose.PickupDayId is { } id &&
            UpcomingPickups.All(p => p.PickupDay.Id != id) &&
            await schedule.GetPickupDayByIdAsync(id) is { } past)
        {
            UpcomingPickups.Insert(0, past);
        }

        Subscribers = await db.PickupSubscribers.AsNoTracking().Where(OnTheList)
            .OrderByDescending(s => s.IsSubscribed)
            .ThenByDescending(s => s.Id)
            .ToListAsync();
        Campaigns = await db.EmailCampaigns.AsNoTracking().Where(c => c.Status != CampaignStatuses.Planned)
            .Include(c => c.PickupDay)
            .OrderByDescending(c => c.Id)
            .ToListAsync();

        bakes = await db.Products.AsNoTracking().Where(p => p.ImagePath != null).OrderBy(p => p.Name).ToListAsync();

        List<DateOnly> dates = UpcomingPickups.Select(p => p.PickupDay.Date).ToList();
        Dictionary<DateOnly, int> paidCustomers = await broadcast.CountPaidCustomersAsync(dates);
        PaidRecipients = UpcomingPickups.ToDictionary(
            p => p.PickupDay.Id,
            p => Count(paidCustomers.GetValueOrDefault(p.PickupDay.Date), "customer with a paid order", "customers with paid orders"));

        SignedUpCount = await phones.CountSignedUpAsync();
        int newsPhones = await phones.CountNewsAsync();
        var paidPhones = new Dictionary<int, int>();
        foreach (PickupDaySnapshot p in UpcomingPickups)
        {
            paidPhones[p.PickupDay.Id] = await phones.CountPaidCustomersAsync(p.PickupDay.Date);
        }

        PhonePeople = People(Compose.Audience != CampaignAudiences.PaidCustomers ? newsPhones
            : Compose.PickupDayId is { } day ? paidPhones.GetValueOrDefault(day) : 0);
        StudioJson = JsonSerializer.Serialize(
            new
            {
                subscribers = SubscriberRecipients,
                hasSubscribers = ActiveSubscriberCount > 0,
                phones = People(newsPhones),
                hasPhones = newsPhones > 0,
                suggested = SuggestForEachAudience(null),
                pickups = UpcomingPickups.ToDictionary(
                    p => p.PickupDay.Id.ToString(CultureInfo.InvariantCulture),
                    p => new
                    {
                        paidCustomers = PaidRecipients[p.PickupDay.Id],
                        phones = People(paidPhones[p.PickupDay.Id]),
                        hasPaidCustomers = paidCustomers.ContainsKey(p.PickupDay.Date),
                        suggested = SuggestForEachAudience(p)
                    })
            },
            JsonSerializerOptions.Web);
    }

    private static string People(int count) => count == 0 ? "nobody yet" : Count(count, "person", "people");

    private static Dictionary<string, SuggestedText> SuggestForEachAudience(PickupDaySnapshot? pickup) =>
        CampaignAudiences.All.ToDictionary(audience => audience, audience => Suggest(audience, pickup));

    /// <summary>Starting text the owner can change. The message to paid customers is left for the owner to write.</summary>
    private static SuggestedText Suggest(string audience, PickupDaySnapshot? pickup)
    {
        if (audience == CampaignAudiences.PaidCustomers)
        {
            return new SuggestedText(
                pickup is null ? "About your Airbase Bakery order" : $"About your pickup on {Format.WeekdayAndDay(pickup.PickupDay.Date)}",
                "An update about your order",
                string.Empty,
                "View my order");
        }

        return pickup is null
            ? new SuggestedText(
                "Fresh cinnamon rolls from Airbase Bakery",
                "Something warm is coming out of the oven",
                "Thank you for being part of our Airbase Bakery family! Here's what's baking next.",
                "Reserve yours")
            : new SuggestedText(
                Announcement.For(Announcement.Subject, pickup.PickupDay.Date),
                Announcement.For(Announcement.Headline, pickup.PickupDay.Date),
                Announcement.Message,
                "Reserve yours");
    }

    private static string Count(int count, string one, string many) => $"{count} {(count == 1 ? one : many)}";
}
