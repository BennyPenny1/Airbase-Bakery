using System.Globalization;
using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Services;
using AirbaseBakery.UI.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.UI.Pages.Owner;

/// <summary>What every ingredient costs, for the shopping list and the cost of a roll.</summary>
[RequestFormLimits(ValueCountLimit = 6000)] // five boxes for each ingredient
public class IngredientPricesModel(StoreDbContext db, Pantry pantry, RecipeReader reader) : PageModel
{
    private const decimal MaxAmount = 100000m, MaxPrice = 1000m;

    [BindProperty]
    public List<PriceInput> Prices { get; set; } = [];

    public bool CanReadPhotos { get; private set; }

    /// <summary>What one ingredient is bought in, such as 5 lbs for $4.99.</summary>
    public sealed class PriceInput
    {
        public string? Name { get; set; }
        public string? Category { get; set; }
        public decimal? Amount { get; set; }
        public string? Unit { get; set; }
        public decimal? Price { get; set; }

        /// <summary>The recipe's unit, when the package can't be turned into it and so has no use for the price.</summary>
        [BindNever]
        public string? CantCompareWith { get; set; }
    }

    public async Task OnGetAsync(CancellationToken cancellationToken)
    {
        CanReadPhotos = await reader.IsOnAsync(cancellationToken);
        Prices = (await PricedItemsAsync(cancellationToken))
            .Select(item => new PriceInput
            {
                Name = item.Name,
                Category = item.Category,
                Amount = item.PackageAmount,
                Unit = item.PackageUnit,
                Price = item.PackagePriceCents / 100m,
                CantCompareWith = item.PackageUnit is { } unit && Measures.Convert(1m, item.Unit, unit, item.Name) is null ? item.Unit : null
            })
            .ToList();
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken cancellationToken)
    {
        for (int i = 0; i < Prices.Count; i++)
        {
            Check(Prices[i], $"{nameof(Prices)}[{i}].");
        }

        if (!ModelState.IsValid)
        {
            CanReadPhotos = await reader.IsOnAsync(cancellationToken);
            return Page();
        }

        Dictionary<string, PantryItem> items = (await PricedItemsAsync(cancellationToken))
            .ToDictionary(x => x.Name.Trim(), StringComparer.OrdinalIgnoreCase);
        var movedTo = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (PriceInput input in Prices)
        {
            string name = input.Name?.Trim() ?? string.Empty;
            if (!items.TryGetValue(name, out PantryItem? item))
            {
                continue;
            }

            if (input.Category is { } category && category != item.Category && IngredientCategories.All.Contains(category))
            {
                item.Category = movedTo[name] = category;
            }

            bool priced = input.Amount is not null;
            item.PackageAmount = priced ? Math.Round(input.Amount!.Value, 3) : null;
            item.PackageUnit = priced ? Measures.Tidy(input.Unit) : null;
            item.PackagePriceCents = priced ? (int)Math.Round(input.Price!.Value * 100m, MidpointRounding.AwayFromZero) : null;
            if (item.Id == 0)
            {
                db.PantryItems.Add(item);
            }
        }

        await MoveInRecipesAsync(movedTo, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        await pantry.UpdateCostsAsync(cancellationToken);
        TempData.Success("Prices saved.");
        return RedirectToPage();
    }

    private void Check(PriceInput input, string prefix)
    {
        if (input.Amount is { } amount && (Math.Round(amount, 3) <= 0m || amount > MaxAmount))
        {
            ModelState.AddModelError(prefix + nameof(input.Amount), "Enter more than 0.");
        }

        if (input.Price is < 0m or > MaxPrice)
        {
            ModelState.AddModelError(prefix + nameof(input.Price), "Enter $0 to $1,000.");
        }

        if (input.Amount is null && input.Price is not null)
        {
            ModelState.AddModelError(prefix + nameof(input.Amount), "How much is in it?");
        }

        if (input.Amount is not null && input.Price is null)
        {
            ModelState.AddModelError(prefix + nameof(input.Price), "Add the price.");
        }

        if ((input.Amount is not null || input.Price is not null) && !Measures.IsKnown(input.Unit))
        {
            ModelState.AddModelError(prefix + nameof(input.Unit), "Choose a unit.");
        }
    }

    /// <summary>Recipes keep the aisle too, and would put the old one back the next time they are saved.</summary>
    private async Task MoveInRecipesAsync(Dictionary<string, string> movedTo, CancellationToken cancellationToken)
    {
        if (movedTo.Count == 0)
        {
            return;
        }

        List<RecipeLine> lines =
        [
            .. await db.ProductIngredients.ToListAsync(cancellationToken),
            .. await db.Set<RecipePartIngredient>().ToListAsync(cancellationToken)
        ];
        foreach (RecipeLine line in lines)
        {
            line.Category = movedTo.GetValueOrDefault(line.Name.Trim(), line.Category);
        }
    }

    /// <summary>Every ingredient that costs something.</summary>
    private async Task<List<PantryItem>> PricedItemsAsync(CancellationToken cancellationToken) =>
        (await pantry.ListAsync(cancellationToken)).Where(x => !RecipeCosts.IsWater(x.Name)).ToList();

    public static string? Number(decimal? value, string format) => value?.ToString(format, CultureInfo.InvariantCulture);
}
