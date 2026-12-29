using AirbaseBakery.UI.Controllers;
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

/// <summary>
/// Dedicated Custom Requests Pipeline Dashboard: review Custom Bake and Custom Pickup Date requests,
/// optionally add custom bakes to the private catalog, build fixed-price custom orders, send payment links,
/// decline requests, and track paid custom orders through completion.
/// </summary>
public class CustomRequestsModel(
    StoreDbContext db,
    OrderNotifications notifications,
    StoreCalendar calendar,
    ImageUploads images,
    CustomRequestExpiry quotes,
    QuoteForm form,
    TimeProvider clock) : PageModel
{
    public const string TabNew = "new";
    public const string TabTally = "tally";
    public const string TabQuoted = "quoted";
    public const string TabPaid = "paid";
    public const string TabClosed = "closed";

    [BindProperty(SupportsGet = true)]
    public string? Tab { get; set; }

    [BindProperty(SupportsGet = true)]
    public int? ReviewId { get; set; }

    /// <summary>The bake just made with "Add it".</summary>
    [BindProperty(SupportsGet = true)]
    public int? Added { get; set; }

    [BindProperty]
    public CatalogBakeInput CatalogInput { get; set; } = new();

    [BindProperty]
    public QuoteOrderInput QuoteInput { get; set; } = new();

    public string ActiveTab { get; private set; } = TabNew;
    public string? ActiveValidationForm { get; private set; }
    public List<CustomRequest> Requests { get; private set; } = [];
    public List<Product> AllProducts { get; private set; } = [];
    public Dictionary<int, Product> ProductsById { get; private set; } = [];

    public int NewCount { get; private set; }
    public int TallyCount { get; private set; }
    public int QuotedCount { get; private set; }
    public int PaidCount { get; private set; }
    public int ClosedCount { get; private set; }
    public BakeRequests Tally { get; private set; } = new([], []);

    public class CatalogBakeInput : NewBakeInput
    {
        public int RequestId { get; set; }
    }

    public async Task<IActionResult> OnGetAsync(CancellationToken cancellationToken)
    {
        await quotes.ExpirePastDueQuotesAsync(cancellationToken);
        await ResolveActiveTabAsync(cancellationToken);
        await LoadAsync(cancellationToken);

        CustomRequest? activeReview = ReviewId is { } rid
            ? Requests.FirstOrDefault(r => r.Id == rid && r.Status == CustomRequestStatuses.New)
            : null;
        if (activeReview is { MadeByOwner: true })
        {
            return RedirectToPage("/Owner/PrivatePickup", new { id = activeReview.Id });
        }

        if (activeReview is not null)
        {
            InitializeFormsForRequest(activeReview);
            await ReusePreviousPriceAsync(activeReview, cancellationToken);
        }

        return Page();
    }

    public async Task<IActionResult> OnPostAddToCatalogAsync(CancellationToken cancellationToken)
    {
        ModelState.Clear();
        ActiveValidationForm = "catalog";

        CustomRequest? req = await db.CustomRequests.Include(r => r.RequestedItems).FirstOrDefaultAsync(
            r => r.Id == CatalogInput.RequestId,
            cancellationToken);
        if (req is null)
        {
            return NotFound();
        }

        (Product? product, Dictionary<string, string> problems) = await CustomBakes.AddToCatalogAsync(db, req, CatalogInput, cancellationToken);
        foreach ((string box, string problem) in problems)
        {
            ModelState.AddModelError($"CatalogInput.{box}", problem);
        }

        if (product is null)
        {
            Tab = TabNew;
            ReviewId = req.Id;
            await ResolveActiveTabAsync(cancellationToken);
            await LoadAsync(cancellationToken);
            InitializeQuoteFormOnly(req);
            return Page();
        }

        TempData.Success($"Added {product.Name}. Now set the price below.");
        return RedirectToPage(null, null, new { tab = TabNew, reviewId = req.Id, added = product.Id }, $"request-{req.Id}");
    }

    public async Task<IActionResult> OnPostApproveQuoteAsync(CancellationToken cancellationToken)
    {
        ModelState.Clear();
        ActiveValidationForm = "quote";

        CustomRequest? req = await db.CustomRequests
            .FirstOrDefaultAsync(r => r.Id == QuoteInput.RequestId, cancellationToken);
        if (req is null)
        {
            return NotFound();
        }

        if (req.Status != CustomRequestStatuses.New)
        {
            return RedirectToPage(new { tab = TabForStatus(req.Status) });
        }

        await form.CheckPickupAsync(QuoteInput, ModelState, cancellationToken);
        if (QuoteInput.OwnerResponse.TrimToNull() is { Length: > 2000 })
        {
            ModelState.AddModelError("QuoteInput.OwnerResponse", "Message must be 2,000 characters or fewer.");
        }

        List<OrderItem> orderItems = await form.ReadItemsAsync(QuoteInput, ModelState, cancellationToken);

        if (!ModelState.IsValid)
        {
            Tab = TabNew;
            ReviewId = req.Id;
            await ResolveActiveTabAsync(cancellationToken);
            await LoadAsync(cancellationToken);
            CatalogInput = new CatalogBakeInput { RequestId = req.Id };
            return Page();
        }

        if (await form.ApproveAsync(req, QuoteInput, orderItems, cancellationToken) is not { } order)
        {
            return RedirectToPage(new { tab = TabQuoted });
        }

        string quoteUrl = GetQuoteUrl(req.QuoteToken!);
        bool emailed = await notifications.SendCustomQuoteToCustomerAsync(req.Id, quoteUrl, CancellationToken.None); // saved, so it goes out even if she closed the page

        TellAboutQuote(emailed, req, order);

        // To this customer's card, or the first payment link on the page would be someone else's.
        return RedirectToPage(null, null, new { tab = TabQuoted }, $"request-{req.Id}");
    }

    public async Task<IActionResult> OnPostDeclineAsync(
        int requestId,
        string? declineMessage,
        CancellationToken cancellationToken)
    {
        CustomRequest? req = await db.CustomRequests.AsNoTracking().FirstOrDefaultAsync(r => r.Id == requestId, cancellationToken);
        if (req is null)
        {
            return NotFound();
        }

        DateTimeOffset now = clock.GetUtcNow();
        string? note = QuoteForm.Clip(declineMessage.TrimToNull(), 2000);
        int declined = await db.CustomRequests
            .Where(r => r.Id == requestId && r.Status == CustomRequestStatuses.New)
            .ExecuteUpdateAsync(
                s => s.SetProperty(r => r.Status, CustomRequestStatuses.Declined)
                    .SetProperty(r => r.OwnerResponse, note)
                    .SetProperty(r => r.HandledAt, now),
                cancellationToken);
        if (declined == 0)
        {
            TempData.Error("That request was already answered.");
            return RedirectToPage(new { tab = TabForStatus(req.Status) });
        }

        bool emailed = await notifications.SendCustomDeclinedToCustomerAsync(req.Id, CancellationToken.None);
        if (emailed)
        {
            TempData.Success($"Turned down the request from {req.Name} and emailed them.");
        }
        else
        {
            TempData.Error($"Turned down, but the email didn't send. Please tell {req.Name} yourself: {req.Email}");
        }

        return RedirectToPage(new { tab = TabClosed });
    }

    /// <summary>Emails the payment link again, for when the first one didn't arrive.</summary>
    public async Task<IActionResult> OnPostResendAsync(int requestId, CancellationToken cancellationToken)
    {
        CustomRequest? req = await db.CustomRequests.Include(r => r.Order!.Items)
            .FirstOrDefaultAsync(r => r.Id == requestId && r.Status == CustomRequestStatuses.Quoted, cancellationToken);
        if (req is not { Order: { } order, QuoteToken: { } token })
        {
            return NotFound();
        }

        TellAboutQuote(await notifications.SendCustomQuoteToCustomerAsync(req.Id, GetQuoteUrl(token), CancellationToken.None), req, order);
        return RedirectToPage(new { tab = TabQuoted });
    }

    /// <summary>Takes back an unpaid price so a new one can be set.</summary>
    public async Task<IActionResult> OnPostChangePriceAsync(int requestId, CancellationToken cancellationToken)
    {
        CustomRequest? req = await db.CustomRequests.AsNoTracking().Include(r => r.Order)
            .FirstOrDefaultAsync(r => r.Id == requestId, cancellationToken);
        if (req is null)
        {
            return NotFound();
        }

        if (req.Status != CustomRequestStatuses.Quoted && !CanPriceAgain(req.Status))
        {
            return RedirectToPage(new { tab = TabForStatus(req.Status), reviewId = req.Id }); // a second click, or they just answered
        }

        if (req.Status == CustomRequestStatuses.Quoted && !await quotes.CancelUnpaidAsync(req, CustomRequestStatuses.Expired, CancellationToken.None))
        {
            TempData.Error("They're already paying, so the price can't change now.");
            return RedirectToPage(new { tab = TabQuoted });
        }

        await quotes.StartOverAsync(req.Id, CancellationToken.None); // the payment is cancelled, so this has to follow
        return req.MadeByOwner
            ? RedirectToPage("/Owner/PrivatePickup", new { id = req.Id })
            : RedirectToPage(null, null, new { tab = TabNew, reviewId = req.Id }, $"request-{req.Id}");
    }

    /// <summary>They asked for a bake that may not be in the catalog, and none was added for them yet.</summary>
    public static bool MayNeedNewBake(CustomRequest req) => req.CatalogProductId is null &&
        (req.RequestType == CustomRequestTypes.CustomBake || req.RequestedItems.Count == 0 ||
         req.Description?.Contains(CustomRequestModel.CustomBakeLine) == true);

    /// <summary>Closed without being paid, so it can start over if the customer changes their mind.</summary>
    public static bool CanPriceAgain(string status) =>
        status is CustomRequestStatuses.Expired or CustomRequestStatuses.Declined or CustomRequestStatuses.RejectedByCustomer;

    private void TellAboutQuote(bool emailed, CustomRequest req, Order order)
    {
        if (emailed)
        {
            TempData.Success($"Sent {req.Name} the price, {Format.Money(order.TotalCents)}, with a link to pay.");
        }
        else
        {
            TempData.Error($"The price is saved, but the email didn't send. Copy the payment link below and send it to {req.Name}.");
        }
    }

    public async Task<IActionResult> OnPostArchiveTallyAsync(CancellationToken cancellationToken)
    {
        DateTimeOffset now = clock.GetUtcNow();
        int count = await db.NextOrderRequests
            .Where(r => r.ArchivedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.ArchivedAt, now), cancellationToken);
        TempData.Success($"Archived {count} request{(count == 1 ? "" : "s")}.");
        return RedirectToPage(new { tab = TabTally });
    }

    /// <summary>Archives one person's bake request.</summary>
    public async Task<IActionResult> OnPostArchiveAsync(int id, CancellationToken cancellationToken)
    {
        DateTimeOffset now = clock.GetUtcNow();
        await db.NextOrderRequests
            .Where(r => r.Id == id && r.ArchivedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.ArchivedAt, now), cancellationToken);
        TempData.Success("Archived.");
        return RedirectToPage(new { tab = TabTally });
    }

    public async Task<IActionResult> OnPostDeleteAsync(int requestId, string? tab, CancellationToken cancellationToken)
    {
        CustomRequest? req = await db.CustomRequests
            .Include(r => r.Images)
            .Include(r => r.Order)
            .FirstOrDefaultAsync(r => r.Id == requestId, cancellationToken);
        if (req is null)
        {
            return NotFound();
        }

        if (req.Order is { PaymentStatus: PaymentStatuses.Paid or PaymentStatuses.Refunding })
        {
            TempData.Error("They paid for this one, so it has to stay. Refund the order first if you're cancelling it.");
            return RedirectToPage(new { tab = NormalizeTab(tab) });
        }

        List<string> imagePaths = req.Images.Select(i => i.ImagePath).ToList();
        if (req.Order is { PaymentStatus: PaymentStatuses.Pending } && !await quotes.CancelUnpaidAsync(req, CustomRequestStatuses.Expired, CancellationToken.None))
        {
            TempData.Error("A payment for this request is already going through, so it can't be deleted yet.");
            return RedirectToPage(new { tab = NormalizeTab(tab) });
        }

        db.CustomRequests.Remove(req);
        await db.SaveChangesAsync(CancellationToken.None);

        foreach (string path in imagePaths)
        {
            await images.DeleteAsync(path);
        }

        TempData.Success($"Deleted the request from {req.Name}.");
        return RedirectToPage(new { tab = NormalizeTab(tab) });
    }

    public string GetQuoteUrl(string token)
    {
        return $"{SearchEngineController.Origin(Request)}/CustomOrder/{Uri.EscapeDataString(token)}";
    }

    public static string StatusLabel(string status) => status switch
    {
        CustomRequestStatuses.New => "New",
        CustomRequestStatuses.Quoted => "Waiting for payment",
        CustomRequestStatuses.Paid => "Paid",
        CustomRequestStatuses.Completed => "Finished",
        CustomRequestStatuses.Declined => "You said no",
        CustomRequestStatuses.RejectedByCustomer => "They said no",
        CustomRequestStatuses.Refunded => "Refunded",
        CustomRequestStatuses.Expired => "Not paid in time",
        _ => status
    };

    private async Task ResolveActiveTabAsync(CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(Tab))
        {
            ActiveTab = NormalizeTab(Tab);
            return;
        }

        if (ReviewId is { } rid)
        {
            string? reqStatus = await db.CustomRequests.AsNoTracking()
                .Where(r => r.Id == rid)
                .Select(r => r.Status)
                .FirstOrDefaultAsync(cancellationToken);
            if (!string.IsNullOrWhiteSpace(reqStatus))
            {
                ActiveTab = TabForStatus(reqStatus);
                return;
            }
        }

        ActiveTab = TabNew;
    }

    private async Task LoadAsync(CancellationToken cancellationToken)
    {
        var counts = await db.CustomRequests.AsNoTracking()
            .GroupBy(r => r.Status)
            .Select(g => new { Status = g.Key, Count = g.Count() })
            .ToListAsync(cancellationToken);

        NewCount = counts.Where(c => c.Status == CustomRequestStatuses.New).Sum(c => c.Count);
        TallyCount = await db.NextOrderRequests.AsNoTracking().CountAsync(r => r.ArchivedAt == null, cancellationToken);
        QuotedCount = counts.Where(c => c.Status == CustomRequestStatuses.Quoted).Sum(c => c.Count);
        PaidCount = counts.Where(c => c.Status == CustomRequestStatuses.Paid).Sum(c => c.Count);
        ClosedCount = counts.Where(c =>
            c.Status is CustomRequestStatuses.Completed or CustomRequestStatuses.Declined or CustomRequestStatuses.RejectedByCustomer or CustomRequestStatuses.Expired or CustomRequestStatuses.Refunded)
            .Sum(c => c.Count);

        if (ActiveTab == TabTally)
        {
            Tally = await BakeRequests.AllAsync(db, cancellationToken);
        }

        IQueryable<CustomRequest> query = db.CustomRequests.AsNoTracking()
            .Include(r => r.Images)
            .Include(r => r.RequestedItems)
            .ThenInclude(i => i.Product)
            .Include(r => r.Order)
            .ThenInclude(o => o!.Items);

        query = ActiveTab switch
        {
            TabQuoted => query.Where(r => r.Status == CustomRequestStatuses.Quoted).OrderByDescending(r => r.Id),
            TabPaid => query.Where(r => r.Status == CustomRequestStatuses.Paid).OrderBy(r => r.ApprovedPickupDate).ThenBy(r => r.Id),
            TabClosed => query.Where(r =>
                    r.Status == CustomRequestStatuses.Completed ||
                    r.Status == CustomRequestStatuses.Declined ||
                    r.Status == CustomRequestStatuses.RejectedByCustomer ||
                    r.Status == CustomRequestStatuses.Refunded ||
                    r.Status == CustomRequestStatuses.Expired)
                .OrderByDescending(r => r.Id),
            _ => query.Where(r => r.Status == CustomRequestStatuses.New).OrderBy(r => r.Id)
        };

        Requests = await query.Take(200).ToListAsync(cancellationToken);

        AllProducts = await db.Products.AsNoTracking()
            .OrderByDescending(p => p.IsAvailable)
            .ThenBy(p => p.Name)
            .ToListAsync(cancellationToken);
        ProductsById = AllProducts.ToDictionary(p => p.Id);
    }

    private void InitializeFormsForRequest(CustomRequest req)
    {
        CatalogInput = new CatalogBakeInput
        {
            RequestId = req.Id
        };
        InitializeQuoteFormOnly(req);
    }

    private void InitializeQuoteFormOnly(CustomRequest req)
    {
        DateOnly pickup = req.ApproximateDate ?? calendar.Today.AddDays(7);

        QuoteInput = new QuoteOrderInput
        {
            RequestId = req.Id,
            ApprovedPickupDate = pickup,
            PaymentCutoffDate = req.PaymentCutoffDate ?? form.DefaultPaymentCutoff(pickup),
            StartTime = "10:00",
            EndTime = "12:00",
            Lines = []
        };

        if (req.RequestedItems.Count > 0)
        {
            foreach (CustomRequestItem ri in req.RequestedItems.Take(QuoteForm.MaxLines))
            {
                if (ProductsById.TryGetValue(ri.ProductId, out Product? prod))
                {
                    QuoteInput.Lines.Add(new QuoteLineInput
                    {
                        ProductId = prod.Id,
                        Quantity = Math.Max(1, ri.Quantity),
                        UnitPrice = prod.PriceCents / 100m
                    });
                }
            }
        }

        AddLinkedBake(req);
    }

    /// <summary>After "Change the price", the form starts from what was sent before. Otherwise from the day's own hours.</summary>
    private async Task ReusePreviousPriceAsync(CustomRequest req, CancellationToken cancellationToken)
    {
        QuoteOrderInput? previous = await form.PreviousAsync(req, ProductsById, cancellationToken);
        if (previous is null)
        {
            // On one of the bakery's own dates, start from that day's hours.
            string? hours = await db.PickupDays.Where(d => d.Date == QuoteInput.ApprovedPickupDate).Select(d => d.PickupWindow).FirstOrDefaultAsync(cancellationToken);
            if (hours is not null)
            {
                (QuoteInput.StartTime, QuoteInput.EndTime) = PickupHours.Parse(hours);
            }

            return;
        }

        QuoteInput = previous;
        // An older one may have been left out of that price on purpose.
        if (req.CatalogProductId == Added)
        {
            AddLinkedBake(req);
        }

    }

    /// <summary>A bake made for this request joins whatever else is on the form.</summary>
    private void AddLinkedBake(CustomRequest req)
    {
        if (req.CatalogProductId is { } id && QuoteInput.Lines.Count < QuoteForm.MaxLines && QuoteInput.Lines.All(l => l.ProductId != id) &&
            ProductsById.TryGetValue(id, out Product? linked))
        {
            QuoteInput.Lines.Add(new QuoteLineInput { ProductId = linked.Id, Quantity = 1, UnitPrice = linked.PriceCents / 100m });
        }
    }

    private static string NormalizeTab(string? tab) => tab?.ToLowerInvariant() switch
    {
        TabTally => TabTally,
        TabQuoted => TabQuoted,
        TabPaid => TabPaid,
        TabClosed => TabClosed,
        _ => TabNew
    };

    private static string TabForStatus(string status) => status switch
    {
        CustomRequestStatuses.Quoted => TabQuoted,
        CustomRequestStatuses.Paid => TabPaid,
        CustomRequestStatuses.Completed or CustomRequestStatuses.Declined or CustomRequestStatuses.RejectedByCustomer or CustomRequestStatuses.Expired or CustomRequestStatuses.Refunded => TabClosed,
        _ => TabNew
    };
}
