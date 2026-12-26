using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.Core.Services;

/// <summary>The ingredients the shop knows: how each is used, what it costs, and whether there is some at home.</summary>
public sealed class Pantry(StoreDbContext db)
{
    /// <summary>Every known ingredient by name, ignoring case.</summary>
    public async Task<Dictionary<string, PantryItem>> GetAsync(CancellationToken cancellationToken = default)
    {
        var known = new Dictionary<string, PantryItem>(StringComparer.OrdinalIgnoreCase);
        foreach (PantryItem item in await db.PantryItems.OrderBy(x => x.Id).ToListAsync(cancellationToken))
        {
            known.TryAdd(item.Name.Trim(), item);
        }

        return known;
    }

    /// <summary>Every known ingredient, plus the ones that are only in recipes so far. Those aren't saved yet: their Id is 0.</summary>
    public async Task<List<PantryItem>> ListAsync(CancellationToken cancellationToken = default)
    {
        Dictionary<string, PantryItem> known = await GetAsync(cancellationToken);
        List<RecipeLine> lines =
        [
            .. await db.ProductIngredients.AsNoTracking().OrderBy(x => x.Id).ToListAsync(cancellationToken),
            .. await db.Set<RecipePartIngredient>().AsNoTracking().OrderBy(x => x.Id).ToListAsync(cancellationToken)
        ];
        foreach (RecipeLine line in lines.Where(x => !string.IsNullOrWhiteSpace(x.Name)))
        {
            known.TryAdd(line.Name.Trim(), NewItem(line));
        }

        return known.Values.OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Learns the ingredients of a recipe that was just saved. Prices and what is at home stay as they are.</summary>
    public async Task RememberAsync(IEnumerable<RecipeLine> lines, CancellationToken cancellationToken = default)
    {
        Dictionary<string, PantryItem> known = await GetAsync(cancellationToken);
        foreach (RecipeLine line in lines.Where(x => !string.IsNullOrWhiteSpace(x.Name)))
        {
            PantryItem fresh = NewItem(line);
            if (known.TryGetValue(fresh.Name, out PantryItem? item))
            {
                item.Unit = fresh.Unit;
                item.Category = fresh.Category;
            }
            else
            {
                known[fresh.Name] = fresh;
                db.PantryItems.Add(fresh);
            }
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>Works out again what each bake costs, for the ones that take it from their recipe.</summary>
    public async Task UpdateCostsAsync(CancellationToken cancellationToken = default)
    {
        List<Product> products = await db.Products
            .Include(x => x.RecipeIngredients)
            .Include(x => x.Parts).ThenInclude(x => x.Lines)
            .AsSplitQuery()
            .Where(x => x.CostFromRecipe)
            .ToListAsync(cancellationToken);
        if (products.Count == 0)
        {
            return;
        }

        Dictionary<string, PantryItem> known = await GetAsync(cancellationToken);
        foreach (Product product in products)
        {
            decimal? cents = RecipeCosts.PerRoll(RecipeCosts.LinesOf(product), known).Cents;
            // A mistyped recipe can come to more than fits in the column.
            product.UnitCostCents = cents is { } cost ? (int)Math.Min(int.MaxValue, Math.Round(cost, MidpointRounding.AwayFromZero)) : null;
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    private static PantryItem NewItem(RecipeLine line) => new()
    {
        Name = line.Name.Trim(),
        Unit = Measures.Tidy(line.Unit),
        Category = IngredientCategories.All.Contains(line.Category) ? line.Category : IngredientCategories.Other
    };
}
