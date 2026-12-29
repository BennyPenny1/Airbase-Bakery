using AirbaseBakery.Core.Email;
using AirbaseBakery.UI.Controllers;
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

public class PromosModel(
    StoreDbContext db,
    OrderNotifications notifications,
    PromoMailing mailing,
    ShopStatus shop,
    Promotions promotions,
    IOptions<EmailOptions> emailOptions,
    StoreCalendar calendar,
    TimeProvider clock) : PageModel
{
    public const string DefaultEveryoneSubject = "A fresh promo from Airbase Bakery — {{Discount}}!";
    public const string DefaultEveryoneBody = """
        Hi {{Name}},

        We're sharing a special offer with our Airbase Bakery community! Use code {{Code}} in your cart for {{Discount}} your next pickup order.

        Warmly,
        Carmen
        """;

    public const string DefaultIndividualSubject = "A personal thank-you from Airbase Bakery ({{Discount}})";
    public const string DefaultIndividualBody = """
        Hi {{Name}},

        I made a personal promo code just for you as a thank-you! Enter {{Code}} in your cart for {{Discount}} your order.

        Thank you for supporting Airbase Bakery,
        Carmen
        """;

    public const string OfferEveryoneBody = """
        Hi {{Name}},

        There's a new offer at Airbase Bakery: {{Discount}}! Use code {{Code}} in your cart on your next pickup order.

        Warmly,
        Carmen
        """;

    /// <summary>The choice for a first and last day of its own. Blank is any time.</summary>
    public const string OwnDates = "dates";

    public List<PromoCode> Promos { get; private set; } = [];

    /// <summary>The other main promos that are on or still to come.</summary>
    public List<PromoCode> OtherMain => Promos.Where(p => p.IsAnnounced && p.IsActive && p.Id != Edit && Finished(p) is null).OrderBy(p => p.StartsOn).ToList();

    /// <summary>False once its email went out, because nobody gets one twice.</summary>
    public bool CanEmail => Promos.FirstOrDefault(p => p.Id == Edit) is not { } promo || HasEmailLeft(promo);

    private bool HasEmailLeft(PromoCode promo) => promo.EmailSubject is null || promo.EmailOn is not null || promo.ExpiresOn < Today;

    /// <summary>The menu, for choosing the free bake and what an offer counts for.</summary>
    public List<Product> Bakes { get; private set; } = [];

    /// <summary>What each promo has done so far, by code.</summary>
    public Dictionary<string, PromoResult> Results { get; private set; } = [];

    /// <summary>Orders that kept it. One with a limit shows the count the limit goes by.</summary>
    public int Uses(PromoCode promo) => promo.MaxUses is null ? Results.GetValueOrDefault(promo.Code)?.Orders ?? 0 : promo.TimesUsed;

    /// <summary>How many people each promo was emailed to.</summary>
    public Dictionary<int, int> Emailed { get; private set; } = [];

    public sealed record PromoResult(int Orders, long GivenCents, long PaidCents);

    /// <summary>The promo being changed, or null when making a new one.</summary>
    [BindProperty(SupportsGet = true)]
    public int? Edit { get; set; }

    public DateOnly Today => calendar.Today;

    public bool HasError(params string[] fields) => fields.Any(f => ModelState.TryGetValue($"Input.{f}", out var entry) && entry.Errors.Count > 0);

    /// <summary>"Nov 27 – Dec 26", or what there is of it.</summary>
    public static string Days(PromoCode promo) => (promo.StartsOn, promo.ExpiresOn) switch
    {
        ({ } first, { } last) => $"{Format.Day(first)} – {Format.Day(last)}",
        ({ } first, null) => $"from {Format.Day(first)}",
        (null, { } last) => $"until {Format.Day(last)}",
        _ => "any time"
    };

    /// <summary>"Ended" or "Used up" when customers can no longer use the code, otherwise null.</summary>
    public string? Finished(PromoCode promo) =>
        promo.ExpiresOn < calendar.Today ? "Ended"
        : promo.MaxUses is > 0 && promo.TimesUsed >= promo.MaxUses ? "Used up"
        : null;

    /// <summary>True after a test email, so the page keeps the wording the owner typed.</summary>
    public bool KeepEmailText { get; private set; }

    /// <summary>Already-picked customers, so a validation error doesn't clear the picker.</summary>
    public List<object> SelectedRecipients { get; private set; } = [];

    [BindProperty]
    public PromoInput Input { get; set; } = new();

    public class PromoInput : OfferInput
    {
        /// <summary>The main promo, shown in the banner.</summary>
        public bool IsAnnounced { get; set; }

        [StringLength(40, ErrorMessage = "Code must be 40 characters or fewer.")]
        [RegularExpression(@"^[A-Za-z0-9_-]+$", ErrorMessage = "Use only letters, numbers, hyphens, or underscores.")]
        public string? Code { get; set; }

        public bool OncePerCustomer { get; set; }

        /// <summary>Blank for any time, or <see cref="OwnDates"/>.</summary>
        public string? When { get; set; }

        public DateOnly? StartsOn { get; set; }

        public DateOnly? ExpiresOn { get; set; }

        /// <summary>Who it is for. Empty means everyone.</summary>
        public List<string> RecipientUserIds { get; set; } = [];

        public bool SendEmail { get; set; }

        [StringLength(200)]
        public string? EmailSubject { get; set; }

        [StringLength(200)]
        public string? EmailHeadline { get; set; } = CustomerEmails.UsualPromoHeading;

        [StringLength(4000)]
        public string? EmailBody { get; set; }

        [StringLength(PhoneNoticeLimits.Title)]
        public string? PhoneTitle { get; set; }

        [StringLength(PhoneNoticeLimits.Text)]
        public string? PhoneText { get; set => field = value?.ReplaceLineEndings("\n"); } // the box counts a line break as one

        public bool AlsoPhones { get; set; } = true;
    }

    public async Task<IActionResult> OnGetAsync()
    {
        if (Edit is { } id)
        {
            if (await db.PromoCodes.AsNoTracking().Include(p => p.Recipients).SingleOrDefaultAsync(p => p.Id == id && p.RewardId == null) is not { } promo)
            {
                Edit = null;
            }
            else if (promo.Season is { } season)
            {
                return RedirectToPage("/Owner/Season", new { key = season.Key });
            }
            else
            {
                Fill(promo);
            }
        }

        await LoadAsync();
        return Page();
    }

    public async Task<IActionResult> OnGetSearchUsersAsync(string? q, CancellationToken cancellationToken)
    {
        string term = (q ?? string.Empty).Trim().ToLowerInvariant();
        var users = await db.Users.AsNoTracking()
            .Select(u => new { u.Id, Email = u.Email ?? string.Empty })
            .ToListAsync(cancellationToken);
        Dictionary<string, string> names = await db.CustomerProfiles.AsNoTracking()
            .ToDictionaryAsync(p => p.UserId, p => p.FullName, cancellationToken);

        var matches = users
            .Select(u => new
            {
                id = u.Id,
                name = names.GetValueOrDefault(u.Id) ?? string.Empty,
                email = u.Email
            })
            .Where(u => !string.IsNullOrWhiteSpace(u.email) &&
                        (string.IsNullOrEmpty(term) ||
                         u.email.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                         u.name.Contains(term, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(u => string.IsNullOrEmpty(u.name) ? u.email : u.name)
            .Take(15)
            .ToList();

        return new JsonResult(matches);
    }

    private void Fill(PromoCode promo)
    {
        Input = new PromoInput
        {
            IsAnnounced = promo.IsAnnounced,
            Code = promo.Code,
            OncePerCustomer = promo.OncePerCustomer,
            When = (promo.StartsOn ?? promo.ExpiresOn) is null ? null : OwnDates,
            StartsOn = promo.StartsOn,
            ExpiresOn = promo.ExpiresOn,
            SendEmail = promo.EmailOn is not null,
            EmailSubject = promo.EmailOn is null ? null : promo.EmailSubject,
            EmailHeadline = (promo.EmailOn is null ? null : promo.EmailHeadline) ?? CustomerEmails.UsualPromoHeading,
            EmailBody = promo.EmailOn is null ? null : promo.EmailBody,
            PhoneTitle = promo.EmailOn is null ? null : promo.PhoneTitle,
            PhoneText = promo.EmailOn is null ? null : promo.PhoneText,
            AlsoPhones = promo.EmailOn is null || promo.AlsoPhones,
            RecipientUserIds = promo.Recipients.Where(r => r.UserId is not null).Select(r => r.UserId!).ToList()
        };
        Input.Read(promo);
    }

    public async Task<IActionResult> OnPostCreateAsync(CancellationToken cancellationToken)
    {
        PromoCode? existing = Edit is null
            ? null
            : await db.PromoCodes.Include(p => p.Recipients).SingleOrDefaultAsync(p => p.Id == Edit && p.RewardId == null, cancellationToken);
        if (Edit is not null && existing is null or { Season: not null })
        {
            return NotFound();
        }

        // Orders, carts and emails know a promo by its code, so that stays the same.
        string normalized = existing?.Code ?? (Input.Code ?? string.Empty).Trim().ToUpperInvariant();
        if (existing is not null)
        {
            ModelState.Remove("Input.Code");
        }
        else if (await db.PromoCodes.AnyAsync(x => x.Code == normalized, cancellationToken))
        {
            ModelState.AddModelError("Input.Code", $"Promo code '{normalized}' already exists.");
        }

        await CheckOfferAsync(existing);
        List<string> selectedIds = (Input.RecipientUserIds ?? [])
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Distinct(StringComparer.Ordinal)
            .ToList();

        if (existing is { IsRestrictedToRecipients: true } && selectedIds.Count == 0)
        {
            ModelState.AddModelError("Input.RecipientUserIds", "This code is only for certain customers. Choose at least one, or make a new code for everyone.");
        }

        if (!ModelState.IsValid)
        {
            await LoadAsync(cancellationToken);
            return Page();
        }

        var recipientRows = new List<PromoCodeRecipient>();
        if (selectedIds.Count > 0)
        {
            var matchedUsers = await db.Users.AsNoTracking()
                .Where(u => selectedIds.Contains(u.Id) && u.Email != null)
                .Select(u => new { u.Id, Email = u.Email! })
                .ToListAsync(cancellationToken);
            Dictionary<string, string> profileNames = await db.CustomerProfiles.AsNoTracking()
                .Where(p => selectedIds.Contains(p.UserId))
                .ToDictionaryAsync(p => p.UserId, p => p.FullName, cancellationToken);

            foreach (var u in matchedUsers)
            {
                recipientRows.Add(new PromoCodeRecipient
                {
                    UserId = u.Id,
                    Email = u.Email.Trim(),
                    CustomerName = profileNames.GetValueOrDefault(u.Id)
                });
            }

            if (recipientRows.Count == 0)
            {
                ModelState.AddModelError("Input.RecipientUserIds", "None of the selected customers could be found.");
                await LoadAsync(cancellationToken);
                return Page();
            }
        }

        PromoCode promo = existing ?? new PromoCode { Code = normalized, IsActive = true, CreatedAt = clock.GetUtcNow() };
        bool hadEnded = promo.ExpiresOn < Today;
        bool canEmail = existing is null || HasEmailLeft(existing);
        await SetOfferAsync(promo);
        promo.Recipients = recipientRows;
        bool sendNow = false;
        if (canEmail)
        {
            bool wanted = Input.SendEmail && !(promo.ExpiresOn < Today);
            (promo.EmailSubject, promo.EmailBody) = wanted ? EmailText(promo) : (null, null);
            promo.EmailHeadline = wanted ? OwnHeading : null;
            promo.AlsoPhones = Input.AlsoPhones;
            (promo.PhoneTitle, promo.PhoneText) = wanted ? (Input.PhoneTitle.TrimToNull(), Input.PhoneText.TrimToNull()) : (null, null);
            // Until something can be ordered it waits for the morning one can be, like any other promo email.
            sendNow = wanted && promo.IsActive && !(promo.StartsOn > Today) && await shop.IsTakingOrdersAsync(cancellationToken);
            promo.EmailOn = !wanted || sendNow ? null : promo.StartsOn > Today ? promo.StartsOn : Today;
            if (hadEnded)
            {
                // It runs again, so everyone can hear about it again.
                promo.EmailsUnsent = 0;
                await db.PromoCodes.Where(p => p.Id == promo.Id).SelectMany(p => p.EmailDeliveries).ExecuteDeleteAsync(cancellationToken);
            }
        }

        if (existing is null)
        {
            db.PromoCodes.Add(promo);
        }

        await db.SaveChangesAsync(cancellationToken);
        string message = existing is null ? $"Promo code {promo.Code} created." : $"{promo.Code} saved.";
        if (promo.EmailOn is { } day)
        {
            message += promo.IsActive && day <= Today ? " Nothing can be ordered yet, so its email goes out once something can."
                : promo.IsActive ? $" Its email goes out the morning of {Format.MonthDay(day)}."
                : day > Today ? $" Its email goes out the morning of {Format.MonthDay(day)}, if it is turned on by then."
                : " Its email goes out once you turn it on.";
        }

        bool emailProblem = false;
        if (sendNow)
        {
            (int sent, int failed, string? error, int onPhones) = await mailing.SendAsync(promo, SearchEngineController.Origin(Request));
            message += sent > 0
                ? $" Emailed {People(sent)}" + (failed > 0 ? $" ({failed} failed)." : ".")
                : failed > 0 ? " No emails were sent."
                : onPhones == 0 ? " There was nobody to send it to." : string.Empty;
            message += onPhones > 0 ? $" {People(onPhones)} got it on their phone." : string.Empty;
            if (error is not null)
            {
                message += " " + error;
            }

            emailProblem = failed > 0 || sent + onPhones == 0;
            if (promo.IsRestrictedToRecipients)
            {
                HashSet<string> open = (await mailing.TargetsAsync(promo)).Select(t => t.Email).ToHashSet(StringComparer.OrdinalIgnoreCase);
                List<string> optedOut = promo.Recipients.Select(r => r.Email).Where(e => !open.Contains(e)).ToList();
                if (optedOut.Count > 0)
                {
                    message += $" Not emailed, because they unsubscribed: {string.Join(", ", optedOut)}. They can still use the code if you tell them.";
                }
            }
        }

        if (emailProblem)
        {
            TempData.Error(message);
        }
        else
        {
            TempData.Success(message);
        }

        return RedirectToPage(new { edit = (int?)null });
    }

    private static string People(int count) => $"{count} {(count == 1 ? "person" : "people")}";

    /// <summary>Finishes an email that ran into the sending limit.</summary>
    public async Task<IActionResult> OnPostSendRestAsync(int id)
    {
        PromoCode? promo = await db.PromoCodes.Include(p => p.Recipients).SingleOrDefaultAsync(p => p.Id == id);
        if (promo is not { EmailsUnsent: > 0, IsActive: true })
        {
            TempData.Error("There is nobody left to email, or the code is paused.");
            return RedirectToPage();
        }

        if (!await shop.IsTakingOrdersAsync())
        {
            TempData.Error("Nobody can order right now, so the code wouldn't work. Send it once you're open again.");
            return RedirectToPage();
        }

        // Only one click gets to send it. A mailing the site was in the middle of when it restarted can be picked up again.
        DateTimeOffset now = clock.GetUtcNow();
        DateTimeOffset? before = promo.EmailSendingAt;
        if (before > now.AddMinutes(-10) ||
            await db.PromoCodes.Where(p => p.Id == id && p.EmailSendingAt == before)
                .ExecuteUpdateAsync(s => s.SetProperty(p => p.EmailSendingAt, now)) == 0)
        {
            TempData.Error("This email is still going out. Give it a few minutes.");
            return RedirectToPage();
        }

        (int sent, int failed, string? error, _) = await mailing.SendAsync(promo, SearchEngineController.Origin(Request));
        if (failed > 0)
        {
            TempData.Error($"Emailed {sent} more. {failed} still to go. {error}");
        }
        else
        {
            TempData.Success($"Done. {promo.Code} has now reached everyone.");
        }

        return RedirectToPage();
    }

    /// <summary>Emails the owner this promo exactly as customers would see it. Nothing is saved.</summary>
    public async Task<IActionResult> OnPostSendTestAsync(CancellationToken cancellationToken)
    {
        await CheckOfferAsync(await db.PromoCodes.AsNoTracking().FirstOrDefaultAsync(p => p.Id == Edit, cancellationToken));
        if (ModelState.IsValid)
        {
            var promo = new PromoCode { Code = (Input.Code ?? string.Empty).Trim().ToUpperInvariant() };
            await SetOfferAsync(promo);
            promo.EmailHeadline = OwnHeading;
            (string subject, string body) = EmailText(promo);
            string inbox = emailOptions.Value.Owner is { Length: > 0 } owner ? owner : User.Identity?.Name ?? string.Empty;
            PromoEmailResult result = await notifications.SendPromoEmailAsync(
                promo,
                [new PromoEmailRecipient(inbox, "Alex", "preview")],
                "[Test] " + subject,
                body,
                SearchEngineController.Origin(Request),
                cancellationToken);
            if (result.Sent > 0)
            {
                TempData.Success($"Test sent to {inbox}. Nothing is saved yet.");
            }
            else
            {
                TempData.Error("Could not send the test email. " + result.Error);
            }
        }

        KeepEmailText = true;
        await LoadAsync(cancellationToken);
        return Page();
    }

    /// <summary>What customers will get, with what is on the page now. Nothing is saved.</summary>
    public async Task<IActionResult> OnPostPreviewAsync(CancellationToken cancellationToken)
    {
        Input.IsAnnounced = false; // whether it can be the main promo changes nothing in it
        await CheckOfferAsync(await db.PromoCodes.AsNoTracking().FirstOrDefaultAsync(p => p.Id == Edit, cancellationToken));
        if (!ModelState.IsValid)
        {
            return StatusCode(StatusCodes.Status422UnprocessableEntity); // there is no whole offer to show yet
        }

        var promo = new PromoCode { Code = (Input.Code ?? string.Empty).Trim().ToUpperInvariant() };
        await SetOfferAsync(promo);
        promo.EmailHeadline = OwnHeading;
        (promo.PhoneTitle, promo.PhoneText) = (Input.PhoneTitle.TrimToNull(), Input.PhoneText.TrimToNull());
        (string subject, string body) = EmailText(promo);
        return new JsonResult(await notifications.PreviewPromoAsync(promo, subject, body, SearchEngineController.Origin(Request), cancellationToken));
    }

    private async Task CheckOfferAsync(PromoCode? existing)
    {
        void Need(bool isMissing, string field, string message)
        {
            if (isMissing)
            {
                ModelState.AddModelError($"Input.{field}", message);
            }
        }

        Need(existing is null && string.IsNullOrWhiteSpace(Input.Code), nameof(Input.Code), "Enter a promo code.");
        await Input.CheckAsync(ModelState, "Input", db);
        if (Input.When != OwnDates)
        {
            // What was typed in the hidden boxes doesn't count.
            (Input.StartsOn, Input.ExpiresOn) = (null, null);
            ModelState.Remove("Input.StartsOn");
            ModelState.Remove("Input.ExpiresOn");
            Need(!string.IsNullOrEmpty(Input.When), nameof(Input.When), "Choose when it works from the list.");
        }

        Need(Input.ExpiresOn < calendar.Today && Input.ExpiresOn != existing?.ExpiresOn, nameof(Input.ExpiresOn), "That day has passed. Choose today or later, or leave it blank.");
        Need(Input.ExpiresOn < Input.StartsOn, nameof(Input.ExpiresOn), "The last day is before the first day.");
        Input.IsAnnounced = Input.IsAnnounced && Input.RecipientUserIds.Count == 0;
        if (Input.IsAnnounced && existing?.IsActive != false && !HasError(nameof(Input.StartsOn), nameof(Input.ExpiresOn)) &&
            await promotions.InTheWayAsync(existing?.Id ?? 0, Input.StartsOn, Input.ExpiresOn) is { } other)
        {
            ModelState.AddModelError("Input.IsAnnounced", InTheWay(other));
        }
    }

    /// <summary>Why a promo can't be the main one on its days.</summary>
    public static string InTheWay(PromoCode other) =>
        $"{other.Code} is already the main promo{(other.StartsOn is null && other.ExpiresOn is null ? ", with no last day" : $" ({Days(other)})")}. " +
        $"There can only be one at a time. Give one of them other dates, or pause {other.Code}.";

    /// <summary>Copies the form onto a promo. What belongs to another kind of offer is left empty.</summary>
    private async Task SetOfferAsync(PromoCode promo)
    {
        await Input.CopyToAsync(promo, db);
        promo.IsAnnounced = Input.IsAnnounced;
        promo.OncePerCustomer = Input.OncePerCustomer;
        promo.StartsOn = Input.StartsOn;
        promo.ExpiresOn = Input.ExpiresOn;
        promo.IsRestrictedToRecipients = Input.RecipientUserIds.Count > 0;
    }

    private string? OwnHeading => Input.EmailHeadline.TrimToNull() is { } own && own != CustomerEmails.UsualPromoHeading ? own : null;

    private (string Subject, string Body) EmailText(PromoCode promo) => (
        string.IsNullOrWhiteSpace(Input.EmailSubject)
            ? promo.IsRestrictedToRecipients ? DefaultIndividualSubject : DefaultEveryoneSubject
            : Input.EmailSubject.Trim(),
        string.IsNullOrWhiteSpace(Input.EmailBody)
            ? DefaultBody(promo)
            : Input.EmailBody.Trim());

    private static string DefaultBody(PromoCode promo) =>
        promo.Kind != PromoKinds.Percent || promo.BakeIds.Count > 0 ? OfferEveryoneBody
        : promo.IsRestrictedToRecipients ? DefaultIndividualBody : DefaultEveryoneBody;

    public async Task<IActionResult> OnPostToggleAsync(int id)
    {
        PromoCode? promo = await db.PromoCodes.SingleOrDefaultAsync(p => p.Id == id && p.RewardId == null);
        if (promo is null)
        {
            return NotFound();
        }

        if (promo is { IsActive: false, IsAnnounced: true } &&
            await promotions.InTheWayAsync(promo.Id, promo.StartsOn, promo.ExpiresOn) is { } other)
        {
            TempData.Error(InTheWay(other));
            return RedirectToPage();
        }

        promo.IsActive = !promo.IsActive;
        await db.SaveChangesAsync();
        TempData.Success(promo.IsActive
            ? $"{promo.Code} is on now." + (promo.EmailOn is null || promo.ExpiresOn < Today ? string.Empty : promo.EmailOn > Today ? $" Its email goes out the morning of {Format.MonthDay(promo.EmailOn.Value)}." : " Its email goes out after 9 AM, once customers can order.")
            : $"{promo.Code} is now paused.");
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostDeleteAsync(int id)
    {
        PromoCode? promo = await db.PromoCodes.SingleOrDefaultAsync(p => p.Id == id && p.RewardId == null);
        if (promo is null)
        {
            return NotFound();
        }

        db.PromoCodes.Remove(promo);
        await db.SaveChangesAsync();
        TempData.Success($"{promo.Code} deleted.");
        return RedirectToPage();
    }

    private async Task LoadAsync(CancellationToken cancellationToken = default)
    {
        List<string> picked = Input.RecipientUserIds ?? [];
        if (picked.Count > 0)
        {
            Dictionary<string, string> names = await db.CustomerProfiles.AsNoTracking()
                .Where(p => picked.Contains(p.UserId))
                .ToDictionaryAsync(p => p.UserId, p => p.FullName, cancellationToken);
            SelectedRecipients = (await db.Users.AsNoTracking()
                    .Where(u => picked.Contains(u.Id) && u.Email != null)
                    .Select(u => new { u.Id, u.Email })
                    .ToListAsync(cancellationToken))
                .Select(u => (object)new { id = u.Id, name = names.GetValueOrDefault(u.Id) ?? string.Empty, email = u.Email })
                .ToList();
        }

        Bakes = await db.Products.AsNoTracking().OrderBy(p => p.Name).ToListAsync(cancellationToken);
        Results = (await db.Orders.AsNoTracking().Include(o => o.Items)
                .Where(o => o.PromoCode != null && o.PaymentStatus == PaymentStatuses.Paid)
                .ToListAsync(cancellationToken))
            .GroupBy(o => o.PromoCode!)
            .ToDictionary(g => g.Key, g => new PromoResult(g.Count(), g.Sum(o => o.PromoCostCents), g.Sum(o => o.KeptCents)));

        Emailed = await db.PromoCodes.Where(p => p.RewardId == null && p.EmailDeliveries.Any())
            .ToDictionaryAsync(p => p.Id, p => p.EmailDeliveries.Count, cancellationToken);

        List<PromoCode> all = await db.PromoCodes.AsNoTracking()
            .Include(x => x.Recipients)
            .Where(x => x.RewardId == null)
            .OrderByDescending(x => x.IsActive)
            .ThenByDescending(x => x.Id)
            .ToListAsync(cancellationToken);
        Promos = all.OrderBy(x => Finished(x) is not null).ToList();
    }
}
