using AirbaseBakery.UI.Controllers;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Security.Cryptography;
using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Images;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Options;
using AirbaseBakery.Core.Services;
using AirbaseBakery.UI.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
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
    StripePaymentIntents stripe,
    TimeProvider clock) : PageModel
{
    public const string TabNew = "new";
    public const string TabTally = "tally";
    public const string TabQuoted = "quoted";
    public const string TabPaid = "paid";
    public const string TabClosed = "closed";
    public const int MaxQuoteRows = 5;
    public const int MaxQuoteLines = 50;

    /// <summary>Always leaves spare rows, however many flavors the customer asked for.</summary>
    public int QuoteRowCount => Math.Max(MaxQuoteRows, QuoteInput.Lines.Count(l => l.ProductId.HasValue || !string.IsNullOrWhiteSpace(l.NotABake)) + 2);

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
    public List<NextOrderRequest> TallyRequests { get; private set; } = [];
    public List<(string ProductName, int TotalRolls, int RequesterCount)> TallySummary { get; private set; } = [];

    public class CatalogBakeInput
    {
        public int RequestId { get; set; }
        public string Name { get; set; } = string.Empty;
        public decimal? StandardPrice { get; set; }
        public decimal? BakeCost { get; set; }
        public string? Description { get; set; }
    }

    public class QuoteOrderInput
    {
        public int RequestId { get; set; }
        public DateOnly? ApprovedPickupDate { get; set; }
        public string? StartTime { get; set; } = "10:00";
        public string? EndTime { get; set; } = "12:00";
        public string? ApprovedPickupWindow { get; set; }

        [StringLength(200)]
        public string? Location { get; set; }

        [StringLength(1000)]
        public string? Instructions { get; set; }
        public string? OwnerResponse { get; set; }
        public decimal? ServiceFee { get; set; }
        public DateOnly? PaymentCutoffDate { get; set; }
        public List<QuoteLineInput> Lines { get; set; } = [];
    }

    public class QuoteLineInput
    {
        public int? ProductId { get; set; }

        /// <summary>What it is, when it's a one-time item that isn't a bake. A bake always comes from the catalog.</summary>
        public string? NotABake { get; set; }
        public int? Quantity { get; set; }
        public decimal? UnitPrice { get; set; }
    }

    public async Task OnGetAsync(CancellationToken cancellationToken)
    {
        await CustomRequestExpiry.ExpirePastDueQuotesAsync(db, calendar, stripe, notifications, clock, cancellationToken);
        await ResolveActiveTabAsync(cancellationToken);
        await LoadAsync(cancellationToken);

        CustomRequest? activeReview = ReviewId is { } rid
            ? Requests.FirstOrDefault(r => r.Id == rid && r.Status == CustomRequestStatuses.New)
            : null;
        if (activeReview is not null)
        {
            InitializeFormsForRequest(activeReview);
            await ReusePreviousPriceAsync(activeReview, cancellationToken);
        }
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

        string name = (CatalogInput.Name ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            ModelState.AddModelError("CatalogInput.Name", "Enter a name for the custom bake.");
        }
        else if (name.Length > 200)
        {
            ModelState.AddModelError("CatalogInput.Name", "Bake name must be 200 characters or fewer.");
        }
        else if (name.ToLower() is var lowered && await db.Products.AnyAsync(p => p.Name.ToLower() == lowered, cancellationToken))
        {
            ModelState.AddModelError("CatalogInput.Name", $"{name} is already in your catalog. Choose it in the price below, or use a different name.");
        }

        if (CatalogInput.StandardPrice is null or < 0.50m or > 100000m)
        {
            ModelState.AddModelError("CatalogInput.StandardPrice", "Enter a standard price between $0.50 and $100,000.");
        }

        if (CatalogInput.BakeCost is < 0m or > 100000m)
        {
            ModelState.AddModelError("CatalogInput.BakeCost", "Enter a bake cost between $0 and $100,000, or leave blank.");
        }

        string description = (CatalogInput.Description ?? string.Empty).Trim();
        if (description.Length > 4000)
        {
            ModelState.AddModelError("CatalogInput.Description", "Description must be 4,000 characters or fewer.");
        }

        if (!ModelState.IsValid)
        {
            Tab = TabNew;
            ReviewId = req.Id;
            await ResolveActiveTabAsync(cancellationToken);
            await LoadAsync(cancellationToken);
            InitializeQuoteFormOnly(req);
            return Page();
        }

        var product = new Product
        {
            Name = name,
            Description = description,
            PriceCents = (int)Math.Round(CatalogInput.StandardPrice!.Value * 100m, MidpointRounding.AwayFromZero),
            UnitCostCents = CatalogInput.BakeCost is { } cost
                ? (int)Math.Round(cost * 100m, MidpointRounding.AwayFromZero)
                : null,
            CostFromRecipe = CatalogInput.BakeCost is null,
            MinimumQuantity = 1,
            IsAvailable = false,
            IsFavorite = false
        };

        db.Products.Add(product);
        await db.SaveChangesAsync(cancellationToken);

        req.CatalogProductId = product.Id;
        await db.SaveChangesAsync(cancellationToken);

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

        if (QuoteInput.ApprovedPickupDate is null)
        {
            ModelState.AddModelError("QuoteInput.ApprovedPickupDate", "Choose an approved pickup date.");
        }

        string? resolvedWindow = QuoteInput.ApprovedPickupWindow.TrimToNull();
        if (resolvedWindow is null)
        {
            if (TimeOnly.TryParseExact(QuoteInput.StartTime, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out TimeOnly st) &&
                TimeOnly.TryParseExact(QuoteInput.EndTime, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out TimeOnly et) &&
                et <= st)
            {
                ModelState.AddModelError("QuoteInput.EndTime", "Pickup end time must be after start time.");
            }
            else
            {
                resolvedWindow = PickupDateWizardModel.FormatWindow(QuoteInput.StartTime, QuoteInput.EndTime, null);
            }
        }
        else if (resolvedWindow.Length > 120)
        {
            ModelState.AddModelError("QuoteInput.ApprovedPickupWindow", "Pickup window must be 120 characters or fewer.");
        }

        // On one of the bakery's own dates the place is already known.
        string? place = QuoteInput.Location.TrimToNull();
        string? instructions = QuoteInput.Instructions.TrimToNull();
        if ((place is null || instructions is null) && QuoteInput.ApprovedPickupDate is { } day)
        {
            bool isPickupDate = await db.PickupDays.AnyAsync(d => d.Date == day);
            if (place is null && !isPickupDate)
            {
                ModelState.AddModelError("QuoteInput.Location", $"{Format.LongDate(day)} isn't one of your pickup dates, so say where they pick up.");
            }

            if (instructions is null && (place is not null || !isPickupDate))
            {
                ModelState.AddModelError("QuoteInput.Instructions", "Tell them how to pick up.");
            }
        }

        if (place?.Length > 200)
        {
            ModelState.AddModelError("QuoteInput.Location", "Keep the place under 200 characters.");
        }

        if (instructions?.Length > 1000)
        {
            ModelState.AddModelError("QuoteInput.Instructions", "Keep the instructions under 1,000 characters.");
        }

        // Every quote needs a cutoff, otherwise an unpaid request would never cancel itself.
        if (QuoteInput.PaymentCutoffDate is null && QuoteInput.ApprovedPickupDate is { } approvedDate)
        {
            QuoteInput.PaymentCutoffDate = DefaultPaymentCutoff(approvedDate);
        }

        if (QuoteInput.PaymentCutoffDate is { } payCutoff)
        {
            if (payCutoff < calendar.Today)
            {
                ModelState.AddModelError("QuoteInput.PaymentCutoffDate", "Pay by can't be in the past.");
            }
            else if (QuoteInput.ApprovedPickupDate is { } pickupDt && payCutoff > pickupDt)
            {
                ModelState.AddModelError("QuoteInput.PaymentCutoffDate", "Pay by has to be on or before the pickup date.");
            }
        }

        string? ownerResponse = QuoteInput.OwnerResponse.TrimToNull();
        if (ownerResponse is { Length: > 2000 })
        {
            ModelState.AddModelError("QuoteInput.OwnerResponse", "Message must be 2,000 characters or fewer.");
        }

        List<QuoteLineInput> rawLines = (QuoteInput.Lines ?? [])
            .Take(MaxQuoteLines)
            .Where(l => l.ProductId.HasValue || l.NotABake.TrimToNull() is not null || l.Quantity.HasValue || l.UnitPrice.HasValue)
            .ToList();

        if (rawLines.Count == 0)
        {
            ModelState.AddModelError("QuoteInput.Lines", "Choose at least one bake.");
        }

        var requestedProductIds = rawLines
            .Where(l => l.ProductId.HasValue)
            .Select(l => l.ProductId!.Value)
            .Distinct()
            .ToList();

        Dictionary<int, Product> catalogLookup = await db.Products.AsNoTracking()
            .Where(p => requestedProductIds.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, cancellationToken);

        var orderItems = new List<OrderItem>();
        for (int idx = 0; idx < rawLines.Count; idx++)
        {
            QuoteLineInput line = rawLines[idx];
            int rowNum = idx + 1;

            string? notABake = line.ProductId.HasValue ? null : line.NotABake.TrimToNull();
            Product? product = line.ProductId is { } productId ? catalogLookup.GetValueOrDefault(productId) : null;
            if (product is null && notABake is null)
            {
                ModelState.AddModelError("QuoteInput.Lines", $"Item {rowNum}: choose a bake. Add a new one to your catalog first, or press \"Add something else\" and say what it is.");
                continue;
            }

            if (notABake?.Length > 200)
            {
                ModelState.AddModelError("QuoteInput.Lines", $"Item {rowNum}: keep what it is to 200 characters or fewer.");
                continue;
            }

            string itemName = product?.Name ?? notABake!;

            if (line.Quantity is null or < 1 or > 500)
            {
                ModelState.AddModelError("QuoteInput.Lines", $"{itemName}: enter how many, from 1 to 500.");
                continue;
            }

            decimal effectivePrice = line.UnitPrice ?? (product?.PriceCents ?? 0) / 100m;
            if (effectivePrice < 0.50m || effectivePrice > 100000m)
            {
                ModelState.AddModelError("QuoteInput.Lines", $"{itemName}: enter a price between $0.50 and $100,000.");
                continue;
            }

            int unitPriceCents = (int)Math.Round(effectivePrice * 100m, MidpointRounding.AwayFromZero);
            int qty = line.Quantity.Value;
            orderItems.Add(new OrderItem
            {
                ProductId = product?.Id,
                ProductName = itemName,
                Quantity = qty,
                UnitPriceCents = unitPriceCents,
                LineTotalCents = (long)unitPriceCents * qty,
                UnitCostCents = product?.UnitCostCents,
                IsFee = product is null
            });
        }

        int? serviceFeeCents = null;
        if (QuoteInput.ServiceFee is { } rawFee && rawFee != 0m)
        {
            if (rawFee < 0m || rawFee > 10000m)
            {
                ModelState.AddModelError("QuoteInput.ServiceFee", "Service fee must be between $0 and $10,000.");
            }
            else
            {
                serviceFeeCents = (int)Math.Round(rawFee * 100m, MidpointRounding.AwayFromZero);
                orderItems.Add(new OrderItem
                {
                    ProductId = null,
                    ProductName = OrderItem.ServiceFeeName,
                    Quantity = 1,
                    UnitPriceCents = serviceFeeCents.Value,
                    LineTotalCents = serviceFeeCents.Value,
                    UnitCostCents = null,
                    IsFee = true
                });
            }
        }

        if (orderItems.Sum(i => i.GetLineTotalCents()) < 50 && ModelState.IsValid)
        {
            ModelState.AddModelError("QuoteInput.Lines", "Total order amount must be at least $0.50.");
        }

        if (!ModelState.IsValid)
        {
            Tab = TabNew;
            ReviewId = req.Id;
            await ResolveActiveTabAsync(cancellationToken);
            await LoadAsync(cancellationToken);
            PadQuoteLines();
            CatalogInput = new CatalogBakeInput { RequestId = req.Id };
            return Page();
        }

        DateTimeOffset now = clock.GetUtcNow();
        string customerId = !string.IsNullOrWhiteSpace(req.CustomerId)
            ? req.CustomerId
            : "guest:" + req.Email.Trim().ToLowerInvariant();

        var order = new Order
        {
            CustomerId = customerId,
            PickupDate = QuoteInput.ApprovedPickupDate!.Value,
            CreatedAt = now,
            PaymentStatus = PaymentStatuses.Pending,
            FulfillmentStatus = FulfillmentStatuses.Pending,
            IsCustomOrder = true,
            CustomRequestId = req.Id,
            CustomerNotes = Clip(req.Description.TrimToNull(), 4000),
            Items = orderItems
        };

        string token = Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant();
        req.Status = CustomRequestStatuses.Quoted;
        req.Order = order;
        req.ApprovedPickupDate = QuoteInput.ApprovedPickupDate!.Value;
        req.ApprovedPickupWindow = resolvedWindow;
        req.ApprovedPickupLocation = place;
        req.ApprovedPickupInstructions = instructions;
        req.ServiceFeeCents = serviceFeeCents;
        req.PaymentCutoffDate = QuoteInput.PaymentCutoffDate;
        req.OwnerResponse = ownerResponse;
        req.QuotedAt = now;
        req.QuoteToken = token;
        req.HandledAt = now;
        // The order and the request are saved together, and only once however often the button is pressed.
        bool saved = await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            if (await db.CustomRequests.Where(r => r.Id == req.Id && r.Status == CustomRequestStatuses.New)
                    .ExecuteUpdateAsync(s => s.SetProperty(r => r.Status, CustomRequestStatuses.Quoted), cancellationToken) == 0)
            {
                return false;
            }

            await db.SaveChangesAsync(false, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return true;
        });
        if (!saved)
        {
            return RedirectToPage(new { tab = TabQuoted });
        }

        db.ChangeTracker.AcceptAllChanges();
        string quoteUrl = GetQuoteUrl(token);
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
        string? note = Clip(declineMessage.TrimToNull(), 2000);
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
        CustomRequest? req = await db.CustomRequests.Include(r => r.Order)
            .FirstOrDefaultAsync(r => r.Id == requestId, cancellationToken);
        if (req is null)
        {
            return NotFound();
        }

        if (CanPriceAgain(req.Status))
        {
            req.Status = CustomRequestStatuses.New;
            req.OrderId = null;
            req.QuoteToken = null;
            req.HandledAt = null;
            await db.SaveChangesAsync(cancellationToken);
            return RedirectToPage(null, null, new { tab = TabNew, reviewId = req.Id }, $"request-{req.Id}");
        }

        if (req.Status != CustomRequestStatuses.Quoted)
        {
            return RedirectToPage(new { tab = TabForStatus(req.Status), reviewId = req.Id }); // a second click, or they just answered
        }

        // Stripe may have told us already that the payment was cancelled. Then there is nothing left to cancel.
        if (req.Order is not { PaymentStatus: PaymentStatuses.Pending or PaymentStatuses.Expired } order ||
            order.PaymentStatus == PaymentStatuses.Pending && !await stripe.TryCancelAsync(order, CancellationToken.None))
        {
            TempData.Error("They're already paying, so the price can't change now.");
            return RedirectToPage(new { tab = TabQuoted });
        }

        order.PaymentStatus = PaymentStatuses.Expired;
        req.Status = CustomRequestStatuses.New;
        req.OrderId = null;
        req.QuoteToken = null;
        req.HandledAt = null;
        await db.SaveChangesAsync(CancellationToken.None); // the payment is cancelled, so this has to follow
        return RedirectToPage(null, null, new { tab = TabNew, reviewId = req.Id }, $"request-{req.Id}");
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

    /// <summary>Archives one person's flavor request.</summary>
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
        if (req.Order is { PaymentStatus: PaymentStatuses.Pending })
        {
            if (!await stripe.TryCancelAsync(req.Order, CancellationToken.None))
            {
                TempData.Error("A payment for this request is already going through, so it can't be deleted yet.");
                return RedirectToPage(new { tab = NormalizeTab(tab) });
            }

            req.Order.PaymentStatus = PaymentStatuses.Expired;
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
            TallyRequests = await db.NextOrderRequests.AsNoTracking()
                .Include(r => r.Items)
                .ThenInclude(i => i.Product)
                .Include(r => r.TargetPickupDay)
                .Where(r => r.ArchivedAt == null)
                .OrderByDescending(r => r.Id)
                .ToListAsync(cancellationToken);

            TallySummary = TallyRequests
                .SelectMany(r => r.Items)
                .GroupBy(i => i.Product.Name)
                .Select(g => (
                    ProductName: g.Key,
                    TotalRolls: g.Sum(x => x.Quantity),
                    RequesterCount: g.Select(x => x.NextOrderRequestId).Distinct().Count()))
                .OrderByDescending(x => x.TotalRolls)
                .ThenBy(x => x.ProductName)
                .ToList();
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
            PaymentCutoffDate = req.PaymentCutoffDate ?? DefaultPaymentCutoff(pickup),
            StartTime = "10:00",
            EndTime = "12:00",
            Lines = []
        };

        if (req.RequestedItems.Count > 0)
        {
            foreach (CustomRequestItem ri in req.RequestedItems.Take(MaxQuoteLines))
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
        PadQuoteLines();
    }

    /// <summary>After "Change the price", the form starts from what was sent before. Otherwise from the day's own hours.</summary>
    private async Task ReusePreviousPriceAsync(CustomRequest req, CancellationToken cancellationToken)
    {
        Order? previous = await db.Orders.AsNoTracking().Include(o => o.Items)
            .Where(o => o.CustomRequestId == req.Id)
            .OrderByDescending(o => o.Id)
            .FirstOrDefaultAsync(cancellationToken);
        if (previous is null)
        {
            // On one of the bakery's own dates, start from that day's hours.
            string? hours = await db.PickupDays.Where(d => d.Date == QuoteInput.ApprovedPickupDate).Select(d => d.PickupWindow).FirstOrDefaultAsync(cancellationToken);
            if (hours is not null)
            {
                (QuoteInput.StartTime, QuoteInput.EndTime) = PickupDateWizardModel.ParseWindow(hours);
            }

            return;
        }

        (string start, string end) = PickupDateWizardModel.ParseWindow(req.ApprovedPickupWindow);
        QuoteInput.ApprovedPickupDate = previous.PickupDate;
        QuoteInput.StartTime = start;
        QuoteInput.EndTime = end;
        QuoteInput.Location = req.ApprovedPickupLocation;
        QuoteInput.Instructions = req.ApprovedPickupInstructions;
        QuoteInput.OwnerResponse = req.OwnerResponse;
        QuoteInput.ServiceFee = req.ServiceFeeCents is > 0 and var fee ? fee / 100m : null;
        QuoteInput.PaymentCutoffDate = req.PaymentCutoffDate >= calendar.Today ? req.PaymentCutoffDate : DefaultPaymentCutoff(previous.PickupDate);
        QuoteInput.Lines = previous.Items
            .Where(i => i.ProductId is { } id ? ProductsById.ContainsKey(id) : i.IsFee && i.ProductName != OrderItem.ServiceFeeName)
            .Select(i => new QuoteLineInput { ProductId = i.ProductId, NotABake = i.ProductId is null ? i.ProductName : null, Quantity = i.Quantity, UnitPrice = i.UnitPriceCents / 100m })
            .ToList();
        // An older one may have been left out of that price on purpose.
        if (req.CatalogProductId == Added)
        {
            AddLinkedBake(req);
        }

        PadQuoteLines();
    }

    /// <summary>A bake made for this request joins whatever else is on the form.</summary>
    private void AddLinkedBake(CustomRequest req)
    {
        if (req.CatalogProductId is { } id && QuoteInput.Lines.Count < MaxQuoteLines && QuoteInput.Lines.All(l => l.ProductId != id) &&
            ProductsById.TryGetValue(id, out Product? linked))
        {
            QuoteInput.Lines.Add(new QuoteLineInput { ProductId = linked.Id, Quantity = 1, UnitPrice = linked.PriceCents / 100m });
        }
    }

    /// <summary>Three days to pay, but no later than two days before pickup.</summary>
    private DateOnly DefaultPaymentCutoff(DateOnly pickup)
    {
        DateOnly today = calendar.Today;
        DateOnly beforePickup = pickup.AddDays(-2);
        DateOnly threeDays = today.AddDays(3);
        DateOnly cutoff = beforePickup < threeDays ? beforePickup : threeDays;
        return cutoff < today ? today : cutoff;
    }

    private static string? Clip(string? text, int length) => text?.Length > length ? text[..length] : text;

    private void PadQuoteLines()
    {
        QuoteInput.Lines ??= [];
        while (QuoteInput.Lines.Count < MaxQuoteRows)
        {
            QuoteInput.Lines.Add(new QuoteLineInput());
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
