using AirbaseBakery.Core.Models;

namespace AirbaseBakery.Core.Services;

public sealed record GroceryBreakdownPart(string ProductName, decimal Quantity);

/// <param name="Packages">How many packages to buy, or null when nobody said what it is sold in.</param>
/// <param name="CostCents">What those packages cost.</param>
public sealed record GroceryItem(
    string Key,
    string Name,
    decimal TotalQuantity,
    string Unit,
    string Category,
    IReadOnlyList<GroceryBreakdownPart> Breakdown,
    long? Packages = null,
    decimal? PackageAmount = null,
    string? PackageUnit = null,
    long? CostCents = null);

public sealed record GroceryCategoryGroup(string Category, IReadOnlyList<GroceryItem> Items);

/// <param name="Groups">What to buy, by aisle.</param>
/// <param name="AtHome">Needed too, but the owner already has it.</param>
public sealed record ShoppingList(IReadOnlyList<GroceryCategoryGroup> Groups, IReadOnlyList<GroceryItem> AtHome)
{
    public static readonly ShoppingList Empty = new([], []);

    public int Count => Groups.Sum(x => x.Items.Count);
    public int WithoutPrice => Groups.Sum(x => x.Items.Count(item => item.CostCents is null));
    public long CostCents => Groups.Sum(x => x.Items.Sum(item => item.CostCents ?? 0));
}

/// <summary>Turns the rolls to bake into one list of ingredients to buy.</summary>
public static class ShoppingLists
{
    /// <param name="bakes">What to bake and how many rolls of it, with recipes and shared parts loaded.</param>
    /// <param name="pantry">Known ingredients by name, ignoring case.</param>
    public static ShoppingList Build(IEnumerable<(Product Product, int Rolls)> bakes, IReadOnlyDictionary<string, PantryItem> pantry)
    {
        // Usually one entry for a name. Units that can't be compared, such as cups and packs, keep one each.
        var byName = new Dictionary<string, List<Needed>>(StringComparer.OrdinalIgnoreCase);
        foreach ((Product product, int rolls) in bakes)
        {
            foreach (RecipeLine line in RecipeCosts.LinesOf(product))
            {
                decimal amount = rolls / (decimal)Math.Max(1, line.PerRolls) * line.Quantity;
                string name = line.Name.Trim();
                if (amount <= 0m || RecipeCosts.IsWater(name))
                {
                    continue;
                }

                if (!byName.TryGetValue(name, out List<Needed>? entries))
                {
                    byName[name] = entries = [];
                }

                string unit = line.Unit.Trim();
                Needed? entry = entries.Find(x => Measures.Convert(amount, unit, x.Unit, name) is not null);
                if (entry is null)
                {
                    string aisle = pantry.GetValueOrDefault(name)?.Category ?? line.Category;
                    entry = new Needed(name, unit, IngredientCategories.All.Contains(aisle) ? aisle : IngredientCategories.Other);
                    entries.Add(entry);
                }

                entry.Add(product.Name, Measures.Convert(amount, unit, entry.Unit, name)!.Value);
            }
        }

        List<GroceryItem> items = byName.Values
            .SelectMany(x => x)
            .Select(x => x.ToItem(pantry.GetValueOrDefault(x.Name)))
            .OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        ILookup<bool, GroceryItem> atHome = items.ToLookup(x => pantry.GetValueOrDefault(x.Name)?.HaveIt == true);
        return new ShoppingList(
            IngredientCategories.All
                .Select(category => new GroceryCategoryGroup(category, atHome[false].Where(x => x.Category == category).ToList()))
                .Where(x => x.Items.Count > 0)
                .ToList(),
            atHome[true].ToList());
    }

    /// <summary>Whole packages that cover what is needed. A tiny rounding error doesn't buy another one.</summary>
    public static long PackagesFor(decimal needed, decimal packageAmount) =>
        (long)Math.Max(1m, Math.Ceiling(Math.Round(needed / packageAmount, 4)));

    private sealed class Needed(string name, string unit, string category)
    {
        private readonly List<GroceryBreakdownPart> parts = [];

        public string Name => name;
        public string Unit => unit;

        public void Add(string productName, decimal amount)
        {
            int index = parts.FindIndex(x => string.Equals(x.ProductName, productName, StringComparison.OrdinalIgnoreCase));
            if (index < 0)
            {
                parts.Add(new GroceryBreakdownPart(productName, amount));
            }
            else
            {
                parts[index] = parts[index] with { Quantity = parts[index].Quantity + amount };
            }
        }

        public GroceryItem ToItem(PantryItem? known)
        {
            decimal total = parts.Sum(x => x.Quantity);
            // The checkboxes on the owner's phone are remembered by this key.
            string key = $"{category}|{name.ToLowerInvariant()}|{unit.ToLowerInvariant()}";
            var item = new GroceryItem(key, name, total, unit, category, parts);
            if (known is not { PackageAmount: decimal size and > 0m, PackageUnit: { } packageUnit }
                || Measures.Convert(total, unit, packageUnit, name) is not { } needed)
            {
                return item;
            }

            long packages = PackagesFor(needed, size);
            return item with { Packages = packages, PackageAmount = size, PackageUnit = packageUnit, CostCents = packages * known.PackagePriceCents };
        }
    }
}
