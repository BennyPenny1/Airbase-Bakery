using System.Globalization;
using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Services;
using AirbaseBakery.UI.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.UI.Pages.Owner;

public class PlannerModel(
    StoreDbContext db,
    StoreCalendar calendar,
    PickupScheduleService schedule,
    Pantry pantry,
    AiHelper ai,
    OrderNotifications notifications,
    PickupRuns runs,
    OrderCustomers customers) : PageModel
{
    public PickupRun Run { get; private set; } = null!;

    /// <summary>Customers on the payment page, whose rolls may still be added.</summary>
    public int StillPaying { get; private set; }

    public enum OrderingStatusState
    {
        Open,
        CutoffPassed,
        StoppedManually
    }

    public sealed record BakeBreakdownRow(
        int? ProductId,
        string ProductName,
        string? ImagePath,
        int RegularRolls,
        int CustomRolls,
        int TotalRolls,
        int? StockLimit,
        int? RemainingStock,
        bool IsOnMenu,
        bool HasRecipe,
        ProductType? Type = null)
    {
        public IReadOnlyList<CustomerNotes> Notes { get; init; } = [];
    }

    [BindProperty(SupportsGet = true)]
    public int? PickupDayId { get; set; }

    [BindProperty(SupportsGet = true)]
    public DateOnly? Date { get; set; }

    public AiSetupView Ai { get; private set; } = null!;

    /// <summary>How much of each dough, filling and icing the orders need.</summary>
    public IReadOnlyList<BakeTicket> Tickets { get; private set; } = [];

    public DateOnly Today { get; private set; }
    public List<PickupDaySnapshot> UpcomingPickupDays { get; private set; } = [];
    public List<PickupDaySnapshot> AllPickupDays { get; private set; } = [];
    public PickupDaySnapshot? Selected { get; private set; }
    public OrderingStatusState OrderingStatus { get; private set; }
    public (string Text, string Pill) DateStatus { get; private set; }

    public int TotalPaidOrderCount { get; private set; }
    public int RegularPaidOrderCount { get; private set; }
    public int CustomPaidOrderCount { get; private set; }
    public int RegularRollsToBake { get; private set; }
    public int CustomRollsToBake { get; private set; }
    public int TotalRollsToBake { get; private set; }

    /// <summary>"30 rolls and 12 cookies".</summary>
    public string ToBake => BakeCount.OfAll(BakingBreakdown.Select(r => (r.Type, r.TotalRolls)));
    public long TotalPaidRevenueCents { get; private set; }

    public List<BakeBreakdownRow> BakingBreakdown { get; private set; } = [];
    public ShoppingList Shopping { get; private set; } = ShoppingList.Empty;

    public int ProductsMissingRecipeCount => BakingBreakdown.Count(r => r.TotalRolls > 0 && r.ProductId.HasValue && !r.HasRecipe);
    public int CustomUnlinkedItemsCount => BakingBreakdown.Count(r => r.TotalRolls > 0 && !r.ProductId.HasValue);

    /// <summary>
    /// Spoons and cups are rounded up to the next quarter, because nobody can measure 25.42 cups. Grams, millilitres
    /// and single things such as eggs are rounded up to whole ones.
    /// </summary>
    public static string FormatToBuy(decimal value, string unit)
    {
        unit = Measures.Tidy(unit);
        if (value > 0m && unit is ("g" or "ml" or "each"))
        {
            return Math.Max(1m, Math.Ceiling(Math.Round(value, 2))).ToString("0", CultureInfo.InvariantCulture);
        }

        if (value <= 0m || unit is not ("cups" or "tbsp" or "tsp"))
        {
            return FormatQuantity(value);
        }

        decimal quarters = Quarters(value);
        decimal whole = Math.Floor(quarters / 4m);
        string part = (int)(quarters % 4m) switch { 1 => "¼", 2 => "½", 3 => "¾", _ => string.Empty };
        return whole == 0m ? part : $"{whole:0} {part}".TrimEnd();
    }

    /// <summary>The amount with its unit, as it's said: "1 cup", "2 ½ cups", and just "3" for eggs.</summary>
    public static string AmountToBuy(decimal value, string unit) =>
        $"{FormatToBuy(value, unit)} {Measures.UnitFor(Measures.Tidy(unit) == "cups" ? Quarters(value) / 4m : value, unit)}".TrimEnd();

    /// <summary>Rounded up, and never nothing.</summary>
    private static decimal Quarters(decimal value) => Math.Max(1m, Math.Ceiling(Math.Round(value * 4m, 2)));

    public static string FormatQuantity(decimal value)
    {
        if (value <= 0m)
        {
            return "0";
        }

        decimal scaled8 = value * 8m;
        if (Math.Abs(scaled8 - Math.Round(scaled8)) < 0.0005m)
        {
            return Math.Round(value, 3, MidpointRounding.AwayFromZero).ToString("0.###", CultureInfo.InvariantCulture);
        }

        decimal rounded2 = Math.Round(value, 2, MidpointRounding.AwayFromZero);
        if (rounded2 == 0m)
        {
            decimal rounded3 = Math.Round(value, 3, MidpointRounding.AwayFromZero);
            return rounded3 == 0m ? "< 0.01" : rounded3.ToString("0.###", CultureInfo.InvariantCulture);
        }

        return rounded2.ToString("0.##", CultureInfo.InvariantCulture);
    }

    public async Task OnGetAsync()
    {
        Ai = await AiSetupModel.LoadAsync(ai, HttpContext.RequestAborted);
        Today = calendar.Today;
        List<PickupDaySnapshot> all = await schedule.GetAllPickupDaysAsync();
        // A custom order can be for a day that was never opened to everyone. It still has to be baked.
        HashSet<DateOnly> scheduled = all.Select(d => d.PickupDay.Date).ToHashSet();
        List<DateOnly> orderDates = await db.Orders
            .Where(o => o.PaymentStatus == PaymentStatuses.Paid)
            .Select(o => o.PickupDate)
            .Distinct()
            .ToListAsync();
        // Nor is a private date forgotten while the customer still has to pay.
        orderDates = orderDates.Union(await PickupRuns.Waiting(db, Today).Select(o => o.PickupDate).ToListAsync()).ToList();
        all.AddRange(orderDates.Where(d => !scheduled.Contains(d)).Select(PickupDaySnapshot.Private));
        UpcomingPickupDays = all.Where(d => d.PickupDay.Date >= Today).OrderBy(d => d.PickupDay.Date).ToList();
        List<PickupDaySnapshot> past = all.Where(d => d.PickupDay.Date < Today).OrderByDescending(d => d.PickupDay.Date).ToList();
        AllPickupDays = [.. UpcomingPickupDays, .. past];

        if (PickupDayId is int pid)
        {
            Selected = AllPickupDays.FirstOrDefault(d => d.PickupDay.Id == pid && !d.IsPrivate);
        }
        else if (Date is DateOnly targetDate)
        {
            Selected = AllPickupDays.FirstOrDefault(d => d.PickupDay.Date == targetDate);
        }

        Run = await runs.LoadAsync(Selected?.PickupDay.Date, PickupStep.Bake, HttpContext.RequestAborted);
        Selected ??= AllPickupDays.FirstOrDefault(d => d.PickupDay.Date == Run.Date?.Date);
        if (Selected is null)
        {
            return;
        }

        DateStatus = (await PickupDateStatus.LoadAsync(calendar)).Of(Selected);
        OrderingStatus = Selected.PickupDay.OrdersClosedManually
            ? OrderingStatusState.StoppedManually
            : Selected.IsOrderCutoffPassed
                ? OrderingStatusState.CutoffPassed
                : OrderingStatusState.Open;

        List<Order> paidOrders = await db.Orders.AsNoTracking()
            .Include(o => o.Items)
            .Where(o => o.PickupDate == Selected.PickupDay.Date && o.PaymentStatus == PaymentStatuses.Paid)
            .ToListAsync();

        TotalPaidOrderCount = Handover.Group(paidOrders).Count;
        RegularPaidOrderCount = Handover.Group(paidOrders.Where(o => !o.IsCustomOrder)).Count;
        CustomPaidOrderCount = paidOrders.Count(o => o.IsCustomOrder);
        StillPaying = await notifications.CountStillPayingAsync(Selected.PickupDay.Date);
        TotalPaidRevenueCents = paidOrders.Sum(o => o.KeptCents);

        Dictionary<int, (int Regular, int Custom)> rollsByProductId = new();
        Dictionary<string, (string DisplayName, int Regular, int Custom)> unlinkedByName = new(StringComparer.OrdinalIgnoreCase);

        foreach (Order order in paidOrders)
        {
            foreach (OrderItem item in order.Bakes)
            {
                if (item.ProductId is int productId)
                {
                    (int reg, int cust) = rollsByProductId.GetValueOrDefault(productId);
                    rollsByProductId[productId] = order.IsCustomOrder
                        ? (reg, cust + item.Quantity)
                        : (reg + item.Quantity, cust);
                }
                else
                {
                    string key = NameOf(item);
                    (string displayName, int reg, int cust) = unlinkedByName.TryGetValue(key, out var existing)
                        ? existing
                        : (key, 0, 0);
                    unlinkedByName[key] = order.IsCustomOrder
                        ? (displayName, reg, cust + item.Quantity)
                        : (displayName, reg + item.Quantity, cust);
                }
            }
        }

        HashSet<int> productIds = Selected.Items.Select(i => i.Product.Id)
            .Concat(rollsByProductId.Keys)
            .ToHashSet();

        Dictionary<int, Product> productsById = productIds.Count == 0
            ? new Dictionary<int, Product>()
            : await db.Products.AsNoTracking()
                .Include(p => p.RecipeIngredients)
                .Include(p => p.Parts).ThenInclude(part => part.Lines)
                .Include(p => p.PartLinks)
                .AsSplitQuery()
                .Where(p => productIds.Contains(p.Id))
                .ToDictionaryAsync(p => p.Id);

        var rows = new List<BakeBreakdownRow>();
        var handledProductIds = new HashSet<int>();

        foreach (PickupDayItemSnapshot menuItem in Selected.Items)
        {
            int pidMenu = menuItem.Product.Id;
            handledProductIds.Add(pidMenu);
            (int reg, int cust) = rollsByProductId.GetValueOrDefault(pidMenu);
            productsById.TryGetValue(pidMenu, out Product? prod);

            rows.Add(new BakeBreakdownRow(
                ProductId: pidMenu,
                ProductName: menuItem.Product.Name,
                ImagePath: menuItem.Product.ImagePath,
                RegularRolls: reg,
                CustomRolls: cust,
                TotalRolls: reg + cust,
                StockLimit: menuItem.Item.StockLimit,
                RemainingStock: menuItem.RemainingStock,
                IsOnMenu: true,
                HasRecipe: HasRecipe(prod),
                Type: prod?.Type));
        }

        foreach ((int pidExtra, (int reg, int cust)) in rollsByProductId.OrderByDescending(kv => kv.Value.Regular + kv.Value.Custom))
        {
            if (handledProductIds.Contains(pidExtra))
            {
                continue;
            }

            productsById.TryGetValue(pidExtra, out Product? prod);
            string fallbackName = paidOrders
                .SelectMany(o => o.Bakes)
                .FirstOrDefault(i => i.ProductId == pidExtra)?.ProductName ?? $"Product #{pidExtra}";

            rows.Add(new BakeBreakdownRow(
                ProductId: prod is not null ? pidExtra : null,
                ProductName: prod?.Name ?? fallbackName,
                ImagePath: prod?.ImagePath,
                RegularRolls: reg,
                CustomRolls: cust,
                TotalRolls: reg + cust,
                StockLimit: null,
                RemainingStock: null,
                IsOnMenu: false,
                HasRecipe: HasRecipe(prod),
                Type: prod?.Type));
        }

        foreach ((string displayName, int reg, int cust) in unlinkedByName.Values.OrderByDescending(v => v.Regular + v.Custom))
        {
            rows.Add(new BakeBreakdownRow(
                ProductId: null,
                ProductName: displayName,
                ImagePath: null,
                RegularRolls: reg,
                CustomRolls: cust,
                TotalRolls: reg + cust,
                StockLimit: null,
                RemainingStock: null,
                IsOnMenu: false,
                HasRecipe: false));
        }

        Dictionary<int, OrderCustomer> people = await customers.FindAsync(paidOrders, HttpContext.RequestAborted);
        BakingBreakdown = rows.Select(r => r with
        {
            Notes = BakeNotes.Of(paidOrders, people, i => r.ProductId is { } id ? i.ProductId == id : NameOf(i).Equals(r.ProductName, StringComparison.OrdinalIgnoreCase))
        }).ToList();
        RegularRollsToBake = rows.Sum(r => r.RegularRolls);
        CustomRollsToBake = rows.Sum(r => r.CustomRolls);
        TotalRollsToBake = rows.Sum(r => r.TotalRolls);

        List<(Product, int)> bakes = rows
            .Where(r => r.TotalRolls > 0 && r.ProductId is int id && productsById.ContainsKey(id))
            .Select(r => (productsById[r.ProductId!.Value], r.TotalRolls))
            .ToList();
        Tickets = BakeTickets.Build(bakes);
        Shopping = ShoppingLists.Build(bakes, await pantry.GetAsync());
    }

    private static string NameOf(OrderItem item) => string.IsNullOrWhiteSpace(item.ProductName) ? "Custom bake" : item.ProductName.Trim();

    private static bool HasRecipe(Product? product) =>
        product is not null && RecipeCosts.LinesOf(product).Any();

    /// <summary>Takes an ingredient off the list because there is some at home, or puts it back.</summary>
    public async Task<IActionResult> OnPostHaveItAsync(string? name, bool haveIt, DateOnly date)
    {
        PantryItem? item = (await pantry.ListAsync())
            .Find(x => string.Equals(x.Name.Trim(), name?.Trim(), StringComparison.OrdinalIgnoreCase));
        if (item is not null)
        {
            item.HaveIt = haveIt;
            if (item.Id == 0)
            {
                db.PantryItems.Add(item);
            }

            await db.SaveChangesAsync();
        }

        return RedirectToPage(new { date = Format.Iso(date) });
    }

    public async Task<IActionResult> OnPostToggleOrdersClosedAsync(int pickupDayId, bool? closed = null)
    {
        PickupDay? day = await db.PickupDays.FindAsync(pickupDayId);
        if (day is null)
        {
            return NotFound();
        }

        await PickupDatesModel.ToggleOrdersAsync(this, day, closed, db, calendar, notifications);
        return RedirectToPage(new { pickupDayId = day.Id });
    }
}
