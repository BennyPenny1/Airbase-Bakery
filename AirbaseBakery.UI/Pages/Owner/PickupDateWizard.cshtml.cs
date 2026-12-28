using AirbaseBakery.UI.Controllers;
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

/// <summary>Opens a pickup date for orders. A new date starts as a copy of the last one, so most of the time only the day changes.</summary>
public class PickupDateWizardModel(
    StoreDbContext db,
    StoreCalendar calendar,
    PickupBroadcastService broadcast,
    ImageUploads images,
    OrderNotifications notifications,
    TimeProvider clock) : PageModel
{
    private const int DefaultCutoffGap = 2;
    public static readonly IReadOnlyList<(string Value, string Label)> TimeSlots = BuildTimeSlots();

    /// <summary>The half-hour choices, plus the saved time when it falls between them.</summary>
    public static IEnumerable<(string Value, string Label)> SlotsIncluding(string? time) =>
        TimeSlots.Any(slot => slot.Value == time) ||
        !TimeOnly.TryParseExact(time, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out TimeOnly saved)
            ? TimeSlots
            : TimeSlots.Append((time!, saved.ToString("h:mm tt", CultureInfo.GetCultureInfo("en-US")))).OrderBy(slot => slot.Item1);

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

    public static (string Start, string End) ParseWindow(string? window)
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

    /// <summary>The bakes that can go on a lineup. Archived ones never sell, so they are left out.</summary>
    public List<Product> CatalogProducts { get; private set; } = [];
    public List<PhotoChoice> AvailablePhotos { get; private set; } = [];
    public List<DateOnly> ExistingDates { get; private set; } = [];
    public List<int> ExistingIds { get; private set; } = [];
    public List<DateOnly> DaysOff { get; private set; } = [];

    /// <summary>The earlier date a new one was filled in from.</summary>
    public PickupDay? CopiedFrom { get; private set; }

    /// <summary>When each season runs over the next year, so out-of-season bakes can be left out as the day changes.</summary>
    public IReadOnlyList<(DateOnly Start, DateOnly End, string Key)> SeasonRanges { get; private set; } = [];

    public List<DateOnly> QuickDateSuggestions { get; private set; } = [];
    public DateOnly Today { get; private set; }
    public int SubscriberCount { get; private set; }
    public bool EmailConfigured => broadcast.IsEmailConfigured;
    public bool IsEditing => Input.Id.HasValue;
    public List<NextOrderRequest> ActiveDemandRequests { get; private set; } = [];
    public Dictionary<int, (int TotalRolls, int RequesterCount)> DemandByProductId { get; private set; } = [];
    public List<(string ProductName, int TotalRolls, int RequesterCount)> DemandSummary { get; private set; } = [];

    /// <summary>People who already paid for the day being edited and still have to collect.</summary>
    public int PaidOrders { get; private set; }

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

        [Range(1, 5000, ErrorMessage = "How many you can make must be between 1 and 5000, or blank for no limit.")]
        public int? MaxTotalRolls { get; set; }

        /// <summary>How many more weeks to open the same day, with the same setup.</summary>
        [Range(0, 11)]
        public int RepeatWeeks { get; set; }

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

            (string start, string end) = ParseWindow(existing.PickupWindow);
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
            string dayStr = $"{Format.Weekday(d)}, {Format.MonthDay(d)}";
            Input.EmailSubject = $"Fresh cinnamon rolls open for pickup — {dayStr}!";
            Input.EmailHeadline = $"{dayStr} Bake Is Open";
            Input.EmailBody = "I'm warming up the oven for our next pickup! Quantities are limited for each bake, so reserve your box early.";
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

        (Input.StartTime, Input.EndTime) = ParseWindow(CopiedFrom.PickupWindow);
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
            return QuickDateSuggestions.Count > 0 ? QuickDateSuggestions.OrderBy(d => d.DayOfWeek != DayOfWeek.Saturday).First() : earliest.AddDays(DefaultCutoffGap);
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

    public async Task<IActionResult> OnPostAsync()
    {
        await LoadContextAsync(Input.Id);

        if (!Input.AllowFreeRefunds)
        {
            Input.FreeRefundDeadlineDate = null;
        }

        bool filledCutoff = Input.OrderCutoffDate is null && Input.Date.HasValue;
        if (filledCutoff)
        {
            // Without one, people could order until midnight on the pickup day itself.
            DateOnly usual = Input.Date!.Value.AddDays(-DefaultCutoffGap);
            Input.OrderCutoffDate = usual >= Today ? usual : Input.Date.Value < Today ? Input.Date.Value : Today;
        }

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

        if (TimeOnly.TryParseExact(Input.StartTime, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out TimeOnly st) &&
            TimeOnly.TryParseExact(Input.EndTime, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out TimeOnly et) &&
            et <= st)
        {
            ModelState.AddModelError("Input.EndTime", "Pickup has to end after it starts.");
        }

        Dictionary<int, Product> catalogById = CatalogProducts.ToDictionary(p => p.Id);
        List<ProductSelectionInput> selectedItems = Input.Products
            .Where(p => p.Selected && catalogById.ContainsKey(p.ProductId))
            .DistinctBy(p => p.ProductId)
            .ToList();

        if (selectedItems.Count == 0)
        {
            ModelState.AddModelError(string.Empty, "Tap at least one bake to put on the lineup.");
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

            if (product.MinimumQuantity > 1 && (sel.MaxPerOrder is > 0 and var perCustomer && perCustomer < product.MinimumQuantity || sel.StockLimit is > 0 and var canMake && canMake < product.MinimumQuantity))
            {
                ModelState.AddModelError(string.Empty, $"{product.Name}: the smallest order is {BakeCount.Of(product.MinimumQuantity, product.Type)}, so nobody could buy it with that limit.");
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
                    int saleCents = Cents(sel.SalePrice)!.Value;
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
                    ModelState.AddModelError(string.Empty, $"{product.Name}: fill in both parts of the bulk price, or choose the usual price.");
                }
                else
                {
                    int extraCents = Cents(sel.RollingAdditionalPriceOverride)!.Value;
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
            (pickupDay, successMsg) = await AddDatesAsync(selectedItems, catalogById);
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
            int cleared = await db.NextOrderRequests
                .Where(r => r.ArchivedAt == null && r.TargetPickupDayId == null)
                .ExecuteUpdateAsync(s => s.SetProperty(r => r.ArchivedAt, now));
            if (cleared > 0)
            {
                successMsg += $" {Format.Count(cleared, "bake request")} cleared.";
            }
        }

        if (Input.SendAnnouncement && pickupDay.IsPublished &&
            await new PickupScheduleService(db, calendar).GetPickupDayAsync(pickupDay.Date) is not { IsOrderable: true } || Input.SendAnnouncement && pickupDay.IsPublished && (await calendar.GetOrderPauseAsync()).IsPaused)
        {
            TempData.Error(successMsg + " The email wasn't sent, because nobody can order for that date right now.");
        }
        else if (Input.SendAnnouncement && pickupDay.IsPublished)
        {
            string? heroPath = uploadedHeroPath ?? Input.SelectedHeroImage.TrimToNull();
            string origin = SearchEngineController.Origin(Request);
            var draft = new EmailDraft(
                Subject: Input.EmailSubject!.Trim(),
                Headline: Input.EmailHeadline.TrimToNull() ?? Input.EmailSubject.Trim(),
                MessageBody: Input.EmailBody ?? string.Empty,
                PickupDayId: pickupDay.Id,
                HeroImagePath: heroPath,
                CtaLabel: Input.EmailCtaLabel.TrimToNull() ?? "Reserve yours",
                IncludeMenu: Input.EmailIncludeMenu,
                IncludePickupInfo: Input.EmailIncludePickupInfo);

            CampaignSendResult result = await broadcast.SendCampaignAsync(draft, origin);
            if (!result.EmailConfigured)
            {
                TempData.Success(successMsg + " Email isn't set up yet, so the announcement was saved in Notifications instead of sent.");
            }
            else if (result.Campaign.RecipientCount == 0 && result.Campaign.PhoneCount > 0)
            {
                TempData.Success(successMsg + $" It went to {Format.Count(result.Campaign.PhoneCount.Value, "phone")}. Nobody has signed up for emails yet.");
            }
            else if (result.Campaign.RecipientCount == 0)
            {
                TempData.Success(successMsg + " No active subscribers yet, so no emails were sent.");
            }
            else if (result.Campaign.FailedCount > 0)
            {
                TempData.Error(successMsg + $" The email reached {result.Campaign.SentCount} of {result.Campaign.RecipientCount} subscribers. Send it to the rest from Notifications.");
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

    /// <summary>Adds the chosen day and any weekly repeats, leaving out weeks that are taken, off, or have nothing to sell. A bake whose season ends drops off; one the owner added out of season stays.</summary>
    private async Task<(PickupDay First, string Message)> AddDatesAsync(List<ProductSelectionInput> items, Dictionary<int, Product> catalog)
    {
        PickupDay? first = null;
        var opened = new List<DateOnly>();
        var skipped = new List<DateOnly>();
        for (int week = 0; week <= Input.RepeatWeeks; week++)
        {
            DateOnly date = Input.Date!.Value.AddDays(week * 7);
            List<ProductSelectionInput> lineup = items
                .Where(i => seasonDates.Includes(catalog[i.ProductId], date) || !seasonDates.Includes(catalog[i.ProductId], Input.Date!.Value))
                .ToList();
            if (week > 0 && (!IsFree(date) || lineup.Count == 0))
            {
                skipped.Add(date);
                continue;
            }

            var day = new PickupDay { CreatedAt = clock.GetUtcNow() };
            Apply(day, date, lineup, catalog);
            db.PickupDays.Add(day);
            first ??= day;
            opened.Add(date);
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

        return (first!, message);
    }

    private void Apply(PickupDay day, DateOnly date, List<ProductSelectionInput> items, Dictionary<int, Product> catalog)
    {
        int shift = date.DayNumber - Input.Date!.Value.DayNumber;
        day.Date = date;
        day.Title = Input.Title.TrimToNull();
        day.PickupWindow = FormatWindow(Input.StartTime, Input.EndTime, Input.PickupWindow);
        day.OrderCutoffDate = Input.OrderCutoffDate?.AddDays(shift);
        day.FreeRefundDeadlineDate = Input.FreeRefundDeadlineDate?.AddDays(shift);
        if (day.OrderCutoffDate >= Today && !day.OrdersClosedManually)
        {
            day.CutoffNotificationSentAt = null; // People can order again, so the final count comes again too.
        }

        day.MaxTotalRolls = Input.MaxTotalRolls;
        day.Location = Input.Location!.Trim();
        day.Instructions = Input.Instructions!.Trim();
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
                SalePriceCents = item.OnSale ? Cents(item.SalePrice) : null,
                DisableRollingPricing = string.Equals(item.VolumePricingMode, "off", StringComparison.OrdinalIgnoreCase),
                RollingPriceStartQuantityOverride = customRolling ? item.RollingStartOverride : null,
                RollingAdditionalPriceCentsOverride = customRolling ? Cents(item.RollingAdditionalPriceOverride) : null,
                SortOrder = i
            });
        }
    }

    private static int? Cents(decimal? dollars) =>
        dollars is { } amount ? (int)Math.Round(amount * 100m, MidpointRounding.AwayFromZero) : null;

    private async Task LoadContextAsync(int? editingId)
    {
        Today = calendar.Today;
        CatalogProducts = await db.Products.AsNoTracking()
            .Where(p => p.PriceCents > 0)
            .OrderBy(p => p.DisplayOrder ?? int.MaxValue)
            .ThenBy(p => p.Name)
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
            PaidOrders = await db.Orders.CountAsync(o =>
                o.PaymentStatus == PaymentStatuses.Paid && FulfillmentStatuses.Open.Contains(o.FulfillmentStatus) &&
                db.PickupDays.Any(d => d.Id == editing && d.Date == o.PickupDate));
            SavedDate = await db.PickupDays.Where(d => d.Id == editing).Select(d => (DateOnly?)d.Date).FirstOrDefaultAsync();
            SavedProductIds = [.. await db.PickupDayItems.Where(i => i.PickupDayId == editing).Select(i => i.ProductId).ToListAsync()];
        }

        DaysOff = await calendar.UpcomingBlockedDatesAsync();
        QuickDateSuggestions = Enumerable.Range(7, 36)
            .Select(Today.AddDays)
            .Where(day => day.DayOfWeek is DayOfWeek.Friday or DayOfWeek.Saturday or DayOfWeek.Sunday && IsFree(day))
            .Take(6)
            .ToList();
        seasonDates = await calendar.GetSeasonsAsync();
        SeasonRanges = Seasons.All
            .SelectMany(season =>
            {
                SeasonDates next = seasonDates.CurrentOrNext(season, Today);
                return new[] { next, seasonDates.CurrentOrNext(season, next.End.AddDays(1)) }.Select(dates => (dates.Start, dates.End, season.Key));
            })
            .ToList();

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
}
