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

    /// <summary>Everything there ever was, whatever dates are chosen.</summary>
    public FinanceTotals Lifetime { get; private set; } = FinanceTotals.None;

    /// <summary>The chosen dates.</summary>
    public FinanceTotals Totals { get; private set; } = FinanceTotals.None;

    public List<ProductMargin> Products { get; private set; } = [];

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

    /// <param name="Key">Year and month, as 2027-01.</param>
    public sealed record MonthlyPnlRow(string Key, string Label, FinanceTotals Totals, long CumulativeNetCents);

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
                AmountCents = Format.Cents(Input.Amount!.Value),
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
        long cents = Format.Cents(QuickPayment.Amount!.Value);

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

        payment.UnitCostCents = Format.Cents(unitCost);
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
                Usd(row.AmountCents),
                row.CostCents is { } c ? Usd(c) : string.Empty));
        }

        return File(Encoding.UTF8.GetBytes(sb.ToString()), "text/csv; charset=utf-8", $"airbase-bakery-ledger-{Today:yyyy-MM-dd}.csv");
    }

    public async Task<IActionResult> OnGetExportMonthlyPnlCsvAsync()
    {
        await LoadAsync();
        var sb = new StringBuilder();
        sb.AppendLine("Month,SalesCount,RollsSold,OnlineSalesUSD,ManualSalesUSD,TotalSalesUSD,PromosAndGiftsUSD,LoyaltyRewardsUSD,BakeCostsUSD,OperatingPurchasesUSD,NetProfitUSD,MarginPct,CumulativeNetUSD");
        // Sales are at menu prices, as on the page, so taking off every cost column leaves the net profit.
        foreach (MonthlyPnlRow month in MonthlyPnl)
        {
            sb.AppendLine(string.Join(",",
                Csv(month.Key),
                month.Totals.SaleCount,
                month.Totals.Rolls,
                Usd(month.Totals.OnlineAtMenuPrices),
                Usd(month.Totals.Recorded),
                Usd(month.Totals.SalesAtMenuPrices),
                Usd(month.Totals.PromosAndGifts),
                Usd(month.Totals.Rewards),
                Usd(month.Totals.BakeCosts),
                Usd(month.Totals.Expenses),
                Usd(month.Totals.Net),
                month.Totals.MarginPercent.ToString("0.0", CultureInfo.InvariantCulture),
                Usd(month.CumulativeNetCents)));
        }

        return File(Encoding.UTF8.GetBytes(sb.ToString()), "text/csv; charset=utf-8", $"airbase-bakery-monthly-pnl-{Today:yyyy-MM-dd}.csv");
    }

    private static string? FormatIso(DateOnly? d) => d is { } v ? Format.Iso(v) : null;

    private static string Csv(string? value) => Format.Csv(value);

    private static string Usd(long cents) => (cents / 100m).ToString("0.00", CultureInfo.InvariantCulture);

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

        Lifetime = new FinanceTotals(allPaidOrders, allManual, allPurchases);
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

        List<Order> filteredOrders = allPaidOrders.Where(o => InRange(calendar.DayOf(o.SoldAt))).ToList();
        List<ManualPayment> filteredManual = allManual.Where(p => InRange(p.Date)).ToList();
        List<Purchase> purchases = allPurchases.Where(p => InRange(p.Date)).ToList();
        Totals = new FinanceTotals(filteredOrders, filteredManual, purchases);

        // A discount or part refund is shared out over the order's lines, so the bakes add up to the sales above.
        var saleLines = new List<SaleLine>();
        foreach (Order order in filteredOrders)
        {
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

        // Added up month by month, then turned around for the table.
        static DateOnly MonthOf(DateOnly day) => new(day.Year, day.Month, 1);
        ILookup<DateOnly, Order> monthOrders = filteredOrders.ToLookup(o => MonthOf(calendar.DayOf(o.SoldAt)));
        ILookup<DateOnly, ManualPayment> monthPayments = filteredManual.ToLookup(p => MonthOf(p.Date));
        ILookup<DateOnly, Purchase> monthPurchases = purchases.ToLookup(p => MonthOf(p.Date));
        List<DateOnly> busy = [.. monthOrders.Select(m => m.Key), .. monthPayments.Select(m => m.Key), .. monthPurchases.Select(m => m.Key)];
        long runningNet = 0;
        // A quiet month still gets its place, or the charts would put March right next to July.
        for (DateOnly month = busy.DefaultIfEmpty().Min(); busy.Count > 0 && month <= busy.Max(); month = month.AddMonths(1))
        {
            var totals = new FinanceTotals([.. monthOrders[month]], [.. monthPayments[month]], [.. monthPurchases[month]]);
            runningNet += totals.Net;
            MonthlyPnl.Add(new MonthlyPnlRow(
                month.ToString("yyyy-MM", CultureInfo.InvariantCulture), month.ToString("MMM yyyy", CultureInfo.GetCultureInfo("en-US")), totals, runningNet));
        }

        MonthlyPnl.Reverse();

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

        foreach (Purchase p in purchases)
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
        long online = Totals.OnlineAtMenuPrices - Math.Min(0, Totals.PromosAndGifts) - Math.Min(0, Totals.Rewards);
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
        if (Totals.BakeCosts > 0)
        {
            expenseByCategory["Baking costs"] = Totals.BakeCosts;
        }
        if (Totals.PromosAndGifts > 0)
        {
            expenseByCategory["Promos & gifts"] = Totals.PromosAndGifts;
        }
        if (Totals.Rewards > 0)
        {
            expenseByCategory["Loyalty rewards"] = Totals.Rewards;
        }
        foreach (Purchase p in purchases.Where(x => !x.IncludedInBakeCosts))
        {
            string cat = string.IsNullOrWhiteSpace(p.Category) ? PurchaseCategories.Other : p.Category;
            expenseByCategory[cat] = expenseByCategory.GetValueOrDefault(cat) + p.AmountCents;
        }

        Flow = MoneyFlow.Build(channelTotals, expenseByCategory);

        // Sales at menu prices, as in the money flow, so what promos took off counts as a cost.
        var days = filteredOrders.Select(o => (Day: calendar.DayOf(o.SoldAt), Totals: new FinanceTotals([o], [], [])))
            .Concat(filteredManual.Select(p => (Day: p.Date, Totals: new FinanceTotals([], [p], []))))
            .Concat(purchases.Where(p => !p.IncludedInBakeCosts).Select(p => (Day: p.Date, Totals: new FinanceTotals([], [], [p]))))
            .GroupBy(entry => entry.Day)
            .OrderBy(day => day.Key);
        long salesSoFar = 0;
        long keptSoFar = 0;
        foreach (var day in days)
        {
            salesSoFar += day.Sum(entry => entry.Totals.SalesAtMenuPrices);
            keptSoFar += day.Sum(entry => entry.Totals.Net);
            RunningTotal.Add(new RunningDay(Format.Iso(day.Key), salesSoFar, keptSoFar));
        }

        TrendsJson = JsonSerializer.Serialize(
            new
            {
                months = MonthlyPnl.AsEnumerable().Reverse().Select(m => new
                {
                    name = m.Label[..3],
                    year = m.Label[4..],
                    sales = m.Totals.SalesAtMenuPrices,
                    kept = m.Totals.Net
                }),
                days = RunningTotal
            },
            JsonSerializerOptions.Web);
    }
}
