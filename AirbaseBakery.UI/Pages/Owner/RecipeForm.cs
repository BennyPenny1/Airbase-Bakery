using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Services;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace AirbaseBakery.UI.Pages.Owner;

/// <summary>One recipe row in a form.</summary>
public class RecipeIngredientInput
{
    public string? Name { get; set; }
    public decimal? Quantity { get; set; }
    public string? Unit { get; set; } = "cups";

    /// <summary>Blank uses the "Makes … rolls" of the whole recipe.</summary>
    public int? PerRolls { get; set; }

    public string? Category { get; set; } = IngredientCategories.Baking;
}

/// <summary>A dough, filling or icing added while editing a bake.</summary>
public class NewPartInput
{
    public string? Kind { get; set; } = RecipePartKinds.Dough;
    public string? Name { get; set; }
    public int? RecipeMakes { get; set; } = RecipeForm.DefaultMakes;
    public List<RecipeIngredientInput> RecipeIngredients { get; set; } = [];

    /// <summary>What is different about it in this bake.</summary>
    public string? Note { get; set; }

    public bool IsEmpty => string.IsNullOrWhiteSpace(Name) && RecipeIngredients.All(r => string.IsNullOrWhiteSpace(r.Name) && r.Quantity is null);
}

/// <summary>What the recipe editor (_RecipeEditor) shows. Its boxes post as Input.RecipeIngredients and Input.RecipeMakes.</summary>
/// <param name="Bake">What a bake is made of, or null while editing a single part.</param>
public sealed record RecipeEditorModel(
    IReadOnlyList<RecipeIngredientInput> Lines, int? Makes, IReadOnlyList<PantryItem> Known, bool CanReadPhotos, BakePartsModel? Bake = null);

/// <param name="Saved">Every part there is, doughs first.</param>
/// <param name="Chosen">The ids of those this bake uses.</param>
/// <param name="Notes">The note each of those has for this bake.</param>
/// <param name="Added">New ones, not saved yet.</param>
public sealed record BakePartsModel(IReadOnlyList<RecipePart> Saved, IReadOnlyCollection<int> Chosen, IReadOnlyDictionary<int, string?> Notes, IReadOnlyList<NewPartInput> Added);

/// <summary>The rows of one recipe (_RecipeRows), whose boxes post under <paramref name="Prefix"/>.</summary>
public sealed record RecipeRowsModel(string Prefix, IReadOnlyList<RecipeIngredientInput> Lines, int? Makes);

/// <summary>Two recipes side by side (_CleanupRows).</summary>
/// <param name="IsSecondSaved">Whether the amounts of the second are the rows' own, so it reads from old to new.</param>
public sealed record CleanupRowsModel(string First, string Second, int Makes, IReadOnlyList<CleanupRow> Rows, bool IsSecondSaved);

/// <summary>Turns posted recipe rows into saved lines, and saved lines back into rows.</summary>
public static class RecipeForm
{
    public const int DefaultMakes = 12;
    private const int MaxMakes = 1000;

    /// <summary>The filled in rows as recipe lines. Says what is wrong with the others in <paramref name="state"/>.</summary>
    /// <param name="input">Where the rows were posted, such as "Input".</param>
    public static List<T> Check<T>(IReadOnlyList<RecipeIngredientInput> rows, int? makes, ModelStateDictionary state, string input = "Input")
        where T : RecipeLine, new()
    {
        List<T> lines = [];
        bool makesValid = makes is null or (>= 1 and <= MaxMakes);
        if (!makesValid)
        {
            state.AddModelError($"{input}.RecipeMakes", "Enter between 1 and 1,000.");
        }

        for (int i = 0; i < rows.Count; i++)
        {
            RecipeIngredientInput row = rows[i];
            bool hasName = !string.IsNullOrWhiteSpace(row.Name);
            bool hasQuantity = row.Quantity.HasValue;
            if (!hasName && !hasQuantity)
            {
                continue;
            }

            string prefix = $"{input}.RecipeIngredients[{i}]";
            bool rowValid = true;
            if (!hasName)
            {
                state.AddModelError($"{prefix}.Name", "Enter an ingredient name or remove this row.");
                rowValid = false;
            }
            else if (row.Name!.Trim().Length > 160)
            {
                state.AddModelError($"{prefix}.Name", "Ingredient name must be 160 characters or fewer.");
                rowValid = false;
            }

            if (!hasQuantity || row.Quantity!.Value <= 0 || row.Quantity.Value > 100000)
            {
                state.AddModelError($"{prefix}.Quantity", "Add an amount.");
                rowValid = false;
            }

            string unit = Measures.Tidy(row.Unit);
            if (unit.Length == 0)
            {
                state.AddModelError($"{prefix}.Unit", "Enter a unit (e.g. cups, oz, lbs).");
                rowValid = false;
            }
            else if (unit.Length > 40)
            {
                state.AddModelError($"{prefix}.Unit", "Unit must be 40 characters or fewer.");
                rowValid = false;
            }

            if (row.PerRolls is < 1 or > MaxMakes)
            {
                state.AddModelError($"{prefix}.PerRolls", "Makes must be between 1 and 1,000.");
                rowValid = false;
            }

            if (rowValid && makesValid)
            {
                lines.Add(new T
                {
                    Name = row.Name!.Trim(),
                    Quantity = Math.Round(row.Quantity!.Value, 3, MidpointRounding.AwayFromZero),
                    Unit = unit,
                    PerRolls = row.PerRolls ?? makes ?? DefaultMakes,
                    Category = IngredientCategories.All.Contains(row.Category ?? string.Empty) ? row.Category! : IngredientCategories.Baking,
                    SortOrder = lines.Count
                });
            }
        }

        return lines;
    }

    /// <summary>Saved lines as rows, all for the same number of rolls: the one most of them use.</summary>
    public static (List<RecipeIngredientInput> Rows, int Makes) Rows(IEnumerable<RecipeLine> lines)
    {
        List<RecipeLine> saved = lines.OrderBy(l => l.SortOrder).ThenBy(l => l.Id).ToList();
        int makes = saved.GroupBy(l => l.PerRolls)
            .OrderByDescending(g => g.Count())
            .ThenByDescending(g => g.Key)
            .Select(g => g.Key)
            .FirstOrDefault(DefaultMakes);
        return (saved.Select(l => new RecipeIngredientInput
        {
            Name = l.Name,
            Quantity = l.PerRolls == makes || l.PerRolls < 1
                ? l.Quantity
                : Math.Max(0.001m, Math.Round(l.Quantity * makes / l.PerRolls, 3, MidpointRounding.AwayFromZero)),
            Unit = l.Unit,
            Category = l.Category
        }).ToList(), makes);
    }
}
