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
    PickupBroadcastService broadcast,
    IOptions<EmailOptions> emailOptions,
    StoreCalendar calendar,
    TimeProvider clock) : PageModel
{
    public const string DefaultEveryoneSubject = "A fresh promo from Airbase Bakery — {{Discount}}!";
    public const string DefaultEveryoneBody = """
        Hi {{Name}},

        We're sharing a special offer with our Airbase Bakery community! Use code {{Code}} at checkout for {{Discount}} your next pickup order.

        Warmly,
        Carmen
        """;

    public const string DefaultIndividualSubject = "A personal thank-you from Airbase Bakery ({{Discount}})";
    public const string DefaultIndividualBody = """
        Hi {{Name}},

        I made a personal promo code just for you as a thank-you! Enter {{Code}} at checkout for {{Discount}} your order.

        Thank you for supporting Airbase Bakery,
        Carmen
        """;

    public const string OfferEveryoneBody = """
        Hi {{Name}},

        There's a new offer at Airbase Bakery: {{Discount}}! Use code {{Code}} at checkout on your next pickup order.

        Warmly,
        Carmen
        """;

    public const string AutomaticBody = """
        Hi {{Name}},

        There's a new offer at Airbase Bakery: {{Discount}}! You don't need a code. It comes off in your cart by itself.

        Warmly,
        Carmen
        """;

    public List<PromoCode> Promos { get; private set; } = [];

    /// <summary>The menu, for choosing the free bake and what an offer counts for.</summary>
    public List<Product> Bakes { get; private set; } = [];

    /// <summary>What each promo has done so far, by code.</summary>
    public Dictionary<string, PromoResult> Results { get; private set; } = [];

    public sealed record PromoResult(int Orders, long GivenCents, long PaidCents);

    /// <summary>The promo being changed, or null when making a new one.</summary>
    [BindProperty(SupportsGet = true)]
    public int? Edit { get; set; }

    public DateOnly Today => calendar.Today;

    public bool HasLimits => Input is { StartsOn: not null } or { ExpiresOn: not null } or { Minimum: not null } or { MaxUses: not null } or { OncePerCustomer: true } or { Description: not null };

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
        /// <summary>Customers type the code, or the offer comes off by itself.</summary>
        public bool IsAutomatic { get; set; }

        [StringLength(40, ErrorMessage = "Code must be 40 characters or fewer.")]
        [RegularExpression(@"^[A-Za-z0-9_-]+$", ErrorMessage = "Use only letters, numbers, hyphens, or underscores.")]
        public string? Code { get; set; }

        [StringLength(200)]
        public string? Description { get; set; }

        [Required]
        public bool OncePerCustomer { get; set; }

        public DateOnly? StartsOn { get; set; }

        public DateOnly? ExpiresOn { get; set; }

        [Range(1, 100000, ErrorMessage = "Enter 1 or more, or leave it blank for no limit.")]
        public int? MaxUses { get; set; }

        public bool RestrictToRecipients { get; set; }

        public List<string> RecipientUserIds { get; set; } = [];

        public bool SendEmail { get; set; }

        [StringLength(200)]
        public string? EmailSubject { get; set; }

        [StringLength(4000)]
        public string? EmailBody { get; set; }
    }

    public async Task OnGetAsync()
    {
        Input.EmailSubject ??= DefaultEveryoneSubject;
        Input.EmailBody ??= DefaultEveryoneBody;
        if (Edit is { } id)
        {
            if (await db.PromoCodes.AsNoTracking().Include(p => p.Recipients).SingleOrDefaultAsync(p => p.Id == id) is not { } promo)
            {
                Edit = null;
            }
            else
            {
                Fill(promo);
            }
        }

        await LoadAsync();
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
            IsAutomatic = promo.IsAutomatic,
            Code = promo.Code,
            OncePerCustomer = promo.OncePerCustomer,
            StartsOn = promo.StartsOn,
            ExpiresOn = promo.ExpiresOn,
            MaxUses = promo.MaxUses,
            Description = promo.Description,
            RestrictToRecipients = promo.IsRestrictedToRecipients,
            RecipientUserIds = promo.Recipients.Where(r => r.UserId is not null).Select(r => r.UserId!).ToList()
        };
        Input.Read(promo);
    }

    public async Task<IActionResult> OnPostCreateAsync(CancellationToken cancellationToken)
    {
        PromoCode? existing = Edit is null
            ? null
            : await db.PromoCodes.Include(p => p.Recipients).SingleOrDefaultAsync(p => p.Id == Edit, cancellationToken);
        if (Edit is not null && existing is null)
        {
            return NotFound();
        }

        // Orders, carts and emails know a promo by its code, so that stays the same.
        string normalized = existing?.Code ??
                            (Input.IsAutomatic ? $"AUTO-{Guid.NewGuid():N}"[..13].ToUpperInvariant() : (Input.Code ?? string.Empty).Trim().ToUpperInvariant());
        if (existing is not null)
        {
            ModelState.Remove("Input.Code");
        }
        else if (await db.PromoCodes.AnyAsync(x => x.Code == normalized, cancellationToken))
        {
            ModelState.AddModelError("Input.Code", $"Promo code '{normalized}' already exists.");
        }

        Input.IsAutomatic = existing?.IsAutomatic ?? Input.IsAutomatic;
        await CheckOfferAsync(existing);

        List<string> selectedIds = (Input.RecipientUserIds ?? [])
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Distinct(StringComparer.Ordinal)
            .ToList();

        if (Input.RestrictToRecipients && selectedIds.Count == 0)
        {
            ModelState.AddModelError("Input.RecipientUserIds", "Choose at least one customer, or let anyone use it.");
        }

        if (!ModelState.IsValid)
        {
            await LoadAsync(cancellationToken);
            return Page();
        }

        var recipientRows = new List<PromoCodeRecipient>();
        if (Input.RestrictToRecipients)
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
        await SetOfferAsync(promo);
        promo.Recipients = recipientRows;
        if (existing is not null)
        {
            await db.SaveChangesAsync(cancellationToken);
            TempData.Success($"{Name(promo)} saved.");
            return RedirectToPage(new { edit = (int?)null });
        }

        db.PromoCodes.Add(promo);
        await db.SaveChangesAsync(cancellationToken);

        string message = promo.IsAutomatic ? $"{promo.DisplayName} is on." : $"Promo code {promo.Code} created.";
        bool emailProblem = false;
        if (Input.SendEmail)
        {
            (promo.EmailSubject, promo.EmailBody) = EmailText(promo);
            (int sent, int failed, string? error, bool anyone) = await EmailAsync(promo);
            message += sent > 0
                ? $" Emailed {sent} recipient{(sent == 1 ? "" : "s")}" + (failed > 0 ? $" ({failed} failed)." : ".")
                : !anyone
                    ? " There was nobody to email."
                    : " No emails were sent.";
            if (error is not null)
            {
                message += " " + error;
            }

            emailProblem = sent == 0 || failed > 0;
            if (promo.IsRestrictedToRecipients)
            {
                HashSet<string> open = (await TargetsAsync(promo)).Select(t => t.Email).ToHashSet(StringComparer.OrdinalIgnoreCase);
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

        return RedirectToPage();
    }

    /// <summary>
    /// Emails the code to everyone it is for and hasn't reached yet, and remembers who got it after each batch. Leaving
    /// the page doesn't stop it halfway.
    /// </summary>
    private async Task<(int Sent, int Failed, string? Error, bool Anyone)> EmailAsync(PromoCode promo)
    {
        HashSet<string> reached = (await db.PromoCodes.Where(p => p.Id == promo.Id).SelectMany(p => p.EmailDeliveries).Select(d => d.Email).ToListAsync())
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        List<PromoEmailRecipient> waiting = (await TargetsAsync(promo)).Where(t => !reached.Contains(t.Email)).ToList();
        int sent = 0;
        string? error = null;
        promo.EmailsUnsent = waiting.Count;
        foreach (PromoEmailRecipient[] batch in waiting.Chunk(ResendEmailDelivery.MaxBatchSize))
        {
            promo.EmailSendingAt = clock.GetUtcNow();
            await db.SaveChangesAsync(CancellationToken.None);
            PromoEmailResult result = await notifications.SendPromoEmailAsync(
                promo, batch, promo.EmailSubject!, promo.EmailBody!, SearchEngineController.Origin(Request), CancellationToken.None);
            sent += result.Sent;
            error ??= result.Error;
            promo.EmailDeliveries.AddRange(result.Reached.Select(e => new PromoEmailDelivery { Email = e }));
            promo.EmailsUnsent = waiting.Count - sent;
            await db.SaveChangesAsync(CancellationToken.None);
            if (result.Sent == 0)
            {
                break; // The limit is used up or the service is down, so the next batch would fail too.
            }
        }

        promo.EmailSendingAt = null;
        await db.SaveChangesAsync(CancellationToken.None);
        return (sent, waiting.Count - sent, error, waiting.Count > 0);
    }

    /// <summary>Everyone a code's email is for: the chosen customers, or all accounts and sign-ups except people who unsubscribed.</summary>
    private async Task<List<PromoEmailRecipient>> TargetsAsync(PromoCode promo)
    {
        List<PromoEmailRecipient> targets;
        // Anyone who unsubscribed stays unsubscribed, even if they have an account or were picked for this code.
        Dictionary<string, PickupSubscriber> subsByEmail;
        if (promo.IsRestrictedToRecipients)
        {
            subsByEmail = await SubscribersByEmailAsync();
            targets = promo.Recipients
                .Select(r => new PromoEmailRecipient(r.Email, r.CustomerName, subsByEmail.GetValueOrDefault(r.Email)?.UnsubscribeToken))
                .ToList();
        }
        else
        {
            await broadcast.AddMissingAccountsAsync(CancellationToken.None);
            Dictionary<string, string> namesByUserId = await db.CustomerProfiles.AsNoTracking()
                .ToDictionaryAsync(p => p.UserId, p => p.FullName, CancellationToken.None);
            var userList = await db.Users.AsNoTracking()
                .Where(u => u.Email != null)
                .Select(u => new { u.Id, Email = u.Email! })
                .ToListAsync(CancellationToken.None);
            subsByEmail = await SubscribersByEmailAsync();
            targets = userList
                .Select(u => new PromoEmailRecipient(
                    u.Email,
                    namesByUserId.GetValueOrDefault(u.Id),
                    subsByEmail.GetValueOrDefault(u.Email)?.UnsubscribeToken))
                .Concat(subsByEmail.Values.Select(s => new PromoEmailRecipient(s.Email, s.Name, s.UnsubscribeToken)))
                .DistinctBy(x => x.Email, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        return targets.Where(x => subsByEmail.GetValueOrDefault(x.Email)?.UnsubscribedAt is null).ToList();
    }

    private async Task<Dictionary<string, PickupSubscriber>> SubscribersByEmailAsync() =>
        (await db.PickupSubscribers.AsNoTracking().ToListAsync(CancellationToken.None))
        .DistinctBy(s => s.Email, StringComparer.OrdinalIgnoreCase)
        .ToDictionary(s => s.Email, StringComparer.OrdinalIgnoreCase);

    /// <summary>Finishes an email that ran into the sending limit.</summary>
    public async Task<IActionResult> OnPostSendRestAsync(int id)
    {
        PromoCode? promo = await db.PromoCodes.Include(p => p.Recipients).SingleOrDefaultAsync(p => p.Id == id);
        if (promo is not { EmailsUnsent: > 0, IsActive: true })
        {
            TempData.Error("There is nobody left to email, or the code is paused.");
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

        (int sent, int failed, string? error, _) = await EmailAsync(promo);
        if (failed > 0)
        {
            TempData.Error($"Emailed {sent} more. {failed} still to go. {error}");
        }
        else
        {
            TempData.Success($"Done. {Name(promo)} has now reached everyone.");
        }

        return RedirectToPage();
    }

    /// <summary>Emails the owner this promo exactly as customers would see it. Nothing is saved.</summary>
    public async Task<IActionResult> OnPostSendTestAsync(CancellationToken cancellationToken)
    {
        await CheckOfferAsync(null);
        if (ModelState.IsValid)
        {
            var promo = new PromoCode { Code = (Input.Code ?? string.Empty).Trim().ToUpperInvariant() };
            await SetOfferAsync(promo);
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
                TempData.Success($"Test sent to {inbox}. The promo isn't created yet.");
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

    /// <summary>What the owner knows it by.</summary>
    public static string Name(PromoCode promo) => promo.IsAutomatic ? promo.DisplayName : promo.Code;

    private async Task CheckOfferAsync(PromoCode? existing)
    {
        void Need(bool isMissing, string field, string message)
        {
            if (isMissing)
            {
                ModelState.AddModelError($"Input.{field}", message);
            }
        }

        Need(existing is null && !Input.IsAutomatic && string.IsNullOrWhiteSpace(Input.Code), nameof(Input.Code), "Enter a promo code.");
        await Input.CheckAsync(ModelState, "Input", db);
        Need(Input.ExpiresOn < calendar.Today && Input.ExpiresOn != existing?.ExpiresOn, nameof(Input.ExpiresOn), "That day has passed. Choose today or later, or leave it blank.");
        Need(Input.ExpiresOn < Input.StartsOn, nameof(Input.ExpiresOn), "The last day is before the first day.");
    }

    /// <summary>Copies the form onto a promo. What belongs to another kind of offer is left empty.</summary>
    private async Task SetOfferAsync(PromoCode promo)
    {
        await Input.CopyToAsync(promo, db);
        promo.Description = Input.Description.TrimToNull();
        promo.IsAutomatic = promo.Id == 0 ? Input.IsAutomatic : promo.IsAutomatic;
        promo.OncePerCustomer = Input.OncePerCustomer;
        promo.StartsOn = Input.StartsOn;
        promo.ExpiresOn = Input.ExpiresOn;
        promo.MaxUses = Input.MaxUses;
        promo.IsRestrictedToRecipients = Input.RestrictToRecipients;
    }

    private (string Subject, string Body) EmailText(PromoCode promo) => (
        string.IsNullOrWhiteSpace(Input.EmailSubject)
            ? promo.IsRestrictedToRecipients ? DefaultIndividualSubject : DefaultEveryoneSubject
            : Input.EmailSubject.Trim(),
        string.IsNullOrWhiteSpace(Input.EmailBody)
            ? DefaultBody(promo)
            : Input.EmailBody.Trim());

    private static string DefaultBody(PromoCode promo) =>
        promo.IsAutomatic ? AutomaticBody
        : promo.Kind is PromoKinds.BuyGet or PromoKinds.Gift or PromoKinds.FreeBake ? OfferEveryoneBody
        : promo.IsRestrictedToRecipients ? DefaultIndividualBody : DefaultEveryoneBody;

    public async Task<IActionResult> OnPostToggleAsync(int id)
    {
        PromoCode? promo = await db.PromoCodes.FindAsync(id);
        if (promo is null)
        {
            return NotFound();
        }

        promo.IsActive = !promo.IsActive;
        await db.SaveChangesAsync();
        TempData.Success(promo.IsActive
            ? $"{Name(promo)} is now active."
            : $"{Name(promo)} is now paused.");
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostDeleteAsync(int id)
    {
        PromoCode? promo = await db.PromoCodes.FindAsync(id);
        if (promo is null)
        {
            return NotFound();
        }

        db.PromoCodes.Remove(promo);
        await db.SaveChangesAsync();
        TempData.Success($"{Name(promo)} deleted.");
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

        List<PromoCode> all = await db.PromoCodes.AsNoTracking()
            .Include(x => x.Recipients)
            .Where(x => x.RewardId == null)
            .OrderByDescending(x => x.IsActive)
            .ThenByDescending(x => x.Id)
            .ToListAsync(cancellationToken);
        Promos = all.OrderBy(x => Finished(x) is not null).ToList();
    }
}
