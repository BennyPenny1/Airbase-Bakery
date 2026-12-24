using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Text;
using System.Text.Json;
using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Services;
using AirbaseBakery.UI.Infrastructure;
using Microsoft.AspNetCore.Mvc;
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
    public string ActiveRangeLabel { get; private set; } = "All time";

    // Permanent lifetime totals (never filtered out)
    public long LifetimeRevenue { get; private set; }
    public long LifetimeNet { get; private set; }
    public int LifetimeRollsSold { get; private set; }
    public int LifetimeTransactionCount { get; private set; }

    // Filtered range KPIs
    public long OnlineRevenue { get; private set; }
    public long RecordedRevenue { get; private set; }
    public long TotalDiscounts { get; private set; }
    public long TotalSales => OnlineRevenue + RecordedRevenue;
    public long BakeCosts => Products.Sum(p => p.CostCents);
    public long OtherExpenses => Purchases.Where(p => !p.IncludedInBakeCosts).Sum(p => p.AmountCents);
    public long TotalCosts => BakeCosts + OtherExpenses;
    public long EstimatedNet => TotalSales - BakeCosts - OtherExpenses;
    public decimal NetMarginPercent => TotalSales > 0 ? Math.Round(EstimatedNet * 100m / TotalSales, 1) : 0m;
    public long TaxReserveEstimate => EstimatedNet > 0 ? (long)Math.Round(EstimatedNet * 0.25m, MidpointRounding.AwayFromZero) : 0;
    public int MissingCosts => Products.Sum(p => p.MissingCosts);
    public int OrderCount { get; private set; }
    public int TotalRollsSold { get; private set; }
    public long AverageOrderValue => OrderCount > 0 ? TotalSales / OrderCount : 0;

    public List<Purchase> Purchases { get; private set; } = [];
    public List<ProductMargin> Products { get; private set; } = [];
    public List<MonthlyPnlRow> MonthlyPnl { get; private set; } = [];
    public List<LedgerEntry> Ledger { get; private set; } = [];
    public List<(string Label, long AmountCents, string Color)> SankeyIn { get; private set; } = [];
    public List<(string Label, long AmountCents, string Color)> SankeyOut { get; private set; } = [];
    public List<(int Id, string Name)> ProductChoices { get; private set; } = [];
    public string ChartsJson { get; private set; } = "{}";

    private sealed record SaleLine(
        DateOnly Date,
        int? ProductId,
        string Name,
        int Quantity,
        long RevenueCents,
        int? UnitCostCents,
        string Source,
        string PaymentMethod);

    public sealed record ProductMargin(string Name, int Units, long RevenueCents, long CostCents, int MissingCosts)
    {
        public long MarginCents => RevenueCents - CostCents;
        public decimal MarginPercent => RevenueCents > 0 ? Math.Round(MarginCents * 100m / RevenueCents, 1) : 0m;
        public long AvgUnitPriceCents => Units > 0 ? RevenueCents / Units : 0;
    }

    public sealed record MonthlyPnlRow(
        string MonthKey,
        string MonthLabel,
        int Orders,
        int Rolls,
        long OnlineSalesCents,
        long ManualSalesCents,
        long DiscountsCents,
        long BakeCostsCents,
        long ExpensesCents,
        long NetProfitCents,
        long CumulativeRevenueCents,
        long CumulativeNetCents)
    {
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
        bool CountsInExpenses,
        int? DeletePurchaseId = null);

    public class PurchaseInput
    {
        [Required]
        public DateOnly? Date { get; set; }

        [Required]
        [StringLength(200)]
        public string Description { get; set; } = string.Empty;

        [Required]
        [Range(typeof(decimal), "0.01", "1000000")]
        [Display(Name = "Amount (USD)")]
        public decimal? Amount { get; set; }

        [StringLength(60)]
        public string Category { get; set; } = PurchaseCategories.Other;

        [StringLength(200)]
        [Display(Name = "Vendor / store (optional)")]
        public string? Vendor { get; set; }

        [StringLength(500)]
        [Display(Name = "Note (optional)")]
        public string? Note { get; set; }

        [Display(Name = "Already included in bake costs")]
        public bool IncludedInBakeCosts { get; set; }
    }

    public class QuickPaymentInput
    {
        [Required]
        public DateOnly? Date { get; set; }

        [Required]
        [Range(typeof(decimal), "0.01", "1000000")]
        [Display(Name = "Amount (USD)")]
        public decimal? Amount { get; set; }

        [Display(Name = "Bake")]
        public int? ProductId { get; set; }

        [Required]
        [Range(1, 1000)]
        public int Quantity { get; set; } = 1;

        [StringLength(40)]
        [Display(Name = "Payment method")]
        public string PaymentMethod { get; set; } = PaymentMethods.Venmo;

        [StringLength(200)]
        [Display(Name = "Customer (optional)")]
        public string? Customer { get; set; }

        [StringLength(500)]
        [Display(Name = "Note")]
        public string? Note { get; set; }
    }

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
        if (Input.Date > calendar.Today)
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
        TempData.Success("Purchase recorded to your permanent financial ledger.");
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
                ModelState.AddModelError("QuickPayment.ProductId", "Choose a valid bake or Custom order.");
            }
        }
        else if (string.IsNullOrWhiteSpace(QuickPayment.Note))
        {
            ModelState.AddModelError("QuickPayment.Note", "Describe the custom order in the note.");
        }

        if (QuickPayment.Date > calendar.Today)
        {
            ModelState.AddModelError("QuickPayment.Date", "Payment date can't be in the future.");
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
        return RedirectToPage(null, null, new { range = Range, from = FormatIso(From), to = FormatIso(To) }, "ledger");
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
        TempData.Success("Purchase deleted.");
        return RedirectToPage(null, null, new { range = Range, from = FormatIso(From), to = FormatIso(To) }, "purchases");
    }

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
        sb.AppendLine("Month,Orders,RollsSold,OnlineSalesUSD,ManualSalesUSD,TotalSalesUSD,PromoDiscountsUSD,BakeCostsUSD,OperatingPurchasesUSD,NetProfitUSD,MarginPct,CumulativeNetUSD");
        foreach (MonthlyPnlRow row in MonthlyPnl)
        {
            sb.AppendLine(string.Join(",",
                Csv(row.MonthKey),
                row.Orders,
                row.Rolls,
                (row.OnlineSalesCents / 100m).ToString("0.00", CultureInfo.InvariantCulture),
                (row.ManualSalesCents / 100m).ToString("0.00", CultureInfo.InvariantCulture),
                (row.TotalSalesCents / 100m).ToString("0.00", CultureInfo.InvariantCulture),
                (row.DiscountsCents / 100m).ToString("0.00", CultureInfo.InvariantCulture),
                (row.BakeCostsCents / 100m).ToString("0.00", CultureInfo.InvariantCulture),
                (row.ExpensesCents / 100m).ToString("0.00", CultureInfo.InvariantCulture),
                (row.NetProfitCents / 100m).ToString("0.00", CultureInfo.InvariantCulture),
                row.MarginPercent.ToString("0.0", CultureInfo.InvariantCulture),
                (row.CumulativeNetCents / 100m).ToString("0.00", CultureInfo.InvariantCulture)));
        }

        return File(Encoding.UTF8.GetBytes(sb.ToString()), "text/csv; charset=utf-8", $"airbase-bakery-monthly-pnl-{Today:yyyy-MM-dd}.csv");
    }

    private void ClearPrefix(string prefix)
    {
        foreach (string key in ModelState.Keys.Where(k =>
                     k.Equals(prefix, StringComparison.Ordinal) ||
                     k.StartsWith(prefix + ".", StringComparison.Ordinal)).ToList())
        {
            ModelState.Remove(key);
        }
    }

    private static string? FormatIso(DateOnly? d) => d is { } v ? Format.Iso(v) : null;

    private static string Csv(string? value)
    {
        string v = value ?? string.Empty;
        if (v.Contains(',') || v.Contains('"') || v.Contains('\n') || v.Contains('\r'))
        {
            return "\"" + v.Replace("\"", "\"\"") + "\"";
        }

        return v;
    }

    private (DateOnly? Start, DateOnly? End, string Label) ResolveRange(DateOnly today)
    {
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
        long lifetimeOnline = allPaidOrders.Sum(o => o.TotalCents);
        long lifetimeManual = allManual.Sum(p => p.AmountCents);
        long lifetimeBakeCosts =
            allPaidOrders.SelectMany(o => o.Items).Sum(i => (long)(i.UnitCostCents ?? 0) * i.Quantity) +
            allManual.Sum(p => (long)(p.UnitCostCents ?? 0) * p.Quantity);
        long lifetimeOtherExp = allPurchases.Where(p => !p.IncludedInBakeCosts).Sum(p => p.AmountCents);
        LifetimeRevenue = lifetimeOnline + lifetimeManual;
        LifetimeNet = LifetimeRevenue - lifetimeBakeCosts - lifetimeOtherExp;
        LifetimeRollsSold = allPaidOrders.SelectMany(o => o.Items).Sum(i => i.Quantity) + allManual.Sum(p => p.Quantity);
        LifetimeTransactionCount = allPaidOrders.Count + allManual.Count + allPurchases.Count;

        bool InRange(DateOnly d) =>
            (!rangeStart.HasValue || d >= rangeStart.Value) &&
            (!rangeEnd.HasValue || d <= rangeEnd.Value);

        List<Order> filteredOrders = allPaidOrders
            .Where(o => InRange(DateOnly.FromDateTime(o.CreatedAt.UtcDateTime)))
            .ToList();
        List<ManualPayment> filteredManual = allManual
            .Where(p => InRange(p.Date))
            .ToList();
        Purchases = allPurchases
            .Where(p => InRange(p.Date))
            .ToList();

        // Build sale lines (with discount proportionally reflected on order total, keeping per-item revenue intact)
        var saleLines = new List<SaleLine>();
        foreach (Order order in filteredOrders)
        {
            DateOnly orderDate = DateOnly.FromDateTime(order.CreatedAt.UtcDateTime);
            foreach (OrderItem item in order.Items)
            {
                saleLines.Add(new SaleLine(
                    orderDate,
                    item.ProductId,
                    item.ProductName,
                    item.Quantity,
                    item.GetLineTotalCents(),
                    item.UnitCostCents,
                    "Online",
                    "Stripe (Online)"));
            }
        }

        foreach (ManualPayment mp in filteredManual)
        {
            saleLines.Add(new SaleLine(
                mp.Date,
                mp.ProductId,
                mp.ProductName,
                mp.Quantity,
                mp.AmountCents,
                mp.UnitCostCents,
                "Recorded",
                string.IsNullOrWhiteSpace(mp.PaymentMethod) ? PaymentMethods.Other : mp.PaymentMethod));
        }

        TotalDiscounts = filteredOrders.Sum(o => o.DiscountCents);
        OnlineRevenue = filteredOrders.Sum(o => o.TotalCents);
        RecordedRevenue = filteredManual.Sum(p => p.AmountCents);
        OrderCount = filteredOrders.Count + filteredManual.Count;
        TotalRollsSold = saleLines.Sum(l => l.Quantity);

        Products = saleLines
            .GroupBy(l => (l.ProductId, Name: l.ProductId is null ? l.Name : null))
            .Select(group => new ProductMargin(
                group.Key.ProductId is { } id && productNames.TryGetValue(id, out string? name) ? name : group.First().Name,
                group.Sum(l => l.Quantity),
                group.Sum(l => l.RevenueCents),
                group.Sum(l => (long)(l.UnitCostCents ?? 0) * l.Quantity),
                group.Count(l => l.UnitCostCents is null)))
            .OrderBy(p => p.MissingCosts > 0)
            .ThenByDescending(p => p.MarginCents)
            .ThenBy(p => p.Name)
            .ToList();

        // Build Month-by-Month P&L (chronological for cumulative sums, then reverse for table)
        var monthKeys = new SortedSet<string>(StringComparer.Ordinal);
        foreach (Order o in filteredOrders)
        {
            DateOnly d = DateOnly.FromDateTime(o.CreatedAt.UtcDateTime);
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

        var usdCulture = CultureInfo.GetCultureInfo("en-US");
        var chronologicalPnl = new List<MonthlyPnlRow>();
        long runningRev = 0;
        long runningNet = 0;
        foreach (string key in monthKeys)
        {
            int year = int.Parse(key[..4], CultureInfo.InvariantCulture);
            int month = int.Parse(key[5..7], CultureInfo.InvariantCulture);
            string label = new DateOnly(year, month, 1).ToString("MMM yyyy", usdCulture);

            var mOrders = filteredOrders.Where(o =>
            {
                DateOnly d = DateOnly.FromDateTime(o.CreatedAt.UtcDateTime);
                return d.Year == year && d.Month == month;
            }).ToList();
            var mManual = filteredManual.Where(p => p.Date.Year == year && p.Date.Month == month).ToList();
            var mPurchases = Purchases.Where(p => p.Date.Year == year && p.Date.Month == month).ToList();

            long onlineSales = mOrders.Sum(o => o.TotalCents);
            long manualSales = mManual.Sum(p => p.AmountCents);
            long discounts = mOrders.Sum(o => o.DiscountCents);
            long bakeCosts =
                mOrders.SelectMany(o => o.Items).Sum(i => (long)(i.UnitCostCents ?? 0) * i.Quantity) +
                mManual.Sum(p => (long)(p.UnitCostCents ?? 0) * p.Quantity);
            long otherExp = mPurchases.Where(p => !p.IncludedInBakeCosts).Sum(p => p.AmountCents);
            long net = onlineSales + manualSales - bakeCosts - otherExp;
            int rolls = mOrders.SelectMany(o => o.Items).Sum(i => i.Quantity) + mManual.Sum(p => p.Quantity);

            runningRev += onlineSales + manualSales;
            runningNet += net;

            chronologicalPnl.Add(new MonthlyPnlRow(
                key,
                label,
                mOrders.Count + mManual.Count,
                rolls,
                onlineSales,
                manualSales,
                discounts,
                bakeCosts,
                otherExp,
                net,
                runningRev,
                runningNet));
        }

        MonthlyPnl = chronologicalPnl.AsEnumerable().Reverse().ToList();

        // Build unified permanent ledger
        var ledger = new List<LedgerEntry>();
        foreach (Order o in filteredOrders)
        {
            DateOnly d = DateOnly.FromDateTime(o.CreatedAt.UtcDateTime);
            string itemsDesc = string.Join(", ", o.Items.Select(i => $"{i.Quantity}× {i.ProductName}"));
            if (o.DiscountCents > 0 && !string.IsNullOrWhiteSpace(o.PromoCode))
            {
                itemsDesc += $" (Promo {o.PromoCode} −{Format.Money(o.DiscountCents)})";
            }

            long? cost = o.Items.All(i => i.UnitCostCents.HasValue)
                ? o.Items.Sum(i => (long)i.UnitCostCents!.Value * i.Quantity)
                : null;
            ledger.Add(new LedgerEntry(
                d,
                "Online Sale",
                "Stripe",
                $"Order #{o.Id}",
                itemsDesc,
                customerEmails.GetValueOrDefault(o.CustomerId) ?? "Customer",
                o.TotalCents,
                cost,
                false));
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
                false));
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
                !p.IncludedInBakeCosts,
                p.Id));
        }

        Ledger = ledger.OrderByDescending(x => x.Date).ThenBy(x => x.Type).ToList();

        // Build Chart.js dataset payload
        var channelTotals = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        if (OnlineRevenue > 0)
        {
            channelTotals["Online (Stripe)"] = OnlineRevenue;
        }
        foreach (ManualPayment mp in filteredManual)
        {
            string method = string.IsNullOrWhiteSpace(mp.PaymentMethod) ? PaymentMethods.Other : mp.PaymentMethod;
            channelTotals[method] = channelTotals.GetValueOrDefault(method) + mp.AmountCents;
        }

        var expenseByCategory = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        if (BakeCosts > 0)
        {
            expenseByCategory["Bake costs (COGS)"] = BakeCosts;
        }
        foreach (Purchase p in Purchases.Where(x => !x.IncludedInBakeCosts))
        {
            string cat = string.IsNullOrWhiteSpace(p.Category) ? PurchaseCategories.Other : p.Category;
            expenseByCategory[cat] = expenseByCategory.GetValueOrDefault(cat) + p.AmountCents;
        }

        // Build Sankey flows: Money In by payment channel -> Costs & Expenses by category + Net Profit
        string[] inColors = ["#24477e", "#3d6b99", "#5b84b1", "#2b8a8a", "#6d5b97", "#7c6855"];
        var sankeyIn = new List<(string Label, long AmountCents, string Color)>();
        int inIdx = 0;
        foreach (KeyValuePair<string, long> kv in channelTotals.OrderByDescending(x => x.Value))
        {
            sankeyIn.Add((kv.Key, kv.Value, inColors[inIdx++ % inColors.Length]));
        }
        if (EstimatedNet < 0)
        {
            sankeyIn.Add(("Uncovered costs", -EstimatedNet, "#a01f25"));
        }
        SankeyIn = sankeyIn;

        string[] outColors = ["#c27c2c", "#a01f25", "#b55d3c", "#8c4a5e", "#7d6b4f", "#5e6f82", "#9c6f44"];
        var sankeyOut = new List<(string Label, long AmountCents, string Color)>();
        int outIdx = 0;
        foreach (KeyValuePair<string, long> kv in expenseByCategory.OrderByDescending(x => x.Value))
        {
            sankeyOut.Add((kv.Key, kv.Value, outColors[outIdx++ % outColors.Length]));
        }
        if (EstimatedNet > 0)
        {
            sankeyOut.Add(($"Estimated net ({NetMarginPercent:0.0}%)", EstimatedNet, "#1a6b4e"));
        }
        SankeyOut = sankeyOut;

        var chartPayload = new
        {
            monthly = new
            {
                labels = chronologicalPnl.Select(m => m.MonthLabel).ToArray(),
                onlineSales = chronologicalPnl.Select(m => Math.Round(m.OnlineSalesCents / 100.0, 2)).ToArray(),
                manualSales = chronologicalPnl.Select(m => Math.Round(m.ManualSalesCents / 100.0, 2)).ToArray(),
                costs = chronologicalPnl.Select(m => Math.Round((m.BakeCostsCents + m.ExpensesCents) / 100.0, 2)).ToArray(),
                netProfit = chronologicalPnl.Select(m => Math.Round(m.NetProfitCents / 100.0, 2)).ToArray(),
                cumulativeRevenue = chronologicalPnl.Select(m => Math.Round(m.CumulativeRevenueCents / 100.0, 2)).ToArray(),
                cumulativeNet = chronologicalPnl.Select(m => Math.Round(m.CumulativeNetCents / 100.0, 2)).ToArray(),
            }
        };
        ChartsJson = JsonSerializer.Serialize(chartPayload);
    }
}
