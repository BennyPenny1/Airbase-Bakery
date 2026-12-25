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
    OrderNotifications notifications) : PageModel
{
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
        bool HasRecipe);

    public sealed record GroceryBreakdownPart(string ProductName, decimal Quantity);

    public sealed record GroceryItem(
        string Key,
        string Name,
        decimal TotalQuantity,
        string Unit,
        string Category,
        IReadOnlyList<GroceryBreakdownPart> Breakdown);

    public sealed record GroceryCategoryGroup(
        string Category,
        IReadOnlyList<GroceryItem> Items);

    [BindProperty(SupportsGet = true)]
    public int? PickupDayId { get; set; }

    [BindProperty(SupportsGet = true)]
    public DateOnly? Date { get; set; }

    public DateOnly Today { get; private set; }
    public List<PickupDaySnapshot> UpcomingPickupDays { get; private set; } = [];
    public List<PickupDaySnapshot> AllPickupDays { get; private set; } = [];
    public PickupDaySnapshot? Selected { get; private set; }
    public OrderingStatusState OrderingStatus { get; private set; }

    public int TotalPaidOrderCount { get; private set; }
    public int RegularPaidOrderCount { get; private set; }
    public int CustomPaidOrderCount { get; private set; }
    public int RegularRollsToBake { get; private set; }
    public int CustomRollsToBake { get; private set; }
    public int TotalRollsToBake { get; private set; }
    public long TotalPaidRevenueCents { get; private set; }

    public List<BakeBreakdownRow> BakingBreakdown { get; private set; } = [];
    public List<GroceryCategoryGroup> ShoppingList { get; private set; } = [];

    public int TotalShoppingItems => ShoppingList.Sum(g => g.Items.Count);
    public int ProductsMissingRecipeCount => BakingBreakdown.Count(r => r.TotalRolls > 0 && r.ProductId.HasValue && !r.HasRecipe);
    public int CustomUnlinkedItemsCount => BakingBreakdown.Count(r => r.TotalRolls > 0 && !r.ProductId.HasValue);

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
        Today = calendar.Today;
        List<PickupDaySnapshot> all = await schedule.GetAllPickupDaysAsync();
        // A custom order can be for a day that was never opened to everyone. It still has to be baked.
        HashSet<DateOnly> scheduled = all.Select(d => d.PickupDay.Date).ToHashSet();
        List<DateOnly> orderDates = await db.Orders
            .Where(o => o.PaymentStatus == PaymentStatuses.Paid && o.PickupDate >= Today)
            .Select(o => o.PickupDate)
            .Distinct()
            .ToListAsync();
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

        Selected ??= UpcomingPickupDays.FirstOrDefault() ?? past.FirstOrDefault();
        if (Selected is null)
        {
            return;
        }

        OrderingStatus = Selected.PickupDay.OrdersClosedManually
            ? OrderingStatusState.StoppedManually
            : Selected.IsOrderCutoffPassed
                ? OrderingStatusState.CutoffPassed
                : OrderingStatusState.Open;

        List<Order> paidOrders = await db.Orders.AsNoTracking()
            .Include(o => o.Items)
            .Where(o => o.PickupDate == Selected.PickupDay.Date && o.PaymentStatus == PaymentStatuses.Paid)
            .ToListAsync();

        TotalPaidOrderCount = paidOrders.Count;
        RegularPaidOrderCount = paidOrders.Count(o => !o.IsCustomOrder);
        CustomPaidOrderCount = paidOrders.Count(o => o.IsCustomOrder);
        TotalPaidRevenueCents = paidOrders.Sum(o => o.TotalCents);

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
                    string key = item.ProductName.Trim();
                    if (string.IsNullOrWhiteSpace(key))
                    {
                        key = "Custom item";
                    }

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
                .Where(p => productIds.Contains(p.Id))
                .ToDictionaryAsync(p => p.Id);

        var rows = new List<BakeBreakdownRow>();
        var handledProductIds = new HashSet<int>();

        foreach (PickupDayItemSnapshot menuItem in Selected.Items)
        {
            int pidMenu = menuItem.Product.Id;
            handledProductIds.Add(pidMenu);
            (int reg, int cust) = rollsByProductId.GetValueOrDefault(pidMenu);
            int ingCount = productsById.TryGetValue(pidMenu, out Product? prod) ? prod.RecipeIngredients.Count : 0;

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
                HasRecipe: ingCount > 0));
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
            int ingCount = prod?.RecipeIngredients.Count ?? 0;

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
                HasRecipe: ingCount > 0));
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

        BakingBreakdown = rows;
        RegularRollsToBake = rows.Sum(r => r.RegularRolls);
        CustomRollsToBake = rows.Sum(r => r.CustomRolls);
        TotalRollsToBake = rows.Sum(r => r.TotalRolls);

        BuildShoppingList(rows, productsById);
    }

    public async Task<IActionResult> OnPostToggleOrdersClosedAsync(int pickupDayId)
    {
        PickupDay? day = await db.PickupDays.FindAsync(pickupDayId);
        if (day is null)
        {
            return NotFound();
        }

        day.OrdersClosedManually = !day.OrdersClosedManually;
        await db.SaveChangesAsync();

        if (day.OrdersClosedManually)
        {
            string? plannerPath = Url.Page("/Owner/Planner", new { pickupDayId = day.Id });
            string? plannerUrl = string.IsNullOrWhiteSpace(plannerPath)
                ? null
                : $"{Request.Scheme}://{Request.Host}{plannerPath}";
            bool summarySent = await notifications.SendPickupCutoffSummaryAsync(day.Id, plannerUrl);
            TempData.Success(summarySent
                ? $"Orders stopped for {Format.LongDate(day.Date)} — final bake counts are locked and your summary email has been sent."
                : $"Orders stopped for {Format.LongDate(day.Date)} — final bake counts are now locked in.");
        }
        else
        {
            bool cutoffAlreadyPassed = day.OrderCutoffDate is { } cutoff && calendar.Today > cutoff;
            TempData.Success(cutoffAlreadyPassed
                ? $"Manual stop cleared for {Format.LongDate(day.Date)}. Note: the scheduled cutoff date ({Format.Date(day.OrderCutoffDate!.Value)}) has already passed — edit the pickup date to extend ordering."
                : $"Orders reopened for {Format.LongDate(day.Date)}. Bake totals are live again.");
        }

        return RedirectToPage(new { pickupDayId = day.Id });
    }

    private void BuildShoppingList(List<BakeBreakdownRow> rows, Dictionary<int, Product> productsById)
    {
        var aggregated = new Dictionary<(string NameKey, string UnitKey, string Category), AggregatedIngredient>();

        foreach (BakeBreakdownRow row in rows)
        {
            if (row.TotalRolls <= 0 || row.ProductId is not int productId)
            {
                continue;
            }

            if (!productsById.TryGetValue(productId, out Product? product) || product.RecipeIngredients.Count == 0)
            {
                continue;
            }

            foreach (ProductIngredient ing in product.RecipeIngredients.OrderBy(i => i.SortOrder).ThenBy(i => i.Id))
            {
                decimal needed = (row.TotalRolls / (decimal)Math.Max(1, ing.PerRolls)) * ing.Quantity;
                if (needed <= 0m)
                {
                    continue;
                }

                string name = ing.Name.Trim();
                string unit = ing.Unit.Trim();
                string category = IngredientCategories.All.Contains(ing.Category)
                    ? ing.Category
                    : IngredientCategories.Other;

                var key = (name.ToLowerInvariant(), unit.ToLowerInvariant(), category);
                if (!aggregated.TryGetValue(key, out AggregatedIngredient? entry))
                {
                    entry = new AggregatedIngredient(
                        Key: $"{category}|{key.Item1}|{key.Item2}",
                        DisplayName: name,
                        DisplayUnit: unit,
                        Category: category);
                    aggregated[key] = entry;
                }

                entry.Add(row.ProductName, needed);
            }
        }

        var groups = new List<GroceryCategoryGroup>();
        foreach (string category in IngredientCategories.All)
        {
            List<GroceryItem> items = aggregated.Values
                .Where(x => x.Category == category)
                .OrderBy(x => x.DisplayName, StringComparer.OrdinalIgnoreCase)
                .Select(x => x.ToGroceryItem())
                .ToList();

            if (items.Count > 0)
            {
                groups.Add(new GroceryCategoryGroup(category, items));
            }
        }

        ShoppingList = groups;
    }

    private sealed class AggregatedIngredient(string Key, string DisplayName, string DisplayUnit, string Category)
    {
        private readonly Dictionary<string, decimal> _byProduct = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<string> _productOrder = [];

        public string Key { get; } = Key;
        public string DisplayName { get; } = DisplayName;
        public string DisplayUnit { get; } = DisplayUnit;
        public string Category { get; } = Category;
        public decimal Total { get; private set; }

        public void Add(string productName, decimal amount)
        {
            Total += amount;
            if (_byProduct.TryGetValue(productName, out decimal existing))
            {
                _byProduct[productName] = existing + amount;
            }
            else
            {
                _productOrder.Add(productName);
                _byProduct[productName] = amount;
            }
        }

        public GroceryItem ToGroceryItem()
        {
            List<GroceryBreakdownPart> parts = _productOrder
                .Select(p => new GroceryBreakdownPart(p, _byProduct[p]))
                .ToList();
            return new GroceryItem(Key, DisplayName, Total, DisplayUnit, Category, parts);
        }
    }
}
