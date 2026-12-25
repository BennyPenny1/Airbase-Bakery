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

    public List<PromoCode> Promos { get; private set; } = [];

    /// <summary>"Expired" or "Used up" when customers can no longer use the code, otherwise null.</summary>
    public string? Finished(PromoCode promo) =>
        promo.ExpiresOn < calendar.Today ? "Expired"
        : promo.MaxUses is > 0 && promo.TimesUsed >= promo.MaxUses ? "Used up"
        : null;

    /// <summary>True after a test email, so the page keeps the wording the owner typed.</summary>
    public bool KeepEmailText { get; private set; }

    /// <summary>Already-picked customers, so a validation error doesn't clear the picker.</summary>
    public List<object> SelectedRecipients { get; private set; } = [];

    [BindProperty]
    public PromoInput Input { get; set; } = new();

    public class PromoInput
    {
        [Required(ErrorMessage = "Enter a promo code.")]
        [StringLength(40, ErrorMessage = "Code must be 40 characters or fewer.")]
        [RegularExpression(@"^[A-Za-z0-9_-]+$", ErrorMessage = "Use only letters, numbers, hyphens, or underscores.")]
        public string Code { get; set; } = string.Empty;

        [StringLength(200)]
        public string? Description { get; set; }

        [Required]
        [AllowedValues("percent", "amount", ErrorMessage = "Choose percent or dollars off.")]
        public string DiscountType { get; set; } = "percent";

        [Required(ErrorMessage = "Enter how much to take off.")]
        [Range(0.01, 10000, ErrorMessage = "Enter how much to take off, more than 0.")]
        public decimal? Value { get; set; }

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

    public async Task<IActionResult> OnPostCreateAsync(CancellationToken cancellationToken)
    {
        string normalized = (Input.Code ?? string.Empty).Trim().ToUpperInvariant();
        if (!string.IsNullOrEmpty(normalized) &&
            await db.PromoCodes.AnyAsync(x => x.Code == normalized, cancellationToken))
        {
            ModelState.AddModelError("Input.Code", $"Promo code '{normalized}' already exists.");
        }

        CheckDiscountAndExpiry();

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

        PromoCode promo = BuildPromo(normalized);
        promo.Recipients = recipientRows;

        db.PromoCodes.Add(promo);
        await db.SaveChangesAsync(cancellationToken);

        string message = $"Promo code {promo.Code} created.";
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
            TempData.Success($"Done. {promo.Code} has now reached everyone.");
        }

        return RedirectToPage();
    }

    /// <summary>Emails the owner this promo exactly as customers would see it. Nothing is saved.</summary>
    public async Task<IActionResult> OnPostSendTestAsync(CancellationToken cancellationToken)
    {
        CheckDiscountAndExpiry();
        if (ModelState.IsValid)
        {
            PromoCode promo = BuildPromo(Input.Code.Trim().ToUpperInvariant());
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
                TempData.Success($"Test sent to {inbox}. The promo code isn't created yet.");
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

    private void CheckDiscountAndExpiry()
    {
        if (Input.DiscountType == "percent" && Input.Value is { } percent &&
            (percent is < 1 or > 100 || percent != decimal.Truncate(percent)))
        {
            ModelState.AddModelError("Input.Value", "Enter a whole number from 1 to 100.");
        }

        if (Input.ExpiresOn < calendar.Today)
        {
            ModelState.AddModelError("Input.ExpiresOn", "That day has passed. Choose today or later, or leave it blank.");
        }
    }

    private PromoCode BuildPromo(string code) => new()
    {
        Code = code,
        Description = string.IsNullOrWhiteSpace(Input.Description) ? null : Input.Description.Trim(),
        PercentOff = Input.DiscountType == "percent"
            ? (int)Input.Value!.Value
            : null,
        AmountOffCents = Input.DiscountType == "amount"
            ? (int)Math.Round(Input.Value!.Value * 100m, MidpointRounding.AwayFromZero)
            : null,
        ExpiresOn = Input.ExpiresOn,
        MaxUses = Input.MaxUses,
        IsActive = true,
        IsRestrictedToRecipients = Input.RestrictToRecipients,
        CreatedAt = clock.GetUtcNow()
    };

    private (string Subject, string Body) EmailText(PromoCode promo) => (
        string.IsNullOrWhiteSpace(Input.EmailSubject)
            ? promo.IsRestrictedToRecipients ? DefaultIndividualSubject : DefaultEveryoneSubject
            : Input.EmailSubject.Trim(),
        string.IsNullOrWhiteSpace(Input.EmailBody)
            ? promo.IsRestrictedToRecipients ? DefaultIndividualBody : DefaultEveryoneBody
            : Input.EmailBody.Trim());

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
            ? $"Promo code {promo.Code} is now active."
            : $"Promo code {promo.Code} is now paused.");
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
        TempData.Success($"Promo code {promo.Code} deleted.");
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

        List<PromoCode> all = await db.PromoCodes.AsNoTracking()
            .Include(x => x.Recipients)
            .OrderByDescending(x => x.IsActive)
            .ThenByDescending(x => x.Id)
            .ToListAsync(cancellationToken);
        Promos = all.OrderBy(x => Finished(x) is not null).ToList();
    }
}
