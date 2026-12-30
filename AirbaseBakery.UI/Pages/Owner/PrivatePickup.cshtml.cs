using System.ComponentModel.DataAnnotations;
using System.Text.RegularExpressions;
using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Services;
using AirbaseBakery.UI.Controllers;
using AirbaseBakery.UI.Infrastructure;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.UI.Pages.Owner;

/// <summary>
/// The owner makes a private pickup for someone who didn't ask. It starts where an approved request is, waiting for
/// payment, and is the same as one from then on.
/// </summary>
public partial class PrivatePickupModel(
    StoreDbContext db,
    QuoteForm form,
    StoreCalendar calendar,
    ILookupNormalizer normalizer,
    OrderNotifications notifications,
    TimeProvider clock) : PageModel
{
    /// <summary>One whose price is being changed, or that wasn't sent yet.</summary>
    [BindProperty(SupportsGet = true)]
    public int? Id { get; set; }

    /// <summary>Made with the form, so sending it twice makes one pickup. It becomes the pay link.</summary>
    [BindProperty]
    public string? Key { get; set; }

    [BindProperty]
    public QuoteOrderInput QuoteInput { get; set; } = new();

    [BindProperty]
    public InviteInput Input { get; set; } = new();

    public List<Product> AllProducts { get; private set; } = [];

    public class InviteInput
    {
        [Required(ErrorMessage = "Enter their name.")]
        [StringLength(200)]
        public string? Name { get; set; }

        [Required(ErrorMessage = "Enter their email.")]
        [EmailAddress(ErrorMessage = "That doesn't look like an email address.")]
        [StringLength(254)]
        public string? Email { get; set; }

        [StringLength(200)]
        public string? Subject { get; set; } = PrivatePickupInvite.Subject;

        [StringLength(200)]
        public string? Headline { get; set; } = PrivatePickupInvite.Headline;

        [StringLength(4000)]
        public string? Body { get; set; } = PrivatePickupInvite.Message;

        [StringLength(1000)]
        public string? Ending { get; set; } = PrivatePickupInvite.Ending;

        [StringLength(PhoneNoticeLimits.Title)]
        public string? PhoneTitle { get; set; }

        [StringLength(PhoneNoticeLimits.Text)]
        public string? PhoneText { get; set; }

        public bool AlsoPhones { get; set; } = true;
    }

    public async Task<IActionResult> OnGetAsync(CancellationToken cancellationToken)
    {
        await LoadAsync(cancellationToken);
        if (Id is null)
        {
            DateOnly pickup = calendar.Today.AddDays(7);
            QuoteInput = new QuoteOrderInput { ApprovedPickupDate = pickup, PaymentCutoffDate = form.DefaultPaymentCutoff(pickup) };
            return Page();
        }

        if (await FindAsync(cancellationToken) is not { } request)
        {
            return Waiting(); // already sent again, or deleted
        }

        QuoteInput = await form.PreviousAsync(request, AllProducts.ToDictionary(p => p.Id), cancellationToken) ?? QuoteInput;
        Input = new InviteInput
        {
            Name = request.Name,
            Email = request.Email,
            Subject = request.EmailSubject ?? PrivatePickupInvite.Subject,
            Headline = request.EmailHeadline ?? PrivatePickupInvite.Headline,
            Body = request.EmailBody ?? PrivatePickupInvite.Message,
            Ending = request.EmailEnding ?? PrivatePickupInvite.Ending,
            PhoneTitle = request.PhoneTitle,
            PhoneText = request.PhoneText,
            AlsoPhones = request.AlsoPhones
        };
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken cancellationToken)
    {
        Key = Key is not null && KeyShape().IsMatch(Key) ? Key : QuoteForm.NewToken();
        if (Id is null && await db.CustomRequests.AnyAsync(r => r.QuoteToken == Key, cancellationToken))
        {
            return Waiting(); // a second click
        }

        await form.CheckPickupAsync(QuoteInput, ModelState, cancellationToken);
        List<OrderItem> items = await form.ReadItemsAsync(QuoteInput, ModelState, cancellationToken);
        if (!ModelState.IsValid)
        {
            await LoadAsync(cancellationToken);
            return Page();
        }

        CustomRequest? request = Id is null ? new CustomRequest { CreatedAt = clock.GetUtcNow(), QuoteToken = Key } : await FindAsync(cancellationToken);
        if (request is null)
        {
            return Waiting();
        }

        await FillAsync(request, cancellationToken);
        if (Id is null)
        {
            // Saved on its own first: if anything goes wrong after this, it waits under New to be finished.
            db.CustomRequests.Add(request);
            try
            {
                await db.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException) when (db.CustomRequests.Any(r => r.QuoteToken == Key))
            {
                return Waiting(); // two clicks at once
            }
        }

        if (await form.ApproveAsync(request, QuoteInput, items, cancellationToken) is not { } order)
        {
            return Waiting();
        }

        string link = $"{SearchEngineController.Origin(Request)}{CustomRequest.PayPath(request.QuoteToken!)}";
        if (await notifications.SendCustomQuoteToCustomerAsync(request.Id, link, CancellationToken.None)) // saved, so it goes out even if she closed the page
        {
            TempData.Success($"Sent {request.Name} the private pickup, {Format.Money(order.TotalCents)}, with a link to pay.");
        }
        else
        {
            TempData.Error($"The private pickup is saved, but the email didn't send. Copy the payment link below and send it to {request.Name}.");
        }

        return RedirectToPage("/Owner/CustomRequests", null, new { tab = CustomRequestsModel.TabQuoted }, $"request-{request.Id}");
    }

    /// <summary>What they will get, with what is on the page now. Nothing is saved.</summary>
    public async Task<IActionResult> OnPostPreviewAsync(CancellationToken cancellationToken)
    {
        var unfinished = new ModelStateDictionary(); // a row that isn't filled in yet is only left out
        List<OrderItem> items = await form.ReadItemsAsync(QuoteInput, unfinished, cancellationToken);
        if (items.Count == 0 || QuoteInput.ApprovedPickupDate is null)
        {
            return StatusCode(StatusCodes.Status422UnprocessableEntity);
        }

        var request = new CustomRequest();
        await FillAsync(request, cancellationToken);
        request.Name = request.Name.Length > 0 ? request.Name : "Alex";
        QuoteForm.Fill(request, QuoteInput, items);
        Order order = QuoteForm.OrderFor(request, QuoteInput, items, clock.GetUtcNow());
        return new JsonResult(await notifications.PreviewPrivatePickupAsync(request, order, SearchEngineController.Origin(Request), cancellationToken));
    }

    private Task<CustomRequest?> FindAsync(CancellationToken cancellationToken) =>
        db.CustomRequests.FirstOrDefaultAsync(r => r.Id == Id && r.MadeByOwner && r.Status == CustomRequestStatuses.New, cancellationToken);

    private async Task FillAsync(CustomRequest request, CancellationToken cancellationToken)
    {
        string email = Input.Email?.Trim() ?? string.Empty;
        string key = normalizer.NormalizeEmail(email);
        request.MadeByOwner = true;
        request.RequestType = CustomRequestTypes.CustomDate;
        request.Name = Input.Name?.Trim() ?? string.Empty;
        request.Email = email;
        // The owner typed the address and the page told her it has an account, so it shows up there too.
        request.CustomerId = await db.Users.Where(u => u.NormalizedEmail == key).Select(u => u.Id).FirstOrDefaultAsync(cancellationToken);
        request.EmailSubject = Input.Subject.TrimToNull();
        request.EmailHeadline = Input.Headline.TrimToNull();
        request.EmailBody = Input.Body.TrimToNull();
        request.EmailEnding = Input.Ending.TrimToNull();
        request.PhoneTitle = Input.PhoneTitle.TrimToNull();
        request.PhoneText = Input.PhoneText.TrimToNull();
        request.AlsoPhones = Input.AlsoPhones;
    }

    private async Task LoadAsync(CancellationToken cancellationToken)
    {
        Key ??= QuoteForm.NewToken();
        AllProducts = await db.Products.AsNoTracking().OrderByDescending(p => p.IsAvailable).ThenBy(p => p.Name).ToListAsync(cancellationToken);
    }

    private RedirectToPageResult Waiting() => RedirectToPage("/Owner/CustomRequests", new { tab = CustomRequestsModel.TabQuoted });

    [GeneratedRegex("^[0-9a-f]{48}$")]
    private static partial Regex KeyShape();
}
