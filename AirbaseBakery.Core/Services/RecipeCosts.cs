using System.Text.RegularExpressions;
using AirbaseBakery.Core.Models;

namespace AirbaseBakery.Core.Services;

/// <param name="Cents">Null when there is no recipe or a price is missing.</param>
/// <param name="MissingPrices">Ingredients without a price, or with one that can't be compared with the recipe's unit.</param>
public sealed record RecipeCost(decimal? Cents, IReadOnlyList<string> MissingPrices);

/// <summary>What the ingredients of one roll cost.</summary>
public static partial class RecipeCosts
{
    /// <summary>A bake's own ingredients, then those of its shared parts. Both have to be loaded.</summary>
    public static IEnumerable<RecipeLine> LinesOf(Product product) =>
        product.RecipeIngredients.OrderBy(x => x.SortOrder).ThenBy(x => x.Id).Cast<RecipeLine>()
            .Concat(product.Parts.OrderBy(x => x.Id).SelectMany(x => x.Lines.OrderBy(line => line.SortOrder).ThenBy(line => line.Id)));

    public static RecipeCost PerRoll(IEnumerable<RecipeLine> lines, IReadOnlyDictionary<string, PantryItem> pantry)
    {
        decimal cents = 0m;
        bool any = false;
        List<string> missing = [];
        foreach (RecipeLine line in lines)
        {
            any = true;
            string name = line.Name.Trim();
            if (IsWater(name))
            {
                continue;
            }

            if (pantry.GetValueOrDefault(name) is { PackageAmount: decimal amount and > 0m, PackageUnit: { } unit, PackagePriceCents: { } price }
                && Measures.Convert(line.Quantity / Math.Max(1, line.PerRolls), line.Unit, unit, name) is { } needed)
            {
                cents += needed * price / amount;
            }
            else if (!missing.Contains(name, StringComparer.OrdinalIgnoreCase))
            {
                missing.Add(name);
            }
        }

        return new RecipeCost(any && missing.Count == 0 ? cents : null, missing);
    }

    /// <summary>Water from the tap, however warm. Not rose water or coconut water, which are bought.</summary>
    public static bool IsWater(string name) => TapWater().IsMatch(name);

    [GeneratedRegex(@"^\s*(?:(?:very|warm|lukewarm|hot|cold|cool|ice|iced|tap|boiling)\s+)*water\s*(?:[,(].*)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex TapWater();
}
