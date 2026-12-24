using System.ComponentModel.DataAnnotations;
using System.Globalization;
using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Images;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Services;
using AirbaseBakery.UI.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.UI.Pages.Owner;

public class PickupDateWizardModel(
    StoreDbContext db,
    StoreCalendar calendar,
    PickupBroadcastService broadcast,
    ImageUploads images,
    TimeProvider clock) : PageModel
{
    public static readonly IReadOnlyList<(string Value, string Label)> TimeSlots = BuildTimeSlots();

    private static List<(string Value, string Label)> BuildTimeSlots()
    {
        var list = new List<(string, string)>();
        var culture = CultureInfo.GetCultureInfo("en-US");
        for (int mins = 6 * 60; mins <= 21 * 60; mins += 30)
        {
            var t = new TimeOnly(mins / 60, mins % 60);
            list.Add((t.ToString("HH:mm", CultureInfo.InvariantCulture), t.ToString("h:mm tt", culture)));
        }

        return list;
    }

    public static string? FormatWindow(string? startTime, string? endTime, string? fallback)
    {
        var culture = CultureInfo.GetCultureInfo("en-US");
        if (TimeOnly.TryParseExact(startTime, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out TimeOnly s) &&
            TimeOnly.TryParseExact(endTime, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out TimeOnly e))
        {
            return $"{s.ToString("h:mm tt", culture)} – {e.ToString("h:mm tt", culture)}";
        }

        return string.IsNullOrWhiteSpace(fallback) ? null : fallback.Trim();
    }

    private static (string Start, string End) ParseWindow(string? window)
    {
        if (!string.IsNullOrWhiteSpace(window))
        {
            string[] parts = window.Split(['–', '-', '—'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 2 &&
                TimeOnly.TryParse(parts[0], CultureInfo.GetCultureInfo("en-US"), out TimeOnly s) &&
                TimeOnly.TryParse(parts[1], CultureInfo.GetCultureInfo("en-US"), out TimeOnly e))
            {
                return (s.ToString("HH:mm", CultureInfo.InvariantCulture), e.ToString("HH:mm", CultureInfo.InvariantCulture));
            }
        }

        return ("09:00", "12:00");
    }

    [BindProperty]
    public WizardInput Input { get; set; } = new();

    public List<Product> CatalogProducts { get; private set; } = [];
    public List<PhotoChoice> AvailablePhotos { get; private set; } = [];
    public List<DateOnly> ExistingDates { get; private set; } = [];
    public List<DateOnly> QuickDateSuggestions { get; private set; } = [];
    public DateOnly Today { get; private set; }
    public int SubscriberCount { get; private set; }
    public bool EmailConfigured => broadcast.IsEmailConfigured;
    public bool IsEditing => Input.Id.HasValue;
    public List<NextOrderRequest> ActiveDemandRequests { get; private set; } = [];
    public Dictionary<int, (int TotalRolls, int RequesterCount)> DemandByProductId { get; private set; } = [];
    public List<(string ProductName, int TotalRolls, int RequesterCount)> DemandSummary { get; private set; } = [];

    public sealed record PhotoChoice(string ImagePath, string Label);

    public class WizardInput
    {
        public int? Id { get; set; }

        [Required(ErrorMessage = "Choose a pickup date.")]
        public DateOnly? Date { get; set; }

        [StringLength(160)]
        public string? Title { get; set; }

        [StringLength(10)]
        public string? StartTime { get; set; } = "09:00";

        [StringLength(10)]
        public string? EndTime { get; set; } = "12:00";

        [StringLength(120)]
        public string? PickupWindow { get; set; }

        public DateOnly? OrderCutoffDate { get; set; }

        /// <summary>When false (or when FreeRefundDeadlineDate is null), no free self-service refund window is offered.</summary>
        public bool AllowFreeRefunds { get; set; } = true;

        public DateOnly? FreeRefundDeadlineDate { get; set; }

        [Range(1, 5000)]
        public int? MaxTotalRolls { get; set; }

        [StringLength(1000)]
        public string? Notes { get; set; }

        public bool IsPublished { get; set; } = true;

        public List<ProductSelectionInput> Products { get; set; } = [];

        // Step 3: Optional announcement email
        public bool SendAnnouncement { get; set; }

        [StringLength(200)]
        public string? EmailSubject { get; set; }

        [StringLength(200)]
        public string? EmailHeadline { get; set; }

        [StringLength(5000)]
        public string? EmailBody { get; set; }

        [StringLength(64)]
        public string? SelectedHeroImage { get; set; }

        public IFormFile? UploadedHeroImage { get; set; }

        [StringLength(100)]
        public string? EmailCtaLabel { get; set; } = "Reserve your rolls";

        public bool EmailIncludeMenu { get; set; } = true;
        public bool EmailIncludePickupInfo { get; set; } = true;
        public bool ClearNextOrderTally { get; set; } = true;
    }

    public class ProductSelectionInput
    {
        public int ProductId { get; set; }
        public bool Selected { get; set; }

        [Range(1, 5000)]
        public int? StockLimit { get; set; }

        [Range(1, 100)]
        public int? MaxPerOrder { get; set; }

        public bool OnSale { get; set; }

        [Range(typeof(decimal), "0.50", "1000")]
        public decimal? SalePrice { get; set; }

        /// <summary>"default", "custom", or "off"</summary>
        public string VolumePricingMode { get; set; } = "default";

        [Range(1, 99)]
        public int? RollingStartOverride { get; set; }

        [Range(typeof(decimal), "0.01", "1000")]
        public decimal? RollingAdditionalPriceOverride { get; set; }
    }

    public async Task<IActionResult> OnGetAsync(int? id)
    {
        await LoadContextAsync(id);

        if (id is int editId)
        {
            PickupDay? existing = await db.PickupDays.AsNoTracking()
                .Include(d => d.Items)
                .FirstOrDefaultAsync(d => d.Id == editId);
            if (existing is null)
            {
                return NotFound();
            }

            (string start, string end) = ParseWindow(existing.PickupWindow);
            Input.Id = existing.Id;
            Input.Date = existing.Date;
            Input.Title = existing.Title;
            Input.StartTime = start;
            Input.EndTime = end;
            Input.PickupWindow = existing.PickupWindow;
            Input.OrderCutoffDate = existing.OrderCutoffDate;
            Input.FreeRefundDeadlineDate = existing.FreeRefundDeadlineDate;
            Input.AllowFreeRefunds = existing.FreeRefundDeadlineDate.HasValue;
            Input.MaxTotalRolls = existing.MaxTotalRolls;
            Input.Notes = existing.Notes;
            Input.IsPublished = existing.IsPublished;
            Input.SendAnnouncement = false;

            Dictionary<int, PickupDayItem> byProduct = existing.Items.ToDictionary(i => i.ProductId);
            Input.Products = CatalogProducts.Select(p =>
            {
                if (byProduct.TryGetValue(p.Id, out PickupDayItem? item))
                {
                    string mode = item.DisableRollingPricing
                        ? "off"
                        : item.RollingPriceStartQuantityOverride.HasValue || item.RollingAdditionalPriceCentsOverride.HasValue
                            ? "custom"
                            : "default";
                    return new ProductSelectionInput
                    {
                        ProductId = p.Id,
                        Selected = true,
                        StockLimit = item.StockLimit,
                        MaxPerOrder = item.MaxPerOrder,
                        OnSale = item.IsOnSale(p),
                        SalePrice = item.SalePriceCents is { } sp ? sp / 100m : null,
                        VolumePricingMode = mode,
                        RollingStartOverride = item.RollingPriceStartQuantityOverride ?? p.RollingPriceStartQuantity,
                        RollingAdditionalPriceOverride = (item.RollingAdditionalPriceCentsOverride ?? p.RollingAdditionalPriceCents) / 100m
                    };
                }

                return new ProductSelectionInput
                {
                    ProductId = p.Id,
                    Selected = false,
                    StockLimit = null,
                    MaxPerOrder = null,
                    RollingStartOverride = p.RollingPriceStartQuantity,
                    RollingAdditionalPriceOverride = p.RollingAdditionalPriceCents / 100m
                };
            }).ToList();
        }
        else
        {
            DateOnly suggested = QuickDateSuggestions.FirstOrDefault();
            if (suggested == default)
            {
                suggested = Today.AddDays(Math.Max(7, await calendar.GetNoticeDaysAsync()));
            }

            DateOnly defaultCutoff = suggested.AddDays(-2) >= Today ? suggested.AddDays(-2) : Today;
            DateOnly defaultRefund = defaultCutoff.AddDays(-3) >= Today ? defaultCutoff.AddDays(-3) : Today;
            if (defaultRefund > defaultCutoff)
            {
                defaultRefund = defaultCutoff;
            }

            Input.Date = suggested;
            Input.StartTime = "09:00";
            Input.EndTime = "12:00";
            Input.OrderCutoffDate = defaultCutoff;
            Input.AllowFreeRefunds = true;
            Input.FreeRefundDeadlineDate = defaultRefund;
            Input.Title = $"{suggested.ToString("dddd", CultureInfo.GetCultureInfo("en-US"))} Bake";
            Input.SendAnnouncement = true;
            Input.Products = CatalogProducts.Select(p => new ProductSelectionInput
            {
                ProductId = p.Id,
                Selected = p.IsActiveInCatalog(suggested),
                StockLimit = null,
                MaxPerOrder = null,
                RollingStartOverride = p.RollingPriceStartQuantity,
                RollingAdditionalPriceOverride = p.RollingAdditionalPriceCents / 100m
            }).ToList();
        }

        if (string.IsNullOrWhiteSpace(Input.EmailSubject) && Input.Date is { } d)
        {
            string dayStr = d.ToString("dddd, MMMM d", CultureInfo.GetCultureInfo("en-US"));
            Input.EmailSubject = $"Fresh cinnamon rolls open for pickup — {dayStr}!";
            Input.EmailHeadline = $"{dayStr} Bake Is Open";
            Input.EmailBody = "I'm warming up the oven for our next pickup! Quantities are limited for each flavor, so reserve your box early while rolls last.";
        }

        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        await LoadContextAsync(Input.Id);

        if (!Input.AllowFreeRefunds)
        {
            Input.FreeRefundDeadlineDate = null;
        }

        if (Input.Date is null)
        {
            ModelState.AddModelError("Input.Date", "Choose a pickup date.");
        }
        else
        {
            if (!IsEditing && Input.Date.Value < Today)
            {
                ModelState.AddModelError("Input.Date", "Pickup date cannot be in the past.");
            }

            bool duplicate = await db.PickupDays.AnyAsync(d =>
                d.Date == Input.Date.Value && (!Input.Id.HasValue || d.Id != Input.Id.Value));
            if (duplicate)
            {
                ModelState.AddModelError("Input.Date", "A pickup date is already scheduled for that day. Edit that date instead.");
            }

            if (Input.OrderCutoffDate is { } cutoff && cutoff > Input.Date.Value)
            {
                ModelState.AddModelError("Input.OrderCutoffDate", "Order cutoff date must be on or before the pickup date.");
            }

            if (Input.FreeRefundDeadlineDate is { } refundDeadline)
            {
                if (refundDeadline > Input.Date.Value)
                {
                    ModelState.AddModelError("Input.FreeRefundDeadlineDate", "Free refund deadline must be on or before the pickup date.");
                }
                else if (Input.OrderCutoffDate is { } cutoffDate && refundDeadline > cutoffDate)
                {
                    ModelState.AddModelError("Input.FreeRefundDeadlineDate", "Free refund deadline must be on or before the order cutoff date.");
                }
            }
        }

        if (TimeOnly.TryParseExact(Input.StartTime, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out TimeOnly st) &&
            TimeOnly.TryParseExact(Input.EndTime, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out TimeOnly et) &&
            et <= st)
        {
            ModelState.AddModelError("Input.EndTime", "End time must be after start time.");
        }

        Dictionary<int, Product> catalogById = CatalogProducts.ToDictionary(p => p.Id);
        List<ProductSelectionInput> selectedItems = Input.Products
            .Where(p => p.Selected && catalogById.ContainsKey(p.ProductId))
            .ToList();

        if (selectedItems.Count == 0)
        {
            ModelState.AddModelError(string.Empty, "Select at least one product in Step 2 to offer on this pickup date.");
        }

        foreach (ProductSelectionInput sel in selectedItems)
        {
            Product product = catalogById[sel.ProductId];
            if (Input.Date is { } pickupDate && !product.IsInSeason(pickupDate))
            {
                ModelState.AddModelError(
                    string.Empty,
                    $"{product.Name} is out of season on {Format.LongDate(pickupDate)}. Take it off the lineup or change its seasons.");
            }

            if (sel.StockLimit is <= 0)
            {
                ModelState.AddModelError(string.Empty, $"{product.Name}: flavor roll cap must be at least 1 or left blank for no cap.");
            }
            else if (Input.MaxTotalRolls is > 0 && sel.StockLimit is > 0 && sel.StockLimit.Value > Input.MaxTotalRolls.Value)
            {
                ModelState.AddModelError(
                    string.Empty,
                    $"{product.Name}: flavor roll cap ({sel.StockLimit.Value}) cannot exceed the pickup date's max total rolls ({Input.MaxTotalRolls.Value}).");
            }

            if (sel.MaxPerOrder is < 1)
            {
                ModelState.AddModelError(string.Empty, $"{product.Name}: max per order must be at least 1 or left blank.");
            }

            int effectivePriceCents = product.PriceCents;
            if (sel.OnSale)
            {
                if (sel.SalePrice is null || sel.SalePrice <= 0)
                {
                    ModelState.AddModelError(string.Empty, $"{product.Name}: enter a sale price or turn off sale pricing.");
                }
                else
                {
                    int saleCents = (int)Math.Round(sel.SalePrice.Value * 100m, MidpointRounding.AwayFromZero);
                    if (saleCents >= product.PriceCents)
                    {
                        ModelState.AddModelError(
                            string.Empty,
                            $"{product.Name}: sale price must be lower than its catalog price ({Format.Money(product.PriceCents)}).");
                    }
                    else
                    {
                        effectivePriceCents = saleCents;
                    }
                }
            }

            if (string.Equals(sel.VolumePricingMode, "custom", StringComparison.OrdinalIgnoreCase))
            {
                if (sel.RollingStartOverride is not >= 1 || sel.RollingAdditionalPriceOverride is not > 0)
                {
                    ModelState.AddModelError(string.Empty, $"{product.Name}: enter both start roll count and discounted extra price for custom volume pricing.");
                }
                else
                {
                    int extraCents = (int)Math.Round(sel.RollingAdditionalPriceOverride.Value * 100m, MidpointRounding.AwayFromZero);
                    if (extraCents >= effectivePriceCents)
                    {
                        ModelState.AddModelError(string.Empty, $"{product.Name}: custom volume extra price must be lower than {Format.Money(effectivePriceCents)}.");
                    }
                }
            }
        }

        if (Input.SendAnnouncement && string.IsNullOrWhiteSpace(Input.EmailSubject))
        {
            ModelState.AddModelError("Input.EmailSubject", "Enter a subject line for the subscriber announcement email.");
        }

        string? uploadedHeroPath = null;
        if (Input.UploadedHeroImage is { Length: > 0 } uploadFile)
        {
            try
            {
                await using Stream stream = uploadFile.OpenReadStream();
                uploadedHeroPath = await images.SaveAsync(stream, uploadFile.Length, HttpContext.RequestAborted);
            }
            catch (InvalidDataException ex)
            {
                ModelState.AddModelError("Input.UploadedHeroImage", ex.Message);
            }
        }

        if (!ModelState.IsValid)
        {
            if (uploadedHeroPath is not null)
            {
                await images.DeleteAsync(uploadedHeroPath);
            }

            return Page();
        }

        string? formattedWindow = FormatWindow(Input.StartTime, Input.EndTime, Input.PickupWindow);
        PickupDay pickupDay;
        if (Input.Id is int existingId)
        {
            pickupDay = await db.PickupDays.Include(d => d.Items).FirstOrDefaultAsync(d => d.Id == existingId)
                        ?? throw new InvalidOperationException("Pickup date not found.");
            pickupDay.Date = Input.Date!.Value;
            pickupDay.Title = Clean(Input.Title);
            pickupDay.PickupWindow = formattedWindow;
            pickupDay.OrderCutoffDate = Input.OrderCutoffDate;
            pickupDay.FreeRefundDeadlineDate = Input.FreeRefundDeadlineDate;
            pickupDay.MaxTotalRolls = Input.MaxTotalRolls is > 0 ? Input.MaxTotalRolls : null;
            pickupDay.Notes = Clean(Input.Notes);
            pickupDay.IsPublished = Input.IsPublished;

            db.PickupDayItems.RemoveRange(pickupDay.Items);
            pickupDay.Items.Clear();
        }
        else
        {
            pickupDay = new PickupDay
            {
                Date = Input.Date!.Value,
                Title = Clean(Input.Title),
                PickupWindow = formattedWindow,
                OrderCutoffDate = Input.OrderCutoffDate,
                FreeRefundDeadlineDate = Input.FreeRefundDeadlineDate,
                MaxTotalRolls = Input.MaxTotalRolls is > 0 ? Input.MaxTotalRolls : null,
                Notes = Clean(Input.Notes),
                IsPublished = Input.IsPublished,
                CreatedAt = clock.GetUtcNow()
            };
            db.PickupDays.Add(pickupDay);
        }

        int sort = 0;
        foreach (ProductSelectionInput sel in selectedItems)
        {
            Product product = catalogById[sel.ProductId];
            int? saleCents = sel.OnSale && sel.SalePrice is > 0
                ? (int)Math.Round(sel.SalePrice.Value * 100m, MidpointRounding.AwayFromZero)
                : null;
            if (saleCents >= product.PriceCents)
            {
                saleCents = null;
            }

            bool disableRolling = string.Equals(sel.VolumePricingMode, "off", StringComparison.OrdinalIgnoreCase);
            bool customRolling = string.Equals(sel.VolumePricingMode, "custom", StringComparison.OrdinalIgnoreCase);

            pickupDay.Items.Add(new PickupDayItem
            {
                ProductId = sel.ProductId,
                StockLimit = sel.StockLimit is > 0 ? sel.StockLimit : null,
                MaxPerOrder = sel.MaxPerOrder is > 0 ? sel.MaxPerOrder : null,
                SalePriceCents = saleCents,
                DisableRollingPricing = disableRolling,
                RollingPriceStartQuantityOverride = customRolling ? sel.RollingStartOverride : null,
                RollingAdditionalPriceCentsOverride = customRolling && sel.RollingAdditionalPriceOverride is > 0
                    ? (int)Math.Round(sel.RollingAdditionalPriceOverride.Value * 100m, MidpointRounding.AwayFromZero)
                    : null,
                SortOrder = sort++
            });
        }

        await db.SaveChangesAsync();

        if (!IsEditing && pickupDay.IsPublished && Input.ClearNextOrderTally)
        {
            DateTimeOffset now = clock.GetUtcNow();
            await db.NextOrderRequests
                .Where(r => r.ArchivedAt == null && r.TargetPickupDayId == null)
                .ExecuteUpdateAsync(s => s.SetProperty(r => r.ArchivedAt, now));
        }

        string successMsg = IsEditing
            ? $"Updated pickup date for {Format.LongDate(pickupDay.Date)}."
            : $"Scheduled pickup date for {Format.LongDate(pickupDay.Date)} with {selectedItems.Count} item{(selectedItems.Count == 1 ? "" : "s")}.";

        if (Input.SendAnnouncement && pickupDay.IsPublished)
        {
            string? heroPath = uploadedHeroPath ?? Clean(Input.SelectedHeroImage);
            string origin = $"{Request.Scheme}://{Request.Host}";
            var draft = new EmailDraft(
                Subject: Input.EmailSubject!.Trim(),
                Headline: Clean(Input.EmailHeadline) ?? Input.EmailSubject.Trim(),
                MessageBody: Input.EmailBody ?? string.Empty,
                PickupDayId: pickupDay.Id,
                HeroImagePath: heroPath,
                CtaLabel: Clean(Input.EmailCtaLabel) ?? "Reserve your rolls",
                IncludeMenu: Input.EmailIncludeMenu,
                IncludePickupInfo: Input.EmailIncludePickupInfo);

            CampaignSendResult result = await broadcast.SendCampaignAsync(draft, origin);
            if (!result.EmailConfigured)
            {
                TempData.Success(successMsg + " Announcement saved to Email Studio (configure Email:Provider to deliver emails live).");
            }
            else if (result.Campaign.RecipientCount == 0)
            {
                TempData.Success(successMsg + " No active subscribers yet, so no emails were sent.");
            }
            else if (result.Campaign.FailedCount > 0)
            {
                TempData.Success(successMsg + $" Sent announcement to {result.Campaign.SentCount} of {result.Campaign.RecipientCount} subscribers.");
            }
            else
            {
                TempData.Success(successMsg + $" Announcement emailed to {result.Campaign.SentCount} subscriber{(result.Campaign.SentCount == 1 ? "" : "s")}!");
            }
        }
        else
        {
            TempData.Success(successMsg);
        }

        return RedirectToPage("/Owner/PickupDates");
    }

    private async Task LoadContextAsync(int? editingId)
    {
        Today = calendar.Today;
        CatalogProducts = await db.Products.AsNoTracking()
            .Where(p => p.PriceCents > 0)
            .OrderBy(p => p.DisplayOrder ?? int.MaxValue)
            .ThenBy(p => p.Name)
            .ToListAsync();

        ExistingDates = await db.PickupDays.AsNoTracking()
            .Where(d => d.Date >= Today && (!editingId.HasValue || d.Id != editingId.Value))
            .OrderBy(d => d.Date)
            .Select(d => d.Date)
            .ToListAsync();

        HashSet<DateOnly> taken = ExistingDates.ToHashSet();
        var suggestions = new List<DateOnly>();
        for (int offset = 7; offset <= 42 && suggestions.Count < 6; offset++)
        {
            DateOnly candidate = Today.AddDays(offset);
            if ((candidate.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Friday or DayOfWeek.Sunday) &&
                !taken.Contains(candidate))
            {
                suggestions.Add(candidate);
            }
        }
        QuickDateSuggestions = suggestions;

        SubscriberCount = await broadcast.GetActiveSubscriberCountAsync();

        ActiveDemandRequests = await db.NextOrderRequests.AsNoTracking()
            .Include(r => r.Items)
            .ThenInclude(i => i.Product)
            .Where(r => r.ArchivedAt == null && r.TargetPickupDayId == null)
            .OrderByDescending(r => r.Id)
            .ToListAsync();

        var demandDict = new Dictionary<int, (int TotalRolls, int RequesterCount)>();
        var demandNames = new Dictionary<int, string>();
        foreach (NextOrderRequest req in ActiveDemandRequests)
        {
            foreach (NextOrderRequestItem item in req.Items)
            {
                (int rolls, int count) = demandDict.GetValueOrDefault(item.ProductId);
                demandDict[item.ProductId] = (rolls + item.Quantity, count + 1);
                demandNames[item.ProductId] = item.Product.Name;
            }
        }
        DemandByProductId = demandDict;
        DemandSummary = demandDict
            .Select(kv => (ProductName: demandNames[kv.Key], TotalRolls: kv.Value.TotalRolls, RequesterCount: kv.Value.RequesterCount))
            .OrderByDescending(x => x.TotalRolls)
            .ThenBy(x => x.ProductName)
            .ToList();

        var photos = new List<PhotoChoice>();
        foreach (Product p in CatalogProducts.Where(p => !string.IsNullOrWhiteSpace(p.ImagePath)))
        {
            photos.Add(new PhotoChoice(p.ImagePath!, p.Name));
        }

        AvailablePhotos = photos;
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
