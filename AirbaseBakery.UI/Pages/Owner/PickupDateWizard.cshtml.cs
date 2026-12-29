using AirbaseBakery.UI.Controllers;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using AirbaseBakery.Core.Cart;
using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Images;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Services;
using AirbaseBakery.UI.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.UI.Pages.Owner;

/// <summary>Opens a pickup date for orders. A new date starts as a copy of the last one, so most of the time only the day changes.</summary>
public class PickupDateWizardModel(
    StoreDbContext db,
    StoreCalendar calendar,
    PickupBroadcastService broadcast,
    ShopStatus shop,
    ImageUploads images,
    OrderNotifications notifications,
    TimeProvider clock) : PageModel
{
    private const int DefaultCutoffGap = 2;

    [BindProperty]
    public WizardInput Input { get; set; } = new();

    /// <summary>The bakes that can go on a lineup. Archived ones never sell, so they are left out.</summary>
    public List<Product> CatalogProducts { get; private set; } = [];
    public EmailPhotos Photos => EmailPhotos.Of(nameof(Input), Input.SelectedHeroImage, CatalogProducts);
    public List<DateOnly> ExistingDates { get; private set; } = [];
    public List<int> ExistingIds { get; private set; } = [];
    public List<DateOnly> DaysOff { get; private set; } = [];

    /// <summary>The earlier date a new one was filled in from.</summary>
    public PickupDay? CopiedFrom { get; private set; }

    /// <summary>When each season runs over the next year, so out-of-season bakes can be left out as the day changes.</summary>
    public IReadOnlyList<(DateOnly Start, DateOnly End, string Key)> SeasonRanges { get; private set; } = [];

    public DateOnly Today { get; private set; }
    public int SubscriberCount { get; private set; }
    public bool EmailConfigured => broadcast.IsEmailConfigured;
    public bool IsEditing => Input.Id.HasValue;
    public BakeRequests Requests { get; private set; } = new([], []);

    /// <summary>Custom bakes people asked for that aren't answered yet.</summary>
    public List<CustomRequest> CustomBakesAsked { get; private set; } = [];

    /// <summary>The request whose bake was just added, or couldn't be.</summary>
    public int? AddingBakeFor { get; private set; }

    /// <summary>People who already paid for the day being edited and still have to collect.</summary>
    public int PaidOrders { get; private set; }

    public const int MostWeeks = 12;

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

        [Range(1, 5000, ErrorMessage = "How many you can make must be between 1 and 5000, or blank for no limit.")]
        public int? MaxTotalRolls { get; set; }

        /// <summary>How many weeks to open the same day, with the same setup. 1 is just this day.</summary>
        [Range(1, MostWeeks, ErrorMessage = "Choose from 1 to 12 weeks in a row.")]
        public int? WeeksInARow { get; set; } = 1;

        /// <summary>What is typed to put each custom bake in the catalog, by request.</summary>
        public Dictionary<int, NewBakeInput> NewBakes { get; set; } = [];

        [Required(ErrorMessage = "Say where customers pick up on this day.")]
        [StringLength(200)]
        public string? Location { get; set; }

        [Required(ErrorMessage = "Tell customers how to pick up on this day.")]
        [StringLength(1000)]
        public string? Instructions { get; set; }

        /// <summary>Email people who already ordered when the hours, place or instructions change.</summary>
        public bool TellCustomers { get; set; } = true;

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
        public string? EmailCtaLabel { get; set; } = "Reserve yours";

        public bool EmailIncludeMenu { get; set; } = true;
        public bool EmailIncludePickupInfo { get; set; } = true;
        public bool ClearNextOrderTally { get; set; }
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

    public async Task<IActionResult> OnGetAsync(int? id, int? copy, DateOnly? date)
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

            (string start, string end) = PickupHours.Parse(existing.PickupWindow);
            Input.Id = existing.Id;
            Input.Date = existing.Date;
            Input.Title = existing.Title;
            Input.StartTime = start;
            Input.EndTime = end;
            Input.PickupWindow = existing.PickupWindow;
            Input.OrderCutoffDate = existing.OrderCutoffDate;
            // Filled in even while cancelling is off, so switching it on only takes one tap.
            Input.FreeRefundDeadlineDate = existing.FreeRefundDeadlineDate ?? DefaultRefundDeadline(existing.Date, existing.OrderCutoffDate);
            Input.AllowFreeRefunds = existing.FreeRefundDeadlineDate.HasValue;
            Input.MaxTotalRolls = existing.MaxTotalRolls;
            Input.Location = existing.Location;
            Input.Instructions = existing.Instructions;
            Input.IsPublished = existing.IsPublished;
            Input.SendAnnouncement = false;

            Input.Products = SelectionsFrom(existing, keepSales: true);
        }
        else
        {
            await FillFromLastDateAsync(copy, date);
        }

        if (string.IsNullOrWhiteSpace(Input.EmailSubject) && Input.Date is { } d)
        {
            Input.EmailSubject = Announcement.For(Announcement.Subject, d);
            Input.EmailHeadline = Announcement.For(Announcement.Headline, d);
            Input.EmailBody = Announcement.Message;
        }

        return Page();
    }

    /// <summary>Starts a new date from an earlier one: same hours, lineup and limits, a week later. Sales are one-offs, so they aren't copied.</summary>
    private async Task FillFromLastDateAsync(int? copyId, DateOnly? wanted)
    {
        IQueryable<PickupDay> days = db.PickupDays.AsNoTracking().Include(d => d.Items);
        CopiedFrom = copyId is int id
            ? await days.FirstOrDefaultAsync(d => d.Id == id)
            : await days.OrderByDescending(d => d.Date).FirstOrDefaultAsync();
        DateOnly date = wanted is { } day && day >= Today && IsFree(day) ? day : await SuggestDateAsync(CopiedFrom?.Date);

        int cutoffGap = CopiedFrom is { OrderCutoffDate: { } lastCutoff } ? CopiedFrom.Date.DayNumber - lastCutoff.DayNumber : DefaultCutoffGap;
        DateOnly cutoff = NotBeforeToday(date.AddDays(-cutoffGap));

        Input.Date = date;
        Input.OrderCutoffDate = cutoff;
        Input.AllowFreeRefunds = CopiedFrom is null || CopiedFrom.FreeRefundDeadlineDate.HasValue;
        Input.FreeRefundDeadlineDate = cutoff;
        Input.Title = $"{Format.Weekday(date)} Bake";
        Input.SendAnnouncement = true;
        if (CopiedFrom is null)
        {
            Input.Location = await db.StoreSettings.Select(s => s.CommonPickupLocation).FirstOrDefaultAsync();
            Input.Instructions = await db.SiteCopy.Select(c => c.PickupInstructions).FirstOrDefaultAsync();
            Input.Products = CatalogProducts.Select(p => NewSelection(p, p.IsSuggestedFor(seasonDates, date, Today))).ToList();
            return;
        }

        (Input.StartTime, Input.EndTime) = PickupHours.Parse(CopiedFrom.PickupWindow);
        Input.MaxTotalRolls = CopiedFrom.MaxTotalRolls;
        Input.Location = CopiedFrom.Location;
        Input.Instructions = CopiedFrom.Instructions;
        Input.Products = SelectionsFrom(CopiedFrom, keepSales: false);
        foreach (ProductSelectionInput selection in Input.Products)
        {
            Product product = CatalogProducts.First(p => p.Id == selection.ProductId);
            // A bake that has just come into season joins on its own; one that is archived or out of season drops off.
            selection.Selected = product.IsSuggestedFor(seasonDates, date, Today) && (selection.Selected || product.IsSeasonal);
        }

        DateOnly NotBeforeToday(DateOnly day) => day < Today ? Today : day;
    }

    /// <summary>The same day as the last day to order.</summary>
    private static DateOnly DefaultRefundDeadline(DateOnly date, DateOnly? cutoff) => cutoff is { } last && last < date ? last : date;

    /// <summary>The same weekday as last time, on the next week that is free and leaves enough notice.</summary>
    private async Task<DateOnly> SuggestDateAsync(DateOnly? last)
    {
        DateOnly earliest = Today.AddDays(Math.Max(DefaultCutoffGap, await calendar.GetNoticeDaysAsync()));
        if (last is not { } day)
        {
            DateOnly saturday = earliest > Today.AddDays(7) ? earliest : Today.AddDays(7);
            while (saturday.DayOfWeek != DayOfWeek.Saturday || !IsFree(saturday))
            {
                saturday = saturday.AddDays(1);
            }

            return saturday;
        }

        do
        {
            day = day.AddDays(7);
        } while (day < earliest || !IsFree(day));

        return day;
    }

    private SeasonCalendar seasonDates = SeasonCalendar.Usual;

    private bool IsFree(DateOnly date) => !ExistingDates.Contains(date) && !DaysOff.Contains(date);

    /// <summary>A later year is a typing mistake.</summary>
    private const int LastYear = 2100;

    /// <summary>The date being edited as it is saved now, and the bakes on it. They stay when they go out of season.</summary>
    public DateOnly? SavedDate { get; private set; }

    public HashSet<int> SavedProductIds { get; private set; } = [];

    private static ProductSelectionInput NewSelection(Product product, bool selected) => new()
    {
        ProductId = product.Id,
        Selected = selected,
        RollingStartOverride = product.RollingPriceStartQuantity,
        RollingAdditionalPriceOverride = product.RollingAdditionalPriceCents / 100m
    };

    private List<ProductSelectionInput> SelectionsFrom(PickupDay day, bool keepSales)
    {
        Dictionary<int, PickupDayItem> byProduct = day.Items.ToDictionary(i => i.ProductId);
        return CatalogProducts.Select(product =>
        {
            ProductSelectionInput selection = NewSelection(product, byProduct.ContainsKey(product.Id));
            if (!byProduct.TryGetValue(product.Id, out PickupDayItem? item))
            {
                return selection;
            }

            selection.StockLimit = item.StockLimit;
            selection.MaxPerOrder = item.MaxPerOrder;
            selection.OnSale = keepSales && item.IsOnSale(product);
            selection.SalePrice = keepSales ? item.SalePriceCents / 100m : null;
            selection.VolumePricingMode = item.DisableRollingPricing ? "off"
                : item.RollingPriceStartQuantityOverride.HasValue || item.RollingAdditionalPriceCentsOverride.HasValue ? "custom"
                : "default";
            selection.RollingStartOverride = item.RollingPriceStartQuantityOverride ?? selection.RollingStartOverride;
            selection.RollingAdditionalPriceOverride =
                item.RollingAdditionalPriceCentsOverride / 100m ?? selection.RollingAdditionalPriceOverride;
            return selection;
        }).ToList();
    }

    /// <summary>Says under a bake's limits what customers can order with them, while they are typed.</summary>
    public async Task<IActionResult> OnGetAmountsAsync(int id)
    {
        int? Typed(string name) => int.TryParse(Request.Query.FirstOrDefault(q => q.Key.EndsWith("." + name, StringComparison.Ordinal)).Value, out int number) && number > 0 ? number : null;
        (int? stock, int? perOrder) = (Typed(nameof(ProductSelectionInput.StockLimit)), Typed(nameof(ProductSelectionInput.MaxPerOrder)));
        return await db.Products.FindAsync(id) is { } product
            ? Content(WrongLimit(product, stock, perOrder) ?? product.Amounts.InWords(stock, perOrder))
            : NotFound();
    }

    /// <summary>A bake's own limit has to sell out exactly. The most per order doesn't: orders stop at the last step before it.</summary>
    private static string? WrongLimit(Product product, int? stock, int? perOrder) =>
        product.Amounts.Most(stock, perOrder) == 0 ? product.Amounts.InWords(stock, perOrder)
        : stock is { } made && OrderAmounts.InsteadOfTotal(made, [new(product.Amounts, perOrder, null)]) is { } instead ? $"Orders can't add up to {made}. Make {instead}."
        : null;

    /// <summary>Puts a custom bake in the catalog and on this date, and keeps everything else that is typed. The date isn't saved yet.</summary>
    public async Task<IActionResult> OnPostAddBakeAsync(int request)
    {
        // The rest of the form may be half filled in; don't complain about it until it is saved.
        ModelState.Clear();
        if (await db.CustomRequests.SingleOrDefaultAsync(r => r.Id == request && r.RequestType == CustomRequestTypes.CustomBake) is not { } asked)
        {
            return NotFound();
        }

        // Pressed twice, it is still one bake.
        Product? bake = await db.Products.FindAsync(asked.CatalogProductId);
        if (bake is null)
        {
            (bake, Dictionary<string, string> problems) = await CustomBakes.AddToCatalogAsync(db, asked, Input.NewBakes.GetValueOrDefault(request) ?? new NewBakeInput());
            foreach ((string box, string problem) in problems)
            {
                ModelState.AddModelError($"Input.NewBakes[{request}].{box}", problem);
            }
        }

        if (bake is not null && Input.Products.All(p => p.ProductId != bake.Id))
        {
            Input.Products.Add(NewSelection(bake, selected: true));
        }

        AddingBakeFor = request;
        await LoadContextAsync(Input.Id);
        return Page();
    }

    /// <summary>Says under the day's total when the chosen bakes can't add up to it, while it is typed.</summary>
    public async Task<IActionResult> OnPostTotalAsync()
    {
        Dictionary<int, Product> catalog = await db.Products.AsNoTracking().ToDictionaryAsync(p => p.Id);
        return Content(WrongTotal(Selected(catalog), catalog) ?? string.Empty);
    }

    private string? WrongTotal(IEnumerable<ProductSelectionInput> chosen, Dictionary<int, Product> catalog) =>
        Input.MaxTotalRolls is > 0 and <= 5000 and var total &&
        OrderAmounts.InsteadOfTotal(total, chosen.Select(s => new OrderAmounts.Offered(
            catalog[s.ProductId].Amounts, s.MaxPerOrder is > 0 ? s.MaxPerOrder : null, s.StockLimit is > 0 ? s.StockLimit : null)).ToList()) is { } instead
            ? $"Orders of these bakes can't add up to {total}. Make {instead}."
            : null;

    /// <summary>Picks the last day to order when it's left empty. Without one, people could order until midnight on the pickup day itself.</summary>
    private bool FillCutoff()
    {
        if (Input.OrderCutoffDate is not null || Input.Date is not { } date)
        {
            return false;
        }

        // A day that's over keeps its own date. Otherwise the usual days before, but never one that has gone by.
        int daysBefore = Math.Min(DefaultCutoffGap, date.DayNumber - Today.DayNumber);
        Input.OrderCutoffDate = date.AddDays(-Math.Max(0, daysBefore));
        return true;
    }

    public async Task<IActionResult> OnPostAsync()
    {
        await LoadContextAsync(Input.Id);

        if (!Input.AllowFreeRefunds)
        {
            Input.FreeRefundDeadlineDate = null;
        }

        bool filledCutoff = FillCutoff();

        bool filledRefundDeadline = Input.AllowFreeRefunds && Input.FreeRefundDeadlineDate is null && Input.Date.HasValue;
        if (filledRefundDeadline)
        {
            Input.FreeRefundDeadlineDate = DefaultRefundDeadline(Input.Date!.Value, Input.OrderCutoffDate);
        }

        if (Input.Date is null)
        {
            ModelState.AddModelError("Input.Date", "Choose a pickup date.");
        }
        else
        {
            if (Input.Date != SavedDate && Input.Date.Value < Today)
            {
                ModelState.AddModelError("Input.Date", "Pickup date cannot be in the past.");
            }
            else if (Input.Date.Value.Year > LastYear)
            {
                ModelState.AddModelError("Input.Date", "Check the year.");
            }

            bool duplicate = await db.PickupDays.AnyAsync(d =>
                d.Date == Input.Date.Value && (!Input.Id.HasValue || d.Id != Input.Id.Value));
            if (duplicate)
            {
                ModelState.AddModelError("Input.Date", "You already have a pickup on that day. Edit that one instead.");
            }

            if (Input.Date != SavedDate && DaysOff.Contains(Input.Date.Value))
            {
                ModelState.AddModelError("Input.Date", $"{Format.LongDate(Input.Date.Value)} is a day off. Pick another day, or reopen it on the calendar first.");
            }

            if (Input.Id is int movingId)
            {
                DateOnly? oldDate = await db.PickupDays.Where(d => d.Id == movingId).Select(d => (DateOnly?)d.Date).FirstOrDefaultAsync();
                if (oldDate is null)
                {
                    return NotFound();
                }

                // Orders belong to a day, so moving the date would strand them on the old one.
                int paid = oldDate == Input.Date
                    ? 0
                    : (await Handover.DatesAsync(db.Orders.Where(o => o.PickupDate == oldDate && o.PaymentStatus == PaymentStatuses.Paid))).Count;
                if (paid > 0)
                {
                    ModelState.AddModelError(
                        "Input.Date",
                        $"{paid} paid order{(paid == 1 ? " is" : "s are")} already booked for {Format.LongDate(oldDate.Value)}, so the day can't move. Everything else can change.");
                }
                else if (oldDate != Input.Date && await PickupDatesModel.WhyBusyAsync(db, oldDate.Value) is { } busy)
                {
                    ModelState.AddModelError("Input.Date", busy);
                }
            }

            if (Input.OrderCutoffDate is { } cutoff && cutoff > Input.Date.Value)
            {
                ModelState.AddModelError("Input.OrderCutoffDate", "The last day to order must be on or before the pickup day.");
            }

            if (Input.FreeRefundDeadlineDate is { } refundDeadline)
            {
                if (refundDeadline > Input.Date.Value)
                {
                    ModelState.AddModelError("Input.FreeRefundDeadlineDate", "The last day to cancel must be on or before the pickup day.");
                }
                else if (Input.OrderCutoffDate is { } cutoffDate && refundDeadline > cutoffDate)
                {
                    ModelState.AddModelError("Input.FreeRefundDeadlineDate", "The last day to cancel must be on or before the last day to order.");
                }
            }
        }

        if (PickupHours.EndTooSoon(Input.StartTime, Input.EndTime))
        {
            ModelState.AddModelError("Input.EndTime", PickupHours.EndsTooSoon);
        }

        Dictionary<int, Product> catalogById = CatalogProducts.ToDictionary(p => p.Id);
        List<ProductSelectionInput> selectedItems = Selected(catalogById);

        if (selectedItems.Count == 0)
        {
            ModelState.AddModelError(string.Empty, "Tap at least one bake to put on the lineup.");
        }

        if (WrongTotal(selectedItems, catalogById) is { } wrongTotal)
        {
            ModelState.AddModelError("Input.MaxTotalRolls", wrongTotal);
        }

        foreach (ProductSelectionInput sel in selectedItems)
        {
            Product product = catalogById[sel.ProductId];
            if (sel.StockLimit is <= 0)
            {
                ModelState.AddModelError(string.Empty, $"{product.Name}: how many you can make must be at least 1, or blank for no limit.");
            }
            else if (Input.MaxTotalRolls is > 0 && sel.StockLimit > Input.MaxTotalRolls)
            {
                // Often copied from a bigger day. No bake can sell more than the day, so there is nothing to ask.
                sel.StockLimit = Input.MaxTotalRolls;
            }

            if (sel.MaxPerOrder is < 1)
            {
                ModelState.AddModelError(string.Empty, $"{product.Name}: the most one customer can buy must be at least 1, or blank for no limit.");
            }

            // The day's own total is checked below, with every bake that can fill it.
            int? ownLimit = sel.StockLimit == Input.MaxTotalRolls ? null : sel.StockLimit;
            if (sel is { StockLimit: null or > 0, MaxPerOrder: null or > 0 } && WrongLimit(product, ownLimit, sel.MaxPerOrder) is { } wrongLimit)
            {
                ModelState.AddModelError(string.Empty, $"{product.Name}: {char.ToLowerInvariant(wrongLimit[0])}{wrongLimit[1..]}");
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
                    int saleCents = Format.Cents(sel.SalePrice)!.Value;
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
                    ModelState.AddModelError(string.Empty, $"{product.Name}: fill in both parts of the bulk price.");
                }
                else
                {
                    int extraCents = Format.Cents(sel.RollingAdditionalPriceOverride)!.Value;
                    if (extraCents >= effectivePriceCents)
                    {
                        ModelState.AddModelError(string.Empty, $"{product.Name}: the bulk price must be lower than {Format.Money(effectivePriceCents)}.");
                    }
                }
            }
        }

        if (Input.SendAnnouncement && string.IsNullOrWhiteSpace(Input.EmailSubject))
        {
            ModelState.AddModelError("Input.EmailSubject", "The email needs a subject line.");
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
                ModelState.AddModelError("Input.UploadedHeroImage", "Choose your photo again. It can't be kept until the rest is fixed.");
            }

            return Page();
        }

        PickupDay pickupDay;
        string successMsg;
        List<DateOnly> opened = [];
        bool detailsChanged = false;
        if (Input.Id is int existingId)
        {
            pickupDay = await db.PickupDays.Include(d => d.Items).FirstAsync(d => d.Id == existingId);
            // A bake without a price isn't on the form. It keeps its place for when it comes back.
            foreach (PickupDayItem item in pickupDay.Items.Where(i => catalogById.ContainsKey(i.ProductId)).ToList())
            {
                pickupDay.Items.Remove(item);
                db.PickupDayItems.Remove(item);
            }

            var before = (pickupDay.PickupWindow, pickupDay.Location, pickupDay.Instructions);
            Apply(pickupDay, Input.Date!.Value, selectedItems, catalogById);
            if (before.PickupWindow != pickupDay.PickupWindow && before.PickupWindow is not null)
            {
                // Custom orders for the day that had the day's hours move with it.
                await db.CustomRequests
                    .Where(r => r.ApprovedPickupDate == pickupDay.Date && r.ApprovedPickupWindow == before.PickupWindow && r.ApprovedPickupLocation == null)
                    .ExecuteUpdateAsync(s => s.SetProperty(r => r.ApprovedPickupWindow, pickupDay.PickupWindow));
            }

            detailsChanged = before != (pickupDay.PickupWindow, pickupDay.Location, pickupDay.Instructions);
            successMsg = $"Saved {Format.LongDate(pickupDay.Date)}.";
        }
        else
        {
            (pickupDay, opened, successMsg) = await AddDatesAsync(selectedItems, catalogById);
        }

        List<string> outOfSeason = selectedItems.Select(i => catalogById[i.ProductId]).Where(p => !seasonDates.Includes(p, pickupDay.Date)).Select(p => p.Name).ToList();
        if (outOfSeason.Count > 0)
        {
            successMsg += $" Out of season that day, so sold without a season label: {string.Join(", ", outOfSeason)}.";
        }

        if (filledCutoff)
        {
            successMsg += $" The last day to order is {Format.ShortDate(pickupDay.OrderCutoffDate!.Value)}.";
        }

        if (filledRefundDeadline)
        {
            successMsg += $" Customers can cancel until {Format.ShortDate(pickupDay.FreeRefundDeadlineDate!.Value)}.";
        }

        await db.SaveChangesAsync();
        if (IsEditing && await new PickupScheduleService(db, calendar).GetPickupDayAsync(pickupDay.Date, includeUnpublished: true) is { } sold)
        {
            if (sold.TotalReserved > pickupDay.MaxTotalRolls)
            {
                successMsg += $" {sold.TotalReserved} are already sold, so nobody else can order.";
            }

            foreach (PickupDayItemSnapshot over in sold.Items.Where(i => i.ReservedQuantity > i.Item.StockLimit))
            {
                successMsg += $" {over.Product.Name}: {over.ReservedQuantity} are already sold, more than its limit.";
            }
        }

        if (detailsChanged && Input.TellCustomers && PaidOrders > 0)
        {
            (int told, int waiting) = await notifications.SendPickupChangedAsync(pickupDay.Date);
            successMsg += told == waiting
                ? $" Emailed the new pickup details to {Format.Count(told, "customer")}."
                : $" The new pickup details reached {told} of {waiting} customers. Message the others from Orders.";
        }

        if (!IsEditing && pickupDay.IsPublished && Input.ClearNextOrderTally)
        {
            DateTimeOffset now = clock.GetUtcNow();
            int cleared = await BakeRequests.ForNextDate(db)
                .ExecuteUpdateAsync(s => s.SetProperty(r => r.ArchivedAt, now));
            if (cleared > 0)
            {
                successMsg += $" {Format.Count(cleared, "bake request")} cleared.";
            }
        }

        if (Input.SendAnnouncement && pickupDay.IsPublished && await shop.WhyNotAsync(pickupDay.Date) is { } why)
        {
            TempData.Error(successMsg + $" The email wasn't sent, because {why}.");
        }
        else if (Input.SendAnnouncement && pickupDay.IsPublished)
        {
            Input.SelectedHeroImage = uploadedHeroPath ?? Input.SelectedHeroImage;
            CampaignSendResult result = await broadcast.SendCampaignAsync(BuildDraft(opened.Skip(1).ToList()) with { PickupDayId = pickupDay.Id }, SearchEngineController.Origin(Request));
            if (result.IsDone || result.Campaign.RecipientCount == 0)
            {
                TempData.Success($"{successMsg} {result.InWords}");
            }
            else
            {
                TempData.Error($"{successMsg} {result.InWords}");
            }
        }
        else
        {
            TempData.Success(successMsg);
        }

        return RedirectToPage("/Owner/PickupDates");
    }

    /// <summary>The announcement with what is on the page now, saved or not.</summary>
    public async Task<IActionResult> OnPostPreviewAsync()
    {
        await LoadContextAsync(Input.Id);
        FillCutoff();
        PickupDaySnapshot? planned = null;
        List<DateOnly> moreDates = [];
        if (Input.Date is { } date)
        {
            Dictionary<int, Product> catalog = CatalogProducts.ToDictionary(p => p.Id);
            var day = new PickupDay();
            Apply(day, date, Selected(catalog), catalog);
            moreDates = Weeks(date, Selected(catalog), catalog).Open.Skip(1).Select(o => o.Date).ToList();
            day.Items.ForEach(item => item.Product = catalog[item.ProductId]);
            planned = await new PickupScheduleService(db, calendar).PlannedAsync(day);
        }

        return new JsonResult(await broadcast.PreviewAsync(BuildDraft(moreDates), SearchEngineController.Origin(Request), planned));
    }

    private List<ProductSelectionInput> Selected(Dictionary<int, Product> catalog) => Input.Products
        .Where(p => p.Selected && catalog.ContainsKey(p.ProductId))
        .DistinctBy(p => p.ProductId)
        .ToList();

    /// <param name="moreDates">The later dates opened with the chosen one.</param>
    private EmailDraft BuildDraft(IReadOnlyList<DateOnly> moreDates)
    {
        if (Input.Date is { } day)
        {
            bool many = moreDates.Count > 0;
            Input.EmailSubject = Announcement.Match(Input.EmailSubject, Announcement.Subject, Announcement.SubjectForMany, day, many);
            Input.EmailHeadline = Announcement.Match(Input.EmailHeadline, Announcement.Headline, Announcement.HeadlineForMany, day, many);
            Input.EmailBody = Announcement.Match(Input.EmailBody, Announcement.Message, Announcement.MessageForMany, day, many);
        }

        return new EmailDraft(
            Subject: Input.EmailSubject?.Trim() ?? string.Empty,
            Headline: Input.EmailHeadline.TrimToNull() ?? Input.EmailSubject?.Trim() ?? string.Empty,
            MessageBody: Input.EmailBody ?? string.Empty,
            HeroImagePath: Input.SelectedHeroImage.TrimToNull(),
            CtaLabel: Input.EmailCtaLabel.TrimToNull(),
            IncludeMenu: Input.EmailIncludeMenu,
            IncludePickupInfo: Input.EmailIncludePickupInfo) { MoreDates = moreDates };
    }

    /// <summary>The chosen day and its weekly repeats, each with its lineup, and the weeks left out because they are taken, off, or have nothing to sell. A bake whose season ends drops off; one the owner added out of season stays.</summary>
    private (List<(DateOnly Date, List<ProductSelectionInput> Lineup)> Open, List<DateOnly> Skipped) Weeks(
        DateOnly first, List<ProductSelectionInput> items, Dictionary<int, Product> catalog)
    {
        var open = new List<(DateOnly, List<ProductSelectionInput>)>();
        var skipped = new List<DateOnly>();
        for (int week = 0; week < (IsEditing ? 1 : Math.Clamp(Input.WeeksInARow ?? 1, 1, MostWeeks)); week++)
        {
            DateOnly date = first.AddDays(week * 7);
            List<ProductSelectionInput> lineup = items
                .Where(i => seasonDates.Includes(catalog[i.ProductId], date) || !seasonDates.Includes(catalog[i.ProductId], first))
                .ToList();
            if (week > 0 && (!IsFree(date) || lineup.Count == 0))
            {
                skipped.Add(date);
            }
            else
            {
                open.Add((date, lineup));
            }
        }

        return (open, skipped);
    }

    /// <summary>Adds the chosen day and any weekly repeats.</summary>
    private async Task<(PickupDay First, List<DateOnly> Opened, string Message)> AddDatesAsync(List<ProductSelectionInput> items, Dictionary<int, Product> catalog)
    {
        PickupDay? first = null;
        (List<(DateOnly Date, List<ProductSelectionInput> Lineup)> open, List<DateOnly> skipped) = Weeks(Input.Date!.Value, items, catalog);
        List<DateOnly> opened = open.Select(o => o.Date).ToList();
        foreach ((DateOnly date, List<ProductSelectionInput> lineup) in open)
        {
            var day = new PickupDay { CreatedAt = clock.GetUtcNow() };
            Apply(day, date, lineup, catalog);
            db.PickupDays.Add(day);
            first ??= day;
        }

        await db.SaveChangesAsync();
        string verb = !Input.IsPublished ? "is saved but hidden"
            : (await calendar.GetOrderPauseAsync()).IsPaused ? "is saved, and opens once you stop pausing orders"
            : await PickupDatesModel.StatusNowAsync(db, calendar, first!) is { } problem ? $"is saved, but nobody can order for it yet: {problem}"
            : "is open for orders";
        string message = opened.Count == 1
            ? $"{Format.LongDate(opened[0])} {verb}."
            : $"{opened.Count} pickup dates added: {string.Join(", ", opened.Select(Format.Day))}.";
        if (skipped.Count > 0)
        {
            message += $" Skipped {string.Join(", ", skipped.Select(Format.Day))} (already taken, a day off, or nothing in season).";
        }

        return (first!, opened, message);
    }

    private void Apply(PickupDay day, DateOnly date, List<ProductSelectionInput> items, Dictionary<int, Product> catalog)
    {
        int shift = date.DayNumber - Input.Date!.Value.DayNumber;
        day.Date = date;
        day.Title = Input.Title.TrimToNull();
        day.PickupWindow = PickupHours.Between(Input.StartTime, Input.EndTime) ?? Input.PickupWindow.TrimToNull();
        day.OrderCutoffDate = Input.OrderCutoffDate?.AddDays(shift);
        day.FreeRefundDeadlineDate = Input.FreeRefundDeadlineDate?.AddDays(shift);
        if (day.OrderCutoffDate >= Today && !day.OrdersClosedManually)
        {
            day.CutoffNotificationSentAt = null; // People can order again, so the final count comes again too.
        }

        day.MaxTotalRolls = Input.MaxTotalRolls;
        day.Location = Input.Location?.Trim() ?? string.Empty;
        day.Instructions = Input.Instructions?.Trim() ?? string.Empty;
        day.IsPublished = Input.IsPublished;
        for (int i = 0; i < items.Count; i++)
        {
            ProductSelectionInput item = items[i];
            bool customRolling = string.Equals(item.VolumePricingMode, "custom", StringComparison.OrdinalIgnoreCase);
            day.Items.Add(new PickupDayItem
            {
                ProductId = item.ProductId,
                StockLimit = item.StockLimit,
                MaxPerOrder = item.MaxPerOrder,
                SalePriceCents = item.OnSale ? Format.Cents(item.SalePrice) : null,
                DisableRollingPricing = string.Equals(item.VolumePricingMode, "off", StringComparison.OrdinalIgnoreCase),
                RollingPriceStartQuantityOverride = customRolling ? item.RollingStartOverride : null,
                RollingAdditionalPriceCentsOverride = customRolling ? Format.Cents(item.RollingAdditionalPriceOverride) : null,
                SortOrder = i
            });
        }
    }

    private async Task LoadContextAsync(int? editingId)
    {
        Today = calendar.Today;
        CatalogProducts = await db.Products.AsNoTracking()
            .Where(p => p.PriceCents > 0)
            .InMenuOrder()
            .ToListAsync();

        var existing = await db.PickupDays.AsNoTracking()
            .Where(d => d.Date >= Today && (!editingId.HasValue || d.Id != editingId.Value))
            .OrderBy(d => d.Date)
            .Select(d => new { d.Date, d.Id })
            .ToListAsync();
        ExistingDates = existing.Select(d => d.Date).ToList();
        ExistingIds = existing.Select(d => d.Id).ToList();

        if (editingId is { } editing)
        {
            SavedDate = await db.PickupDays.Where(d => d.Id == editing).Select(d => (DateOnly?)d.Date).FirstOrDefaultAsync();
            PaidOrders = SavedDate is { } saved ? (await notifications.AffectedByPickupChangeAsync(saved)).Count : 0;
            SavedProductIds = [.. await db.PickupDayItems.Where(i => i.PickupDayId == editing).Select(i => i.ProductId).ToListAsync()];
        }

        DaysOff = await calendar.UpcomingBlockedDatesAsync();
        seasonDates = await calendar.GetSeasonsAsync();
        SeasonRanges = Seasons.All
            .SelectMany(season =>
            {
                SeasonDates next = seasonDates.CurrentOrNext(season, Today);
                return new[] { next, seasonDates.CurrentOrNext(season, next.End.AddDays(1)) }.Select(dates => (dates.Start, dates.End, season.Key));
            })
            .ToList();

        SubscriberCount = await broadcast.GetActiveSubscriberCountAsync();

        Requests = await BakeRequests.ForNextDateAsync(db);
        CustomBakesAsked = await CustomBakes.Waiting(db, editingId).AsNoTracking().OrderBy(r => r.Id).ToListAsync();
    }
}
