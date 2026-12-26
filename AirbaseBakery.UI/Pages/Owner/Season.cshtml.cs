using System.ComponentModel.DataAnnotations;
using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Options;
using AirbaseBakery.Core.Services;
using AirbaseBakery.UI.Controllers;
using AirbaseBakery.UI.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AirbaseBakery.UI.Pages.Owner;

/// <summary>One season: its look on the site, its discount and its message.</summary>
public class SeasonModel(
    StoreDbContext db,
    SeasonalTheme looks,
    SeasonMessages messages,
    PickupBroadcastService broadcast,
    PhoneNotices phones,
    SiteThemeReader theme,
    IOptions<EmailOptions> emailOptions,
    StoreCalendar calendar,
    TimeProvider clock) : PageModel
{
    public Season Season { get; private set; } = null!;

    /// <summary>Its run now, or the next one.</summary>
    public SeasonDates Dates { get; private set; }
    public bool LooksOn { get; private set; }
    public SeasonMessageState State { get; private set; }
    public List<Product> Bakes { get; private set; } = [];
    public bool PhonesConfigured => phones.IsConfigured;
    public string? AppIconUrl { get; private set; }

    /// <summary>What a suggested code starts with, such as "CHRISTMAS".</summary>
    public string CodeStart => string.Concat(Season.Name.Where(char.IsAsciiLetterOrDigit)).ToUpperInvariant();

    /// <summary>True when the season is on and its message could go out, so turning it on emails everyone right away.</summary>
    public bool SendsOnSave { get; private set; }

    [BindProperty]
    public SeasonInput Input { get; set; } = new();

    public class SeasonInput : OfferInput
    {
        public bool LookOn { get; set; }
        public bool HasDiscount { get; set; }

        [StringLength(40, ErrorMessage = "Code must be 40 characters or fewer.")]
        [RegularExpression("^[A-Za-z0-9_-]+$", ErrorMessage = "Use only letters, numbers, hyphens, or underscores.")]
        public string? Code { get; set; }

        public bool OncePerCustomer { get; set; }
        public bool MessageOn { get; set; }

        [StringLength(200)]
        public string? Subject { get; set; }

        [StringLength(4000)]
        public string? Body { get; set; }
    }

    public async Task<IActionResult> OnGetAsync(string? key)
    {
        if (!Find(key))
        {
            return NotFound();
        }

        SeasonMessage message = await messages.GetAsync(Season.Key);
        Input = new SeasonInput
        {
            LookOn = !(await looks.GetSwitchesAsync()).DisabledSeasonKeys.Contains(Season.Key),
            MessageOn = message.IsOn,
            Subject = message.Subject ?? Season.Subject,
            Body = message.Body ?? Season.Message
        };
        // Last year's discount is filled in, ready to be turned on again.
        if (await Promos().AsNoTracking().OrderByDescending(p => p.IsActive).ThenByDescending(p => p.Id).FirstOrDefaultAsync() is { } promo)
        {
            Input.Read(promo);
            Input.Code = promo.Code;
            Input.OncePerCustomer = promo.OncePerCustomer;
            Input.HasDiscount = promo.IsActive && promo.ExpiresOn >= calendar.Today;
        }

        await LoadAsync();
        return Page();
    }

    public Task<IActionResult> OnPostSaveAsync(string? key) => SaveAsync(key, sendAnyway: false);

    /// <summary>Saves, and sends the message although nothing can be ordered.</summary>
    public Task<IActionResult> OnPostSendAnywayAsync(string? key) => SaveAsync(key, sendAnyway: true);

    private async Task<IActionResult> SaveAsync(string? key, bool sendAnyway)
    {
        if (!Find(key))
        {
            return NotFound();
        }

        PromoCode? promo = await CheckDiscountAsync();
        if (!ModelState.IsValid)
        {
            await LoadAsync();
            return Page();
        }

        await looks.SetSeasonAsync(Season.Key, Input.LookOn);
        await SaveDiscountAsync(promo);
        await messages.SaveAsync(Season, Input.MessageOn, Input.Subject, Input.Body);

        string origin = SearchEngineController.Origin(Request);
        CampaignSendResult? sent = Seasons.On(calendar.Today)?.Key != Season.Key ? null
            : sendAnyway ? await messages.SendAnywayAsync(Season, origin)
            : await messages.SendDueAsync(origin, isMorning: true);
        if (sent is null)
        {
            TempData.Success($"{Season.Name} saved.");
        }
        else if (!sent.EmailConfigured)
        {
            TempData.Error($"{Season.Name} saved, but its message wasn't sent: email isn't set up yet. Ask whoever looks after the site to connect it.");
        }
        else if (sent.Campaign.FailedCount > 0)
        {
            TempData.Error($"{Season.Name} saved. Its message reached {sent.Campaign.SentCount} of {sent.Campaign.RecipientCount}. You can send it to the rest from Notifications. {sent.Campaign.ErrorSummary}");
        }
        else
        {
            TempData.Success($"{Season.Name} saved, and its message went to {Format.Count(sent.Campaign.SentCount, "customer")}.");
        }

        return RedirectToPage(new { key = Season.Key });
    }

    /// <summary>The message with what is on the page now, saved or not.</summary>
    public async Task<IActionResult> OnPostPreviewAsync(string? key)
    {
        if (!Find(key))
        {
            return NotFound();
        }

        EmailDraft draft = await DraftAsync();
        return new JsonResult(new
        {
            html = await broadcast.PreviewAsync(draft, SearchEngineController.Origin(Request)),
            phoneTitle = draft.Subject,
            phoneBody = PickupBroadcastService.PhoneText(draft)
        });
    }

    public async Task<IActionResult> OnPostSendTestAsync(string? key)
    {
        if (!Find(key))
        {
            return NotFound();
        }

        await CheckDiscountAsync();
        if (ModelState.IsValid)
        {
            string inbox = emailOptions.Value.Owner is { Length: > 0 } owner ? owner : User.Identity?.Name ?? string.Empty;
            (bool success, string message) = await broadcast.SendTestAsync(await DraftAsync(), inbox, SearchEngineController.Origin(Request));
            if (success)
            {
                TempData.Success(message + " Nothing is saved yet.");
            }
            else
            {
                TempData.Error(message);
            }
        }

        await LoadAsync();
        return Page();
    }

    private bool Find(string? key)
    {
        if (Seasons.Find(key) is not { } season)
        {
            return false;
        }

        Season = season;
        Dates = season.CurrentOrNext(calendar.Today);
        return true;
    }

    private IQueryable<PromoCode> Promos() => db.PromoCodes.Where(p => p.SeasonKey == Season.Key);

    private async Task<EmailDraft> DraftAsync()
    {
        // An unfinished discount is left out until it makes sense.
        PromoCode? promo = null;
        if (Input.HasDiscount && !string.IsNullOrWhiteSpace(Input.Code))
        {
            var check = new Microsoft.AspNetCore.Mvc.ModelBinding.ModelStateDictionary();
            await Input.CheckAsync(check, nameof(Input), db);
            if (check.IsValid)
            {
                await FillAsync(promo = new PromoCode());
            }
        }

        List<Product> bakes = promo is null || promo.BakeIds.Count == 0 ? [] : await db.Products.AsNoTracking().Where(p => promo.BakeIds.Contains(p.Id)).ToListAsync();
        return SeasonMessages.Draft(Season, Input.Subject, Input.Body, promo, bakes);
    }

    private string TypedCode => (Input.Code ?? string.Empty).Trim().ToUpperInvariant();

    /// <summary>Says what is wrong with the discount, and finds the promo to save it on, or null for a new one.</summary>
    private async Task<PromoCode?> CheckDiscountAsync()
    {
        if (!Input.HasDiscount)
        {
            ModelState.Remove("Input.Code");
            return null;
        }

        if (TypedCode.Length == 0)
        {
            ModelState.AddModelError("Input.Code", "Enter a code.");
        }

        await Input.CheckAsync(ModelState, nameof(Input), db);
        PromoCode? same = await db.PromoCodes.FirstOrDefaultAsync(p => p.Code == TypedCode);
        if (same is not null && same.SeasonKey != Season.Key)
        {
            ModelState.AddModelError("Input.Code", $"{TypedCode} is already another promo's code.");
        }

        if (await new Promotions(db, calendar).InTheWayAsync(Season.Key, Dates.Start, Dates.End) is { } other)
        {
            ModelState.AddModelError("Input.HasDiscount", PromosModel.InTheWay(other));
        }

        return same;
    }

    private async Task SaveDiscountAsync(PromoCode? promo)
    {
        // Orders and carts know a promo by its code, so another code is another promo, and the old one stops.
        foreach (PromoCode old in await Promos().Where(p => p.IsActive).ToListAsync())
        {
            old.IsActive = false;
        }

        if (Input.HasDiscount)
        {
            if (promo is null)
            {
                db.PromoCodes.Add(promo = new PromoCode { CreatedAt = clock.GetUtcNow() });
            }

            await FillAsync(promo);
        }

        await db.SaveChangesAsync();
    }

    private async Task FillAsync(PromoCode promo)
    {
        await Input.CopyToAsync(promo, db);
        promo.Code = TypedCode;
        promo.SeasonKey = Season.Key;
        promo.IsAnnounced = true;
        promo.IsActive = true;
        promo.OncePerCustomer = Input.OncePerCustomer;
        (promo.StartsOn, promo.ExpiresOn) = (Dates.Start, Dates.End);
    }

    private async Task LoadAsync()
    {
        LooksOn = (await looks.GetSwitchesAsync()).Enabled;
        State = (await messages.StatesAsync())[Season.Key];
        SendsOnSave = await messages.WouldSendAsync(Season);
        Bakes = await db.Products.AsNoTracking().OrderBy(p => p.Name).ToListAsync();
        AppIconUrl = (await theme.GetSavedAsync()).AppIconUrl(192);
    }
}
