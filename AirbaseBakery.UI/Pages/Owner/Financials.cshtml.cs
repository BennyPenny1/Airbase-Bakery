using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Text;
using System.Text.Json;
using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Services;
using AirbaseBakery.UI.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.UI.Pages.Owner;

public class FinancialsModel(StoreDbContext db, StoreCalendar calendar, TimeProvider clock) : PageModel
{
    public const string RangeAll = "all";
    public const string RangeYtd = "ytd";
    public const string Range12M = "12m";
    public const string Range90D = "90d";
    public const string Range30D = "30d";
    public const string RangeMonth = "month";
    public const string RangeCustom = "custom";

    [BindProperty(SupportsGet = true)]
    public string? Range { get; set; } = RangeAll;

    [BindProperty(SupportsGet = true)]
    public DateOnly? From { get; set; }

    [BindProperty(SupportsGet = true)]
    public DateOnly? To { get; set; }

    [BindProperty]
    public PurchaseInput Input { get; set; } = new();

    [BindProperty]
    public QuickPaymentInput QuickPayment { get; set; } = new();

    public DateOnly Today { get; private set; }

    /// <summary>The dates the page covers, for the two date boxes, whichever way they were chosen.</summary>
    public DateOnly? ShownFrom { get; private set; }
    public DateOnly ShownTo { get; private set; }
    public string ActiveRangeLabel { get; private set; } = "All time";

    // Permanent lifetime totals (never filtered out)
    public long LifetimeRevenue { get; private set; }
    public long LifetimeNet { get; private set; }
    public int LifetimeRollsSold { get; private set; }
    public int LifetimeTransactionCount { get; private set; }

    // Filtered range KPIs
    public long OnlineRevenue { get; private set; }
    public long RecordedRevenue { get; private set; }
    public long TotalSales => OnlineRevenue + RecordedRevenue;
    public long BakeCosts => Products.Sum(p => p.CostCents);
    public long OtherExpenses => Purchases.Where(p => !p.IncludedInBakeCosts).Sum(p => p.AmountCents);

    /// <summary>Money that promos took off. It was never paid, so it isn't in the sales above.</summary>
    public long PromoDiscounts { get; private set; }

    /// <summary>What loyalty rewards took off or cost. Counted apart from promos.</summary>
    public long RewardCosts { get; private set; }

    /// <summary>What gifts that aren't on the menu cost.</summary>
    public long GiftCosts { get; private set; }

    public long EstimatedNet => TotalSales - BakeCosts - OtherExpenses - GiftCosts;
    public decimal NetMarginPercent => TotalSales > 0 ? Math.Round(EstimatedNet * 100m / TotalSales, 1) : 0m;
    public int OrdersMissingCosts { get; private set; }
    public int PaymentsMissingCosts { get; private set; }
    public int OrderCount { get; private set; }
    public long AverageOrderValue => OrderCount > 0 ? TotalSales / OrderCount : 0;

    public List<Purchase> Purchases { get; private set; } = [];
    public List<ProductMargin> Products { get; private set; } = [];

    /// <summary>The theme color itself, then a little lighter, a little darker, lighter still and darker still.</summary>
    private static readonly string[] FlowShades = ["100%, var(--color-surface)", "74%, var(--color-surface)", "72%, black", "50%, var(--color-surface)", "48%, black"];

    /// <summary>
    /// Money flow colors take turns between the theme's main and accent color, each time in another shade. Profit has the
    /// plain accent to itself. There are at most 8 kinds of money on a side, so no two share a color.
    /// </summary>
    public static string FlowColor(int index, bool besideProfit = false)
    {
        bool isAccent = index % 2 == 1;
        int turn = index / 2;
        int shade = isAccent && besideProfit ? 1 + turn % (FlowShades.Length - 1) : turn % FlowShades.Length;
        return $"color-mix(in srgb, var(--color-{(isAccent ? "secondary" : "primary")}) {FlowShades[shade]})";
    }

    public List<MonthlyPnlRow> MonthlyPnl { get; private set; } = [];
    public List<LedgerEntry> Ledger { get; private set; } = [];
    public MoneyFlow Flow { get; private set; } = new([], [], string.Empty);
    public List<(int Id, string Name)> ProductChoices { get; private set; } = [];
    /// <summary>Sales and profit added up to the end of each day that had any.</summary>
    public List<RunningDay> RunningTotal { get; } = [];

    /// <summary>What finance-trends.js draws, in cents.</summary>
    public string TrendsJson { get; private set; } = "{}";

    private sealed record SaleLine(
        int? ProductId,
        string Name,
        int Quantity,
        long RevenueCents,
        int? UnitCostCents);

    public sealed record ProductMargin(string Name, int Units, long RevenueCents, long CostCents, int MissingCosts)
    {
        public long MarginCents => RevenueCents - CostCents;
        public decimal MarginPercent => RevenueCents > 0 ? Math.Round(MarginCents * 100m / RevenueCents, 1) : 0m;
        public long AvgUnitPriceCents => Units > 0 ? RevenueCents / Units : 0;
    }

    public sealed record RunningDay(string Date, long Sales, long Kept);

    public sealed record MonthlyPnlRow(
        string MonthKey,
        string MonthLabel,
        int Orders,
        int Rolls,
        long OnlineSalesCents,
        long ManualSalesCents,
        long DiscountsCents,
        long GiftCostsCents,
        long RewardCostsCents,
        long BakeCostsCents,
        long ExpensesCents,
        long NetProfitCents,
        long CumulativeNetCents)
    {
        public long PromoCostCents => DiscountsCents + GiftCostsCents - RewardCostsCents;
        public long TotalSalesCents => OnlineSalesCents + ManualSalesCents;
        public decimal MarginPercent => TotalSalesCents > 0 ? Math.Round(NetProfitCents * 100m / TotalSalesCents, 1) : 0m;
    }

    public sealed record LedgerEntry(
        DateOnly Date,
        string Type,
        string Category,
        string Reference,
        string Description,
        string Counterparty,
        long AmountCents,
        long? CostCents,
        int? DeleteId = null,
        ManualPayment? Payment = null)
    {
        public bool IsPurchase => Type == "Purchase";
    }

    public class PurchaseInput
    {
        [Required(ErrorMessage = "Choose the date.")]
        public DateOnly? Date { get; set; }

        [Required(ErrorMessage = "Say what you bought.")]
        [StringLength(200)]
        public string Description { get; set; } = string.Empty;

        [Required(ErrorMessage = "Enter the amount.")]
        [Range(typeof(decimal), "0.01", "1000000", ErrorMessage = "Enter an amount above zero.")]
        [Display(Name = "Amount (USD)")]
        public decimal? Amount { get; set; }

        [StringLength(60)]
        public string Category { get; set; } = PurchaseCategories.Other;

        [StringLength(200)]
        [Display(Name = "Vendor / store")]
        public string? Vendor { get; set; }

        [StringLength(500)]
        [Display(Name = "Note")]
        public string? Note { get; set; }

        [Display(Name = "Already included in bake costs")]
        public bool IncludedInBakeCosts { get; set; }
    }

    public class QuickPaymentInput
    {
        [Required(ErrorMessage = "Choose the date.")]
        public DateOnly? Date { get; set; }

        [Required(ErrorMessage = "Enter the amount.")]
        [Range(typeof(decimal), "0.01", "1000000", ErrorMessage = "Enter an amount above zero.")]
        [Display(Name = "Amount (USD)")]
        public decimal? Amount { get; set; }

        [Display(Name = "Bake")]
        public int? ProductId { get; set; }

        [Required]
        [Range(1, 10000)]
        public int Quantity { get; set; } = 1;

        [StringLength(40)]
        [Display(Name = "Payment method")]
        public string PaymentMethod { get; set; } = PaymentMethods.Venmo;

        [StringLength(200)]
        [Display(Name = "Customer")]
        public string? Customer { get; set; }

        [StringLength(500)]
        [Display(Name = "Note")]
        public string? Note { get; set; }
    }

    /// <summary>An earlier year is a typing mistake, and the graphs would show every month since.</summary>
    public static readonly DateOnly FirstDate = new(2000, 1, 1);

    public async Task OnGetAsync()
    {
        Input.Date = calendar.Today;
        QuickPayment.Date = calendar.Today;
        await LoadAsync();
    }

    public async Task<IActionResult> OnPostAddPurchaseAsync()
    {
        ModelState.Clear();
        TryValidateModel(Input, nameof(Input));
        if (Input.Date > calendar.Today || Input.Date < FirstDate)
        {
            ModelState.AddModelError("Input.Date", "Enter the date you made the purchase.");
        }

        if (!ModelState.IsValid)
        {
            QuickPayment.Date ??= calendar.Today;
            await LoadAsync();
            return Page();
        }

        string category = PurchaseCategories.All.Contains(Input.Category) ? Input.Category : PurchaseCategories.Other;
        db.Purchases.Add(
            new Purchase
            {
                Date = Input.Date!.Value,
                AmountCents = (long)Math.Round(Input.Amount!.Value * 100m, MidpointRounding.AwayFromZero),
                Description = Input.Description.Trim(),
                Category = category,
                Vendor = string.IsNullOrWhiteSpace(Input.Vendor) ? null : Input.Vendor.Trim(),
                Note = string.IsNullOrWhiteSpace(Input.Note) ? null : Input.Note.Trim(),
                IncludedInBakeCosts = Input.IncludedInBakeCosts
            });
        await db.SaveChangesAsync();
        TempData.Success("Cost saved.");
        return RedirectToPage(null, null, new { range = Range, from = FormatIso(From), to = FormatIso(To) }, "purchases");
    }

    public async Task<IActionResult> OnPostAddQuickPaymentAsync()
    {
        ModelState.Clear();
        TryValidateModel(QuickPayment, nameof(QuickPayment));
        Product? product = null;
        if (QuickPayment.ProductId is { } pid)
        {
            product = await db.Products.AsNoTracking().FirstOrDefaultAsync(p => p.Id == pid);
            if (product is null)
            {
                ModelState.AddModelError("QuickPayment.ProductId", "Choose a bake, or Custom bake / other.");
            }
        }
        else if (string.IsNullOrWhiteSpace(QuickPayment.Note))
        {
            ModelState.AddModelError("QuickPayment.Note", "Describe the custom bake in the note.");
        }

        if (QuickPayment.Date > calendar.Today)
        {
            ModelState.AddModelError("QuickPayment.Date", "Payment date can't be in the future.");
        }
        else if (QuickPayment.Date < FirstDate)
        {
            ModelState.AddModelError("QuickPayment.Date", "Check the year.");
        }

        if (!ModelState.IsValid)
        {
            Input.Date ??= calendar.Today;
            await LoadAsync();
            return Page();
        }

        string method = PaymentMethods.All.Contains(QuickPayment.PaymentMethod)
            ? QuickPayment.PaymentMethod
            : PaymentMethods.Other;
        long cents = (long)Math.Round(QuickPayment.Amount!.Value * 100m, MidpointRounding.AwayFromZero);

        db.ManualPayments.Add(new ManualPayment
        {
            Date = QuickPayment.Date!.Value,
            AmountCents = cents,
            ProductId = QuickPayment.ProductId,
            ProductName = product?.Name ?? OrdersModel.CustomOrder,
            Quantity = QuickPayment.Quantity,
            UnitCostCents = product?.UnitCostCents,
            PaymentMethod = method,
            Customer = string.IsNullOrWhiteSpace(QuickPayment.Customer) ? null : QuickPayment.Customer.Trim(),
            Note = string.IsNullOrWhiteSpace(QuickPayment.Note) ? null : QuickPayment.Note.Trim(),
            CreatedAt = clock.GetUtcNow()
        });
        await db.SaveChangesAsync();
        TempData.Success($"Recorded {Format.Money(cents)} ({method}) payment.");
        return BackToLedger();
    }

    public async Task<IActionResult> OnPostDeletePurchaseAsync(int id)
    {
        Purchase? purchase = await db.Purchases.FindAsync(id);
        if (purchase is null)
        {
            return NotFound();
        }

        db.Purchases.Remove(purchase);
        await db.SaveChangesAsync();
        TempData.Success("Cost deleted.");
        return BackToLedger();
    }

    public async Task<IActionResult> OnPostDeletePaymentAsync(int id)
    {
        ManualPayment? payment = await db.ManualPayments.FindAsync(id);
        if (payment is not null)
        {
            db.ManualPayments.Remove(payment);
            await db.SaveChangesAsync();
            TempData.Success("Payment deleted.");
        }

        return BackToLedger();
    }

    /// <param name="unitCost">What one of them cost to make. Blank means unknown.</param>
    public async Task<IActionResult> OnPostPaymentCostAsync(int id, decimal? unitCost)
    {
        ManualPayment? payment = await db.ManualPayments.FindAsync(id);
        if (payment is null)
        {
            return NotFound();
        }

        if (!ModelState.TryGetValue(nameof(unitCost), out ModelStateEntry? entry) || entry.Errors.Count > 0 || unitCost is < 0 or > 100000)
        {
            TempData.Error("Enter a cost between $0 and $100,000, or leave it blank if unknown.");
            return BackToLedger();
        }

        payment.UnitCostCents = unitCost is { } cost ? (int)Math.Round(cost * 100m, MidpointRounding.AwayFromZero) : null;
        await db.SaveChangesAsync();
        TempData.Success("Payment cost saved.");
        return BackToLedger();
    }

    private RedirectToPageResult BackToLedger() =>
        RedirectToPage(null, null, new { range = Range, from = FormatIso(From), to = FormatIso(To) }, "ledger");

    public async Task<IActionResult> OnGetExportLedgerCsvAsync()
    {
        await LoadAsync();
        var sb = new StringBuilder();
        sb.AppendLine("Date,Type,Category,Reference,Description,Counterparty,AmountUSD,BakeCostUSD");
        foreach (LedgerEntry row in Ledger)
        {
            sb.AppendLine(string.Join(",",
                row.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                Csv(row.Type),
                Csv(row.Category),
                Csv(row.Reference),
                Csv(row.Description),
                Csv(row.Counterparty),
                (row.AmountCents / 100m).ToString("0.00", CultureInfo.InvariantCulture),
                row.CostCents is { } c ? (c / 100m).ToString("0.00", CultureInfo.InvariantCulture) : string.Empty));
        }

        return File(Encoding.UTF8.GetBytes(sb.ToString()), "text/csv; charset=utf-8", $"airbase-bakery-ledger-{Today:yyyy-MM-dd}.csv");
    }

    public async Task<IActionResult> OnGetExportMonthlyPnlCsvAsync()
    {
        await LoadAsync();
        var sb = new StringBuilder();
        sb.AppendLine("Month,Orders,RollsSold,OnlineSalesUSD,ManualSalesUSD,TotalSalesUSD,PromosAndGiftsUSD,LoyaltyRewardsUSD,BakeCostsUSD,OperatingPurchasesUSD,NetProfitUSD,MarginPct,CumulativeNetUSD");
        // Sales are at menu prices, as on the page, so taking off every cost column leaves the net profit.
        foreach (MonthlyPnlRow row in MonthlyPnl)
        {
            sb.AppendLine(string.Join(",",
                Csv(row.MonthKey),
                row.Orders,
                row.Rolls,
                ((row.OnlineSalesCents + row.DiscountsCents) / 100m).ToString("0.00", CultureInfo.InvariantCulture),
                (row.ManualSalesCents / 100m).ToString("0.00", CultureInfo.InvariantCulture),
                ((row.TotalSalesCents + row.DiscountsCents) / 100m).ToString("0.00", CultureInfo.InvariantCulture),
                (row.PromoCostCents / 100m).ToString("0.00", CultureInfo.InvariantCulture),
                (row.RewardCostsCents / 100m).ToString("0.00", CultureInfo.InvariantCulture),
                (row.BakeCostsCents / 100m).ToString("0.00", CultureInfo.InvariantCulture),
                (row.ExpensesCents / 100m).ToString("0.00", CultureInfo.InvariantCulture),
                (row.NetProfitCents / 100m).ToString("0.00", CultureInfo.InvariantCulture),
                row.MarginPercent.ToString("0.0", CultureInfo.InvariantCulture),
                (row.CumulativeNetCents / 100m).ToString("0.00", CultureInfo.InvariantCulture)));
        }

        return File(Encoding.UTF8.GetBytes(sb.ToString()), "text/csv; charset=utf-8", $"airbase-bakery-monthly-pnl-{Today:yyyy-MM-dd}.csv");
    }

    private static string? FormatIso(DateOnly? d) => d is { } v ? Format.Iso(v) : null;

    private static string Csv(string? value) => Format.Csv(value);

    private (DateOnly? Start, DateOnly? End, string Label) ResolveRange(DateOnly today)
    {
        if (From > To)
        {
            (From, To) = (To, From);
        }

        string normalized = (Range ?? RangeAll).Trim().ToLowerInvariant();
        return normalized switch
        {
            Range30D => (today.AddDays(-29), today, "Last 30 days"),
            Range90D => (today.AddDays(-89), today, "Last 90 days"),
            Range12M => (today.AddMonths(-12).AddDays(1), today, "Last 12 months"),
            RangeYtd => (new DateOnly(today.Year, 1, 1), today, $"Year to date ({today.Year})"),
            RangeMonth => (new DateOnly(today.Year, today.Month, 1), today, today.ToString("MMMM yyyy", CultureInfo.GetCultureInfo("en-US"))),
            RangeCustom when From.HasValue || To.HasValue => (
                From,
                To,
                $"{(From.HasValue ? Format.Date(From.Value) : "Beginning")} – {(To.HasValue ? Format.Date(To.Value) : "Today")}"),
            _ => (null, null, "All time")
        };
    }

    private async Task LoadAsync()
    {
        Today = calendar.Today;
        (DateOnly? rangeStart, DateOnly? rangeEnd, string rangeLabel) = ResolveRange(Today);
        ActiveRangeLabel = rangeLabel;

        ProductChoices = await OrdersModel.ProductChoicesAsync(db);

        // Load FULL permanent records (never truncated!)
        List<Purchase> allPurchases = await db.Purchases.AsNoTracking()
            .OrderByDescending(p => p.Date)
            .ThenByDescending(p => p.Id)
            .ToListAsync();

        List<Order> allPaidOrders = await db.Orders.AsNoTracking()
            .Include(o => o.Items)
            .Where(o => o.PaymentStatus == PaymentStatuses.Paid)
            .OrderByDescending(o => o.Id)
            .ToListAsync();

        List<ManualPayment> allManual = await db.ManualPayments.AsNoTracking()
            .OrderByDescending(p => p.Date)
            .ThenByDescending(p => p.Id)
            .ToListAsync();

        Dictionary<int, string> productNames = await db.Products.AsNoTracking()
            .ToDictionaryAsync(p => p.Id, p => p.Name);

        var customerIds = allPaidOrders.Select(o => o.CustomerId).Distinct().ToList();
        Dictionary<string, string?> customerEmails = customerIds.Count == 0
            ? []
            : await db.Users.AsNoTracking()
                .Where(u => customerIds.Contains(u.Id))
                .ToDictionaryAsync(u => u.Id, u => u.Email);

        // Compute permanent all-time lifetime stats
        long lifetimeOnline = allPaidOrders.Sum(o => o.KeptCents);
        long lifetimeManual = allManual.Sum(p => p.AmountCents);
        long lifetimeBakeCosts =
            allPaidOrders.SelectMany(o => o.Bakes).Sum(i => (long)(i.UnitCostCents ?? 0) * i.Quantity) +
            allManual.Sum(p => (long)(p.UnitCostCents ?? 0) * p.Quantity);
        long lifetimeOtherExp = allPurchases.Where(p => !p.IncludedInBakeCosts).Sum(p => p.AmountCents);
        LifetimeRevenue = lifetimeOnline + lifetimeManual;
        LifetimeNet = LifetimeRevenue - lifetimeBakeCosts - lifetimeOtherExp - allPaidOrders.Sum(o => (long)(o.GiftCostCents ?? 0));
        LifetimeRollsSold = allPaidOrders.SelectMany(o => o.Bakes).Sum(i => i.Quantity) + allManual.Sum(p => p.Quantity);
        LifetimeTransactionCount = allPaidOrders.Count + allManual.Count + allPurchases.Count;

        ShownTo = rangeEnd ?? Today;
        ShownFrom = rangeStart ?? allPaidOrders.Select(o => calendar.DayOf(o.SoldAt))
            .Concat(allManual.Select(p => p.Date))
            .Concat(allPurchases.Select(p => p.Date))
            .Where(d => d <= ShownTo)
            .Select(d => (DateOnly?)d)
            .Min();

        bool InRange(DateOnly d) =>
            (!rangeStart.HasValue || d >= rangeStart.Value) &&
            (!rangeEnd.HasValue || d <= rangeEnd.Value);

        List<Order> filteredOrders = allPaidOrders
            .Where(o => InRange(calendar.DayOf(o.SoldAt)))
            .ToList();
        List<ManualPayment> filteredManual = allManual
            .Where(p => InRange(p.Date))
            .ToList();
        Purchases = allPurchases
            .Where(p => InRange(p.Date))
            .ToList();

        // A discount or part refund is shared out over the order's lines, so the bakes add up to the sales above.
        var saleLines = new List<SaleLine>();
        foreach (Order order in filteredOrders)
        {
            DateOnly orderDate = calendar.DayOf(order.SoldAt);
            long left = order.KeptCents;
            // Money for a free bake that moved to a cheaper one goes to the bakes too.
            List<OrderItem> sold = order.Items.Where(i => !i.IsOfferChange).ToList();
            long soldCents = sold.Sum(i => i.GetLineTotalCents());
            for (int i = 0; i < sold.Count; i++)
            {
                OrderItem item = sold[i];
                long share = i == sold.Count - 1 || soldCents == 0
                    ? left
                    : Math.Min(left, item.GetLineTotalCents() * order.KeptCents / soldCents);
                left -= share;
                saleLines.Add(new SaleLine(
                    item.ProductId,
                    item.ProductName,
                    item.IsFee ? 0 : item.Quantity,
                    share,
                    item.IsFee ? 0 : item.UnitCostCents));
            }
        }

        foreach (ManualPayment mp in filteredManual)
        {
            saleLines.Add(new SaleLine(
                mp.ProductId,
                mp.ProductName,
                mp.Quantity,
                mp.AmountCents,
                mp.UnitCostCents));
        }

        OnlineRevenue = filteredOrders.Sum(o => o.KeptCents);
        RecordedRevenue = filteredManual.Sum(p => p.AmountCents);
        PromoDiscounts = filteredOrders.Sum(o => o.DiscountCents - o.OfferChangeCents);
        GiftCosts = filteredOrders.Sum(o => (long)(o.GiftCostCents ?? 0));
        RewardCosts = filteredOrders.Sum(o => (o.IsReward ? o.PromoCostCents : 0) - o.RewardBackCents);
        OrderCount = filteredOrders.Count + filteredManual.Count;
        OrdersMissingCosts = filteredOrders.Count(o => o.IsMissingCost);
        PaymentsMissingCosts = filteredManual.Count(p => p.UnitCostCents is null);

        Products = saleLines
            .GroupBy(l => l.ProductId is { } id && productNames.TryGetValue(id, out string? current) ? current : l.Name, StringComparer.OrdinalIgnoreCase)
            .Select(group => new ProductMargin(
                group.Key,
                group.Sum(l => l.Quantity),
                group.Sum(l => l.RevenueCents),
                group.Sum(l => (long)(l.UnitCostCents ?? 0) * l.Quantity),
                group.Count(l => l.UnitCostCents is null)))
            .OrderByDescending(p => p.Units)
            .ThenByDescending(p => p.RevenueCents)
            .ThenBy(p => p.Name)
            .ToList();

        // Build Month-by-Month P&L (chronological for cumulative sums, then reverse for table)
        var monthKeys = new SortedSet<string>(StringComparer.Ordinal);
        foreach (Order o in filteredOrders)
        {
            DateOnly d = calendar.DayOf(o.SoldAt);
            monthKeys.Add($"{d.Year:0000}-{d.Month:00}");
        }
        foreach (ManualPayment mp in filteredManual)
        {
            monthKeys.Add($"{mp.Date.Year:0000}-{mp.Date.Month:00}");
        }
        foreach (Purchase p in Purchases)
        {
            monthKeys.Add($"{p.Date.Year:0000}-{p.Date.Month:00}");
        }

        // A quiet month still gets its place, or the charts would put March right next to July.
        if (monthKeys.Count > 1)
        {
            DateOnly last = DateOnly.ParseExact(monthKeys.Max + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture);
            for (DateOnly month = DateOnly.ParseExact(monthKeys.Min + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture); month < last; month = month.AddMonths(1))
            {
                monthKeys.Add($"{month.Year:0000}-{month.Month:00}");
            }
        }

        var usdCulture = CultureInfo.GetCultureInfo("en-US");
        var chronologicalPnl = new List<MonthlyPnlRow>();
        long runningNet = 0;
        foreach (string key in monthKeys)
        {
            int year = int.Parse(key[..4], CultureInfo.InvariantCulture);
            int month = int.Parse(key[5..7], CultureInfo.InvariantCulture);
            string label = new DateOnly(year, month, 1).ToString("MMM yyyy", usdCulture);

            var mOrders = filteredOrders.Where(o =>
            {
                DateOnly d = calendar.DayOf(o.SoldAt);
                return d.Year == year && d.Month == month;
            }).ToList();
            var mManual = filteredManual.Where(p => p.Date.Year == year && p.Date.Month == month).ToList();
            var mPurchases = Purchases.Where(p => p.Date.Year == year && p.Date.Month == month).ToList();

            long onlineSales = mOrders.Sum(o => o.KeptCents);
            long manualSales = mManual.Sum(p => p.AmountCents);
            long discounts = mOrders.Sum(o => o.DiscountCents - o.OfferChangeCents);
            long gifts = mOrders.Sum(o => (long)(o.GiftCostCents ?? 0));
            long bakeCosts =
                mOrders.SelectMany(o => o.Bakes).Sum(i => (long)(i.UnitCostCents ?? 0) * i.Quantity) +
                mManual.Sum(p => (long)(p.UnitCostCents ?? 0) * p.Quantity);
            long otherExp = mPurchases.Where(p => !p.IncludedInBakeCosts).Sum(p => p.AmountCents);
            long net = onlineSales + manualSales - bakeCosts - otherExp - gifts;
            int rolls = mOrders.SelectMany(o => o.Bakes).Sum(i => i.Quantity) + mManual.Sum(p => p.Quantity);

            runningNet += net;

            chronologicalPnl.Add(new MonthlyPnlRow(
                key,
                label,
                mOrders.Count + mManual.Count,
                rolls,
                onlineSales,
                manualSales,
                discounts,
                gifts,
                mOrders.Sum(o => (o.IsReward ? o.PromoCostCents : 0) - o.RewardBackCents),
                bakeCosts,
                otherExp,
                net,
                runningNet));
        }

        MonthlyPnl = chronologicalPnl.AsEnumerable().Reverse().ToList();

        // Build unified permanent ledger
        var ledger = new List<LedgerEntry>();
        foreach (Order o in filteredOrders)
        {
            DateOnly d = calendar.DayOf(o.SoldAt);
            string itemsDesc = string.Join(", ", o.Items.Select(i => i.IsOfferChange ? i.ProductName : $"{i.Quantity}× {i.ProductName}"));
            if (o.DiscountCents > 0)
            {
                itemsDesc += $" ({o.PromoLabel} −{Format.Money(o.DiscountCents)})";
            }

            if (o.GiftName is not null)
            {
                itemsDesc += $" (free gift: {o.GiftName})";
            }

            long? cost = o.Bakes.All(i => i.UnitCostCents.HasValue)
                ? o.Bakes.Sum(i => (long)i.UnitCostCents!.Value * i.Quantity)
                : null;
            ledger.Add(new LedgerEntry(
                d,
                "Online Sale",
                "Stripe",
                $"Order #{o.Id}",
                itemsDesc,
                customerEmails.GetValueOrDefault(o.CustomerId) ?? o.GuestEmail ?? "Customer",
                o.KeptCents,
                cost));
        }

        foreach (ManualPayment mp in filteredManual)
        {
            string desc = $"{mp.Quantity}× {mp.ProductName}" + (string.IsNullOrWhiteSpace(mp.Note) ? string.Empty : $" — {mp.Note}");
            long? cost = mp.UnitCostCents is { } uc ? (long)uc * mp.Quantity : null;
            ledger.Add(new LedgerEntry(
                mp.Date,
                "Recorded Payment",
                string.IsNullOrWhiteSpace(mp.PaymentMethod) ? PaymentMethods.Other : mp.PaymentMethod,
                $"Manual #{mp.Id}",
                desc,
                mp.Customer ?? "Walk-in / Direct",
                mp.AmountCents,
                cost,
                mp.Id,
                mp));
        }

        foreach (Purchase p in Purchases)
        {
            string desc = p.Description + (p.IncludedInBakeCosts ? " (included in bake costs)" : string.Empty);
            if (!string.IsNullOrWhiteSpace(p.Note))
            {
                desc += $" — {p.Note}";
            }

            ledger.Add(new LedgerEntry(
                p.Date,
                "Purchase",
                string.IsNullOrWhiteSpace(p.Category) ? PurchaseCategories.Other : p.Category,
                $"Exp #{p.Id}",
                desc,
                p.Vendor ?? "—",
                -p.AmountCents,
                null,
                p.Id));
        }

        Ledger = ledger.OrderByDescending(x => x.Date).ThenBy(x => x.Type).ToList();

        // Build the money flow, then the two graphs under it
        var channelTotals = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        // At menu prices, so what promos took off can be shown as something it went on. When more offers were paid back
        // than given, that is money that came in.
        long promosAndGifts = PromoDiscounts + GiftCosts - RewardCosts;
        long online = OnlineRevenue + PromoDiscounts - Math.Min(0, promosAndGifts) - Math.Min(0, RewardCosts);
        if (online > 0)
        {
            channelTotals["Online (Stripe)"] = online;
        }
        foreach (ManualPayment mp in filteredManual)
        {
            string method = string.IsNullOrWhiteSpace(mp.PaymentMethod) ? PaymentMethods.Other : mp.PaymentMethod;
            channelTotals[method] = channelTotals.GetValueOrDefault(method) + mp.AmountCents;
        }

        var expenseByCategory = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        if (BakeCosts > 0)
        {
            expenseByCategory["Baking costs"] = BakeCosts;
        }
        if (promosAndGifts > 0)
        {
            expenseByCategory["Promos & gifts"] = promosAndGifts;
        }
        if (RewardCosts > 0)
        {
            expenseByCategory["Loyalty rewards"] = RewardCosts;
        }
        foreach (Purchase p in Purchases.Where(x => !x.IncludedInBakeCosts))
        {
            string cat = string.IsNullOrWhiteSpace(p.Category) ? PurchaseCategories.Other : p.Category;
            expenseByCategory[cat] = expenseByCategory.GetValueOrDefault(cat) + p.AmountCents;
        }

        Flow = MoneyFlow.Build(channelTotals, expenseByCategory);

        // Sales at menu prices, as in the money flow, so what promos took off counts as a cost.
        var days = filteredOrders.Select(o => (Day: calendar.DayOf(o.SoldAt), Sales: o.KeptCents + (long)o.DiscountCents - o.OfferChangeCents, Kept: o.KeptCents - (long)(o.GiftCostCents ?? 0) - o.Bakes.Sum(i => (long)(i.UnitCostCents ?? 0) * i.Quantity)))
            .Concat(filteredManual.Select(p => (Day: p.Date, Sales: (long)p.AmountCents, Kept: p.AmountCents - (long)(p.UnitCostCents ?? 0) * p.Quantity)))
            .Concat(Purchases.Where(p => !p.IncludedInBakeCosts).Select(p => (Day: p.Date, Sales: 0L, Kept: -(long)p.AmountCents)))
            .GroupBy(entry => entry.Day)
            .OrderBy(day => day.Key);
        long salesSoFar = 0;
        long keptSoFar = 0;
        foreach (var day in days)
        {
            salesSoFar += day.Sum(entry => entry.Sales);
            keptSoFar += day.Sum(entry => entry.Kept);
            RunningTotal.Add(new RunningDay(Format.Iso(day.Key), salesSoFar, keptSoFar));
        }

        TrendsJson = JsonSerializer.Serialize(
            new
            {
                months = chronologicalPnl.Select(m => new
                {
                    name = m.MonthLabel[..3],
                    year = m.MonthLabel[4..],
                    sales = m.TotalSalesCents + m.DiscountsCents,
                    kept = m.NetProfitCents
                }),
                days = RunningTotal
            },
            JsonSerializerOptions.Web);
    }
}
