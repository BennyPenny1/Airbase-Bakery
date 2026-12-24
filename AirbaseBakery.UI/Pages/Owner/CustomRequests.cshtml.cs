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
    IOptions<StripeOptions> stripeOptions,
    TimeProvider clock) : PageModel
{
    public const string TabNew = "new";
    public const string TabQuoted = "quoted";
    public const string TabPaid = "paid";
    public const string TabClosed = "closed";
    public const int MaxQuoteRows = 5;

    [BindProperty(SupportsGet = true)]
    public string? Tab { get; set; }

    [BindProperty(SupportsGet = true)]
    public int? ReviewId { get; set; }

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
    public int QuotedCount { get; private set; }
    public int PaidCount { get; private set; }
    public int ClosedCount { get; private set; }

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
        public string? OwnerResponse { get; set; }
        public List<QuoteLineInput> Lines { get; set; } = [];
    }

    public class QuoteLineInput
    {
        public int? ProductId { get; set; }
        public int? Quantity { get; set; }
        public decimal? UnitPrice { get; set; }
    }

    public async Task OnGetAsync(CancellationToken cancellationToken)
    {
        await ResolveActiveTabAsync(cancellationToken);
        await LoadAsync(cancellationToken);

        CustomRequest? activeReview = ReviewId is { } rid
            ? Requests.FirstOrDefault(r => r.Id == rid && r.Status == CustomRequestStatuses.New)
            : null;
        if (activeReview is not null)
        {
            InitializeFormsForRequest(activeReview);
        }
    }

    public async Task<IActionResult> OnPostAddToCatalogAsync(CancellationToken cancellationToken)
    {
        ModelState.Clear();
        ActiveValidationForm = "catalog";

        CustomRequest? req = await db.CustomRequests.FirstOrDefaultAsync(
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
            MinimumQuantity = 1,
            IsAvailable = false,
            IsFavorite = false
        };

        db.Products.Add(product);
        await db.SaveChangesAsync(cancellationToken);

        req.CatalogProductId = product.Id;
        await db.SaveChangesAsync(cancellationToken);

        TempData.Success($"Added \"{product.Name}\" ({Format.Money(product.PriceCents)}) to your private catalog and pre-selected it for this quote.");
        return RedirectToPage(null, null, new { tab = TabNew, reviewId = req.Id }, $"request-{req.Id}");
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
            TempData.Error("This custom request has already been processed.");
            return RedirectToPage(new { tab = TabForStatus(req.Status) });
        }

        if (QuoteInput.ApprovedPickupDate is null)
        {
            ModelState.AddModelError("QuoteInput.ApprovedPickupDate", "Choose an approved pickup date.");
        }

        string? resolvedWindow = Clean(QuoteInput.ApprovedPickupWindow);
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

        string? ownerResponse = Clean(QuoteInput.OwnerResponse);
        if (ownerResponse is { Length: > 2000 })
        {
            ModelState.AddModelError("QuoteInput.OwnerResponse", "Message must be 2,000 characters or fewer.");
        }

        List<QuoteLineInput> rawLines = (QuoteInput.Lines ?? [])
            .Take(MaxQuoteRows)
            .Where(l => l.ProductId.HasValue || l.Quantity.HasValue || l.UnitPrice.HasValue)
            .ToList();

        if (rawLines.Count == 0)
        {
            ModelState.AddModelError("QuoteInput.Lines", "Add at least one item to build the fixed-price custom order.");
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

            if (!line.ProductId.HasValue || !catalogLookup.TryGetValue(line.ProductId.Value, out Product? product))
            {
                ModelState.AddModelError("QuoteInput.Lines", $"Item #{rowNum}: select a valid product from your catalog.");
                continue;
            }

            if (line.Quantity is null or < 1 or > 500)
            {
                ModelState.AddModelError("QuoteInput.Lines", $"Item #{rowNum} ({product.Name}): enter a quantity between 1 and 500.");
                continue;
            }

            decimal effectivePrice = line.UnitPrice ?? (product.PriceCents / 100m);
            if (effectivePrice < 0.50m || effectivePrice > 100000m)
            {
                ModelState.AddModelError("QuoteInput.Lines", $"Item #{rowNum} ({product.Name}): enter a fixed unit price between $0.50 and $100,000.");
                continue;
            }

            int unitPriceCents = (int)Math.Round(effectivePrice * 100m, MidpointRounding.AwayFromZero);
            int qty = line.Quantity.Value;
            orderItems.Add(new OrderItem
            {
                ProductId = product.Id,
                ProductName = product.Name,
                Quantity = qty,
                UnitPriceCents = unitPriceCents,
                LineTotalCents = (long)unitPriceCents * qty,
                UnitCostCents = product.UnitCostCents
            });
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
            Items = orderItems
        };

        db.Orders.Add(order);
        await db.SaveChangesAsync(cancellationToken);

        string token = Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant();
        req.Status = CustomRequestStatuses.Quoted;
        req.OrderId = order.Id;
        req.ApprovedPickupDate = QuoteInput.ApprovedPickupDate!.Value;
        req.ApprovedPickupWindow = resolvedWindow;
        req.OwnerResponse = ownerResponse;
        req.QuotedAt = now;
        req.QuoteToken = token;
        req.HandledAt = now;
        await db.SaveChangesAsync(cancellationToken);

        string quoteUrl = GetQuoteUrl(token);
        bool emailed = await notifications.SendCustomQuoteToCustomerAsync(req.Id, quoteUrl, cancellationToken);

        TempData.Success(emailed
            ? $"Quote for {Format.Money(order.TotalCents)} approved and emailed to {req.Name} ({req.Email})."
            : $"Quote for {Format.Money(order.TotalCents)} approved! Copy the payment link below to share with {req.Name}.");

        return RedirectToPage(new { tab = TabQuoted });
    }

    public async Task<IActionResult> OnPostDeclineAsync(
        int requestId,
        string? declineMessage,
        CancellationToken cancellationToken)
    {
        CustomRequest? req = await db.CustomRequests.FirstOrDefaultAsync(r => r.Id == requestId, cancellationToken);
        if (req is null)
        {
            return NotFound();
        }

        DateTimeOffset now = clock.GetUtcNow();
        req.Status = CustomRequestStatuses.Declined;
        req.OwnerResponse = Clean(declineMessage);
        req.HandledAt = now;
        await db.SaveChangesAsync(cancellationToken);

        bool emailed = await notifications.SendCustomDeclinedToCustomerAsync(req.Id, cancellationToken);
        TempData.Success(emailed
            ? $"Declined request from {req.Name} and sent a polite email update."
            : $"Declined request from {req.Name}.");

        return RedirectToPage(new { tab = TabClosed });
    }

    public async Task<IActionResult> OnPostCompleteAsync(int requestId, CancellationToken cancellationToken)
    {
        CustomRequest? req = await db.CustomRequests.FirstOrDefaultAsync(r => r.Id == requestId, cancellationToken);
        if (req is null)
        {
            return NotFound();
        }

        req.Status = CustomRequestStatuses.Completed;
        req.HandledAt ??= clock.GetUtcNow();
        await db.SaveChangesAsync(cancellationToken);

        TempData.Success($"Marked custom order for {req.Name} as completed.");
        return RedirectToPage(new { tab = TabClosed });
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

        List<string> imagePaths = req.Images.Select(i => i.ImagePath).ToList();
        if (req.Order is { PaymentStatus: PaymentStatuses.Pending })
        {
            req.Order.PaymentStatus = PaymentStatuses.Expired;
        }

        db.CustomRequests.Remove(req);
        await db.SaveChangesAsync(cancellationToken);

        foreach (string path in imagePaths)
        {
            await images.DeleteAsync(path);
        }

        TempData.Success($"Deleted custom request from {req.Name}.");
        return RedirectToPage(new { tab = NormalizeTab(tab) });
    }

    public string GetQuoteUrl(string token)
    {
        string origin = !string.IsNullOrWhiteSpace(stripeOptions.Value.PublicOrigin)
            ? stripeOptions.Value.PublicOrigin.TrimEnd('/')
            : $"{Request.Scheme}://{Request.Host}";
        return $"{origin}/CustomOrder/{Uri.EscapeDataString(token)}";
    }

    public static string StatusLabel(string status) => status switch
    {
        CustomRequestStatuses.New => "New",
        CustomRequestStatuses.Quoted => "Awaiting payment",
        CustomRequestStatuses.Paid => "Paid & ready to bake",
        CustomRequestStatuses.Completed => "Completed",
        CustomRequestStatuses.Declined => "Declined",
        CustomRequestStatuses.RejectedByCustomer => "Declined by customer",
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
        QuotedCount = counts.Where(c => c.Status == CustomRequestStatuses.Quoted).Sum(c => c.Count);
        PaidCount = counts.Where(c => c.Status == CustomRequestStatuses.Paid).Sum(c => c.Count);
        ClosedCount = counts.Where(c =>
            c.Status is CustomRequestStatuses.Completed or CustomRequestStatuses.Declined or CustomRequestStatuses.RejectedByCustomer)
            .Sum(c => c.Count);

        IQueryable<CustomRequest> query = db.CustomRequests.AsNoTracking()
            .Include(r => r.Images)
            .Include(r => r.Order)
            .ThenInclude(o => o!.Items);

        query = ActiveTab switch
        {
            TabQuoted => query.Where(r => r.Status == CustomRequestStatuses.Quoted).OrderByDescending(r => r.Id),
            TabPaid => query.Where(r => r.Status == CustomRequestStatuses.Paid).OrderBy(r => r.ApprovedPickupDate).ThenBy(r => r.Id),
            TabClosed => query.Where(r =>
                    r.Status == CustomRequestStatuses.Completed ||
                    r.Status == CustomRequestStatuses.Declined ||
                    r.Status == CustomRequestStatuses.RejectedByCustomer)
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
        QuoteInput = new QuoteOrderInput
        {
            RequestId = req.Id,
            ApprovedPickupDate = req.ApproximateDate ?? calendar.Today.AddDays(7),
            StartTime = "10:00",
            EndTime = "12:00",
            Lines = []
        };

        if (req.CatalogProductId is { } prodId && ProductsById.TryGetValue(prodId, out Product? linked))
        {
            QuoteInput.Lines.Add(new QuoteLineInput
            {
                ProductId = linked.Id,
                Quantity = 1,
                UnitPrice = linked.PriceCents / 100m
            });
        }

        PadQuoteLines();
    }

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
        TabQuoted => TabQuoted,
        TabPaid => TabPaid,
        TabClosed => TabClosed,
        _ => TabNew
    };

    private static string TabForStatus(string status) => status switch
    {
        CustomRequestStatuses.Quoted => TabQuoted,
        CustomRequestStatuses.Paid => TabPaid,
        CustomRequestStatuses.Completed or CustomRequestStatuses.Declined or CustomRequestStatuses.RejectedByCustomer => TabClosed,
        _ => TabNew
    };

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
