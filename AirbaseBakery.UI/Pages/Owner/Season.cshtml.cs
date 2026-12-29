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
    Promotions promotions,
    IOptions<EmailOptions> emailOptions,
    StoreCalendar calendar,
    SeasonArchive archive,
    TimeProvider clock) : PageModel
{
    public Season Season { get; private set; } = null!;

    /// <summary>Its run now, or the next one.</summary>
    public SeasonDates Dates { get; private set; }

    /// <summary>What that run would be if the owner hadn't changed it.</summary>
    public SeasonDates UsualDates { get; private set; }
    public DateOnly Today => calendar.Today;
    public bool LooksOn { get; private set; }
    public SeasonMessageState State { get; private set; }
    public List<Product> Bakes { get; private set; } = [];

    /// <summary>What a suggested code starts with, such as "CHRISTMAS".</summary>
    public string CodeStart => string.Concat(Season.Name.Where(char.IsAsciiLetterOrDigit)).ToUpperInvariant();

    /// <summary>True when its message hasn't gone out, so turning it on while the season is on emails everyone right away.</summary>
    public bool SendsOnSave { get; private set; }

    [BindProperty]
    public SeasonInput Input { get; set; } = new();

    public class SeasonInput : OfferInput
    {
        public bool LookOn { get; set; }
        public DateOnly? FirstDay { get; set; }
        public DateOnly? LastDay { get; set; }
        public bool HasDiscount { get; set; }

        [StringLength(40, ErrorMessage = "Code must be 40 characters or fewer.")]
        [RegularExpression("^[A-Za-z0-9_-]+$", ErrorMessage = "Use only letters, numbers, hyphens, or underscores.")]
        public string? Code { get; set; }

        public bool OncePerCustomer { get; set; }
        public bool MessageOn { get; set; }

        [StringLength(200)]
        public string? Subject { get; set; }

        [StringLength(200)]
        public string? Headline { get; set; }

        [StringLength(4000)]
        public string? Body { get; set; }

        [StringLength(PhoneNoticeLimits.Title)]
        public string? PhoneTitle { get; set; }

        [StringLength(PhoneNoticeLimits.Text)]
        public string? PhoneText { get; set => field = value?.ReplaceLineEndings("\n"); } // the box counts a line break as one

        public bool AlsoPhones { get; set; }
    }

    public async Task<IActionResult> OnGetAsync(string? key)
    {
        if (!await FindAsync(key))
        {
            return NotFound();
        }

        SeasonMessage message = await messages.GetAsync(Season.Key);
        Input = new SeasonInput
        {
            FirstDay = Dates.Start,
            LastDay = Dates.End,
            LookOn = !(await looks.GetSwitchesAsync()).DisabledSeasonKeys.Contains(Season.Key),
            MessageOn = message.IsOn,
            Subject = message.Subject ?? Season.Subject,
            Headline = message.Headline ?? Season.Greeting,
            Body = message.Body ?? Season.Message,
            PhoneTitle = message.PhoneTitle,
            PhoneText = message.PhoneText,
            AlsoPhones = message.AlsoPhones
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
        if (!await FindAsync(key))
        {
            return NotFound();
        }

        SeasonDates before = Dates;
        await CheckDatesAsync();
        PromoCode? promo = await CheckDiscountAsync();
        if (!ModelState.IsValid)
        {
            await LoadAsync();
            return Page();
        }

        bool wasRunning = await messages.IsRunningAsync(Season);
        if (Dates != before)
        {
            await calendar.SaveSeasonDatesAsync(Season, Dates);
            await archive.FollowAsync();
        }

        await looks.SetSeasonAsync(Season.Key, Input.LookOn);
        await SaveDiscountAsync(promo);
        await messages.SaveAsync(Season, Input.MessageOn, Words);

        string origin = SearchEngineController.Origin(Request);
        CampaignSendResult? sent = sendAnyway
            ? await messages.SendAnywayAsync(Season, origin)
            : await messages.SendIfStartedAsync(Season, wasRunning, origin);
        if (sent is null && sendAnyway && !await messages.HasReadersAsync(Words))
        {
            TempData.Error($"{Season.Name} saved, but the message wasn't sent. Nobody has signed up for news and offers{(Input.AlsoPhones ? string.Empty : " by email")} yet.");
        }
        else if (sent is null)
        {
            TempData.Success($"{Season.Name} saved.");
        }
        else if (sent.IsDone)
        {
            TempData.Success($"{Season.Name} saved. {sent.InWords}");
        }
        else
        {
            TempData.Error($"{Season.Name} saved. {sent.InWords}");
        }

        return RedirectToPage(new { key = Season.Key });
    }

    /// <summary>The message with what is on the page now, saved or not.</summary>
    public async Task<IActionResult> OnPostPreviewAsync(string? key)
    {
        if (!await FindAsync(key))
        {
            return NotFound();
        }

        await CheckDatesAsync(); // dates that can't be used yet leave the saved ones in it
        return new JsonResult(await broadcast.PreviewAsync(await DraftAsync(), SearchEngineController.Origin(Request)));
    }

    public async Task<IActionResult> OnPostSendTestAsync(string? key)
    {
        if (!await FindAsync(key))
        {
            return NotFound();
        }

        await CheckDatesAsync();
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

    private async Task<bool> FindAsync(string? key)
    {
        if (Seasons.Find(key) is not { } season)
        {
            return false;
        }

        Season = season;
        SeasonCalendar seasons = await calendar.GetSeasonsAsync();
        Dates = seasons.CurrentOrNext(season, Today);
        UsualDates = seasons.UsualFor(season, Today);
        return true;
    }

    /// <summary>Takes the typed dates, or says what is wrong with them.</summary>
    private async Task CheckDatesAsync()
    {
        var typed = new SeasonDates(Input.FirstDay ?? Dates.Start, Input.LastDay ?? Dates.End);
        if (typed == Dates)
        {
            return;
        }

        if (typed.End < typed.Start)
        {
            ModelState.AddModelError("Input.LastDay", "The last day must be on or after the first day.");
        }
        else if (Math.Abs(typed.Start.DayNumber - UsualDates.Start.DayNumber) > SeasonCalendar.MaxShift ||
                 Math.Abs(typed.End.DayNumber - UsualDates.End.DayNumber) > SeasonCalendar.MaxShift)
        {
            ModelState.AddModelError("Input.LastDay", $"Choose dates closer to {Format.DateRange(UsualDates)}.");
        }
        else if ((await calendar.GetSeasonsAsync()) is var seasons && seasons.InTheWay(Season, typed) is { } other)
        {
            ModelState.AddModelError("Input.LastDay", $"{other.Name} is on then ({Format.DateRange(seasons.CurrentOrNext(other, typed.Start))}). Change its dates first.");
        }
        else
        {
            Dates = typed;
        }
    }

    private IQueryable<PromoCode> Promos() => db.PromoCodes.Where(p => p.SeasonKey == Season.Key);

    private SeasonMessage Words => new()
    {
        Subject = Input.Subject, Headline = Input.Headline, Body = Input.Body, PhoneTitle = Input.PhoneTitle, PhoneText = Input.PhoneText,
        AlsoPhones = Input.AlsoPhones
    };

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
        return SeasonMessages.Draft(Season, Words, promo, bakes);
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

        if (await promotions.InTheWayAsync(Season.Key, Dates.Start, Dates.End) is { } other)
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
    }
}
