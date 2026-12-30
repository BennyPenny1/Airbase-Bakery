using System.Globalization;
using AirbaseBakery.Core.Models;

namespace AirbaseBakery.Core.Services;

/// <summary>Works out whether a part of a recipe that was read is one the owner already has.</summary>
public static class RecipeLinks
{
    /// <summary>Amounts for a roll this close are the same recipe.</summary>
    private const decimal Close = 0.15m;

    /// <summary>A saved part in one line, for the AI: "Plain dough (Dough), for 12 rolls: 4 cups flour; 2 each eggs".</summary>
    public static string Describe(RecipePart part)
    {
        int rolls = part.Lines.Select(l => l.PerRolls).DefaultIfEmpty(1).Max();
        IEnumerable<string> lines = part.Lines.OrderBy(l => l.SortOrder).Select(l =>
            $"{Math.Round(l.Quantity * rolls / Math.Max(1, l.PerRolls), 3).ToString("0.###", CultureInfo.InvariantCulture)} {l.Unit} {l.Name}");
        return $"{part.Name} ({part.Kind}), for {rolls} rolls: {string.Join("; ", lines)}";
    }

    /// <summary>Links a part to the saved one it is. What the AI says is checked against the ingredients.</summary>
    /// <param name="recipeRolls">How many rolls the whole recipe makes.</param>
    /// <param name="sameAs">The saved part's name according to the AI, or null.</param>
    public static RecipeReadPart Link(RecipeReadPart read, int? recipeRolls, string? sameAs, IReadOnlyCollection<RecipePart> known)
    {
        RecipePart? named = Find(sameAs) ?? Find(read.Name);
        if (read.Lines.Count == 0)
        {
            return named is null ? read : LinkTo(named, false);
        }

        int? rolls = read.Rolls ?? recipeRolls;
        if (named is not null && HasSameIngredients(read, named))
        {
            return LinkTo(named, !HasSameAmounts(read, rolls, named));
        }

        // The recipe can call it something else, so it has to be the same in every way.
        RecipePart? twin = known.FirstOrDefault(p => p.Kind == read.Kind && HasSameIngredients(read, p) && HasSameAmounts(read, rolls, p));
        if (twin is not null)
        {
            return LinkTo(twin, false);
        }

        // It isn't the saved part it is named after, so it needs another name.
        return Find(read.Name) is null ? read : read with { Name = null };

        RecipePart? Find(string? name) => known.FirstOrDefault(p => string.Equals(p.Name, name?.Trim(), StringComparison.OrdinalIgnoreCase));

        RecipeReadPart LinkTo(RecipePart part, bool differs) => read with { SameAs = new KnownPart(part.Id, part.Name), Differs = differs };
    }

    /// <summary>Water doesn't count: recipes often leave it out.</summary>
    private static bool HasSameIngredients(RecipeReadPart read, RecipePart part)
    {
        List<string> a = read.Lines.Select(l => l.Name).Where(n => !RecipeCosts.IsWater(n)).ToList();
        List<string> b = part.Lines.Select(l => l.Name).Where(n => !RecipeCosts.IsWater(n)).ToList();
        return b.Count > 0 && a.All(x => b.Exists(y => IngredientNames.IsSame(x, y))) && b.All(x => a.Exists(y => IngredientNames.IsSame(x, y)));
    }

    private static bool HasSameAmounts(RecipeReadPart read, int? rolls, RecipePart part)
    {
        // Without a number of its own, it can still be the saved one word for word.
        int count = rolls ?? part.Lines.Select(l => l.PerRolls).DefaultIfEmpty(1).Max();
        foreach (RecipeReadLine line in read.Lines)
        {
            if (part.Lines.Find(l => IngredientNames.IsSame(l.Name, line.Name)) is not { } saved)
            {
                continue;
            }

            if (!IsClose(line.Quantity / count, line.Unit, saved))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Whether an amount for one bake is about what the saved line uses for one.</summary>
    internal static bool IsClose(decimal amountForOne, string unit, RecipeLine saved)
    {
        decimal savedAmount = saved.Quantity / Math.Max(1, saved.PerRolls);
        return Measures.Convert(amountForOne, unit, saved.Unit, saved.Name) is { } amount && Math.Abs(amount - savedAmount) <= savedAmount * Close;
    }
}
