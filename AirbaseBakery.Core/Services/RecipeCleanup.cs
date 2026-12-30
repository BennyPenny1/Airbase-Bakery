using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.Core.Services;

/// <summary>One ingredient, as it is in both recipes.</summary>
/// <param name="First">The amount, or null when it isn't in there.</param>
public sealed record CleanupRow(string Name, string? First, string? Second, bool Differs);

/// <summary>Something that can be tidied up. Nothing changes until the owner accepts it.</summary>
/// <param name="Key">Says which one it is, also after the recipes were loaded again.</param>
public abstract record CleanupSuggestion(string Key);

/// <summary>A bake has a saved part typed out in its own recipe.</summary>
/// <param name="Stays">The bake's other ingredients, which stay in its own recipe.</param>
/// <param name="CostBefore">Cents for one. Null when a price is missing.</param>
public sealed record LinkSuggestion(
    string Key, Product Bake, RecipePart Part, IReadOnlyList<ProductIngredient> Replaced, IReadOnlyList<string> Stays,
    int Makes, IReadOnlyList<CleanupRow> Rows, int? CostBefore, int? CostAfter) : CleanupSuggestion(Key);

/// <summary>Two saved parts are the same recipe.</summary>
public sealed record MergeSuggestion(string Key, RecipePart Keep, RecipePart Other, int Makes, IReadOnlyList<CleanupRow> Rows) : CleanupSuggestion(Key);

/// <summary>An ingredient is written in two ways, such as "Egg" and "Eggs".</summary>
public sealed record NameSuggestion(string Key, IngredientName Keep, IngredientName Other) : CleanupSuggestion(Key);

/// <param name="Recipes">How many recipes it is in.</param>
/// <param name="Known">Its price, when it has one.</param>
public sealed record IngredientName(string Name, int Recipes, PantryItem? Known);

/// <summary>Finds recipes that can be tidied up, by comparing them. No AI is used.</summary>
public sealed class RecipeCleanup(StoreDbContext db, Pantry pantry)
{
    /// <summary>A part of one ingredient, such as chopped pecans, is too easily the same by chance.</summary>
    private const int FewestIngredients = 2;

    public async Task<IReadOnlyList<CleanupSuggestion>> FindAsync(CancellationToken cancellationToken = default)
    {
        List<Product> bakes = await db.Products
            .Include(p => p.RecipeIngredients)
            .Include(p => p.Parts).ThenInclude(p => p.Lines)
            .AsSplitQuery()
            .OrderBy(p => p.Name)
            .ToListAsync(cancellationToken);
        List<RecipePart> parts = await db.RecipeParts
            .Include(p => p.Lines)
            .Include(p => p.Products)
            .AsSplitQuery()
            .OrderBy(p => p.Id)
            .ToListAsync(cancellationToken);
        Dictionary<string, PantryItem> known = await pantry.GetAsync(cancellationToken);
        HashSet<string> dismissed = await db.DismissedCleanups.Select(d => d.Key).ToHashSetAsync(cancellationToken);

        // Names first: the same words make the rest easier to compare.
        return Names(bakes, parts, known)
            .Concat<CleanupSuggestion>(Merges(parts))
            .Concat(bakes.SelectMany(bake => parts.Select(part => Link(bake, part, known))).OfType<LinkSuggestion>())
            .Where(s => !dismissed.Contains(s.Key))
            .ToList();
    }

    /// <summary>Does what was suggested. Null when the recipes have changed since, and it no longer is.</summary>
    /// <param name="keepOther">Keeps the second recipe or name in place of the first.</param>
    public async Task<CleanupSuggestion?> AcceptAsync(string key, bool keepOther, CancellationToken cancellationToken = default)
    {
        CleanupSuggestion? suggestion = await FindAsync(key, cancellationToken);
        switch (suggestion)
        {
            case LinkSuggestion link:
                db.ProductIngredients.RemoveRange(link.Replaced);
                link.Bake.RecipeIngredients.RemoveAll(link.Replaced.Contains);
                link.Bake.Parts.Add(link.Part);
                break;
            case MergeSuggestion merge:
                (RecipePart keep, RecipePart other) = keepOther ? (merge.Other, merge.Keep) : (merge.Keep, merge.Other);
                foreach (Product bake in other.Products.ToList())
                {
                    ProductRecipePart old = bake.PartLinks.Single(l => l.PartsId == other.Id);
                    ProductRecipePart? kept = bake.PartLinks.SingleOrDefault(l => l.PartsId == keep.Id);
                    if (kept is null)
                    {
                        bake.PartLinks.Add(new ProductRecipePart { Part = keep, Note = old.Note });
                    }
                    else
                    {
                        kept.Note ??= old.Note;
                    }

                    bake.PartLinks.Remove(old);
                }

                // What was written down for the other one isn't lost with it.
                keep.Steps ??= other.Steps;
                keep.Notes = RecipeText.Join(keep.Notes, other.Notes, RecipeText.NotesLimit) ?? keep.Notes;
                db.RecipeParts.Remove(other);
                break;
            case NameSuggestion name:
                await RenameAsync(keepOther ? name.Keep : name.Other, keepOther ? name.Other : name.Keep, cancellationToken);
                break;
            default:
                return null;
        }

        await db.SaveChangesAsync(cancellationToken);
        await pantry.UpdateCostsAsync(cancellationToken);
        return suggestion;
    }

    /// <summary>Doesn't suggest it again.</summary>
    public async Task DismissAsync(string key, CancellationToken cancellationToken = default)
    {
        if (await FindAsync(key, cancellationToken) is not null)
        {
            db.DismissedCleanups.Add(new DismissedCleanup { Key = key });
            await db.SaveChangesAsync(cancellationToken);
        }
    }

    private async Task<CleanupSuggestion?> FindAsync(string key, CancellationToken cancellationToken) =>
        (await FindAsync(cancellationToken)).FirstOrDefault(s => s.Key == key);

    private async Task RenameAsync(IngredientName from, IngredientName to, CancellationToken cancellationToken)
    {
        List<RecipeLine> lines =
        [
            .. await db.ProductIngredients.ToListAsync(cancellationToken),
            .. await db.Set<RecipePartIngredient>().ToListAsync(cancellationToken)
        ];
        foreach (RecipeLine line in lines.Where(l => IsNamed(l, from.Name)))
        {
            line.Name = to.Name;
        }

        if (from.Known is not { } old)
        {
            return;
        }

        if (to.Known is not { } kept)
        {
            old.Name = to.Name;
            return;
        }

        if (kept.PackagePriceCents is null)
        {
            (kept.PackageAmount, kept.PackageUnit, kept.PackagePriceCents) = (old.PackageAmount, old.PackageUnit, old.PackagePriceCents);
        }

        db.PantryItems.Remove(old);
    }

    private static IEnumerable<NameSuggestion> Names(List<Product> bakes, List<RecipePart> parts, Dictionary<string, PantryItem> known)
    {
        List<IReadOnlyList<RecipeLine>> recipes = [.. bakes.Select(b => b.RecipeIngredients), .. parts.Select(p => p.Lines)];
        List<IngredientName> names = recipes.SelectMany(r => r).Select(l => l.Name.Trim()).Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(name => new IngredientName(name, recipes.Count(r => r.Any(l => IsNamed(l, name))), known.GetValueOrDefault(name)))
            .OrderByDescending(n => n.Recipes)
            .ThenByDescending(n => n.Known?.PackagePriceCents is not null)
            .ThenBy(n => n.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        return Pairs(names)
            .Where(p => IngredientNames.IsSame(p.First.Name, p.Second.Name))
            .Select(p => new NameSuggestion(
                "name:" + string.Join('|', new[] { p.First.Name.ToLowerInvariant(), p.Second.Name.ToLowerInvariant() }.Order(StringComparer.Ordinal)),
                p.First, p.Second));
    }

    private static IEnumerable<MergeSuggestion> Merges(List<RecipePart> parts) =>
        from pair in Pairs(parts.OrderByDescending(p => p.Products.Count).ThenBy(p => p.Id).ToList())
        where pair.First.Kind == pair.Second.Kind && pair.First.Lines.Count == pair.Second.Lines.Count
        let same = Match(pair.Second.Lines, pair.First)
        where same is not null && same.Count == pair.First.Lines.Count
        let makes = MakesOf(pair.First)
        select new MergeSuggestion(
            $"merge:{Math.Min(pair.First.Id, pair.Second.Id)}:{Math.Max(pair.First.Id, pair.Second.Id)}",
            pair.First, pair.Second, makes, Rows(pair.First, same, makes));

    private static LinkSuggestion? Link(Product bake, RecipePart part, Dictionary<string, PantryItem> known)
    {
        if (bake.Parts.Contains(part) || part.Lines.Count(l => !RecipeCosts.IsWater(l.Name)) < FewestIngredients ||
            Match(bake.RecipeIngredients, part) is not { } same)
        {
            return null;
        }

        List<ProductIngredient> replaced = same.Values.ToList();
        List<ProductIngredient> stays = bake.RecipeIngredients.Except(replaced).OrderBy(l => l.SortOrder).ToList();
        int makes = MakesOf(part);
        return new LinkSuggestion(
            $"link:{bake.Id}:{part.Id}", bake, part, replaced, stays.Select(l => l.Name).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
            makes, Rows(part, same, makes),
            CostOf(RecipeCosts.LinesOf(bake)), CostOf([.. stays, .. bake.Parts.SelectMany(p => p.Lines), .. part.Lines]));

        int? CostOf(IEnumerable<RecipeLine> lines) =>
            RecipeCosts.PerRoll(lines, known).Cents is { } cents and < int.MaxValue ? (int)Math.Round(cents, MidpointRounding.AwayFromZero) : null;
    }

    /// <summary>The line of a recipe for each line of the part, or null when it doesn't have them all in about the same amount.</summary>
    private static Dictionary<RecipeLine, T>? Match<T>(List<T> recipe, RecipePart part) where T : RecipeLine
    {
        var same = new Dictionary<RecipeLine, T>();
        foreach (RecipeLine line in part.Lines)
        {
            bool isWater = RecipeCosts.IsWater(line.Name);
            List<T> named = recipe.Where(l => isWater ? RecipeCosts.IsWater(l.Name) : IngredientNames.IsSame(l.Name, line.Name)).ToList();
            // An ingredient can be there twice, such as butter for the dough and for the icing. The nearest amount is the one.
            T? match = named
                .Where(l => !same.ContainsValue(l) && RecipeLinks.IsClose(ForOne(l), l.Unit, line))
                .MinBy(l => Math.Abs((Measures.Convert(ForOne(l), l.Unit, line.Unit, line.Name) ?? 0m) - ForOne(line)));
            if (match is not null)
            {
                same[line] = match;
            }
            else if (!isWater || named.Count > 0)
            {
                return null; // Only water may be missing: recipes often leave it out.
            }
        }

        return same.Count > 0 ? same : null;
    }

    /// <summary>Both amounts for the same number of bakes.</summary>
    private static List<CleanupRow> Rows<T>(RecipePart part, Dictionary<RecipeLine, T> same, int makes) where T : RecipeLine =>
        part.Lines.OrderBy(l => l.SortOrder).ThenBy(l => l.Id).Select(line =>
        {
            decimal saved = ForOne(line) * makes;
            string savedText = Measures.ToMeasure(saved, line.Unit);
            if (!same.TryGetValue(line, out T? other))
            {
                return new CleanupRow(line.Name, savedText, null, true);
            }

            decimal amount = ForOne(other) * makes;
            decimal compared = Measures.Convert(amount, other.Unit, line.Unit, line.Name) ?? 0m;
            return new CleanupRow(line.Name, savedText, Measures.ToMeasure(amount, other.Unit), Math.Abs(compared - saved) > saved * 0.01m);
        }).ToList();

    private static decimal ForOne(RecipeLine line) => line.Quantity / Math.Max(1, line.PerRolls);

    private static int MakesOf(RecipePart part) => part.Lines.Select(l => Math.Max(1, l.PerRolls)).DefaultIfEmpty(1).Max();

    private static bool IsNamed(RecipeLine line, string name) => string.Equals(line.Name.Trim(), name, StringComparison.OrdinalIgnoreCase);

    private static IEnumerable<(T First, T Second)> Pairs<T>(List<T> items) =>
        items.SelectMany((first, i) => items.Skip(i + 1).Select(second => (first, second)));
}
