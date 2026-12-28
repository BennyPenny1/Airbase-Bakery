using System.ComponentModel.DataAnnotations;
using System.Text.RegularExpressions;

namespace AirbaseBakery.Core.Models;

/// <summary>One line of a recipe: how much of something goes into <see cref="PerRolls"/> rolls.</summary>
public abstract class RecipeLine
{
    public int Id { get; set; }

    [Required]
    [MaxLength(160)]
    public string Name { get; set; } = string.Empty;

    public decimal Quantity { get; set; }

    [Required]
    [MaxLength(40)]
    public string Unit { get; set; } = "cups";

    /// <summary>Number of rolls this quantity covers (e.g. 12 for a dozen-roll batch, or 1 per roll).</summary>
    public int PerRolls { get; set; } = 12;

    [MaxLength(60)]
    public string Category { get; set; } = IngredientCategories.Baking;

    public int SortOrder { get; set; }
}

/// <summary>A recipe line of one bake.</summary>
public class ProductIngredient : RecipeLine
{
    public int ProductId { get; set; }
    public Product Product { get; set; } = null!;
}

/// <summary>What a part of a bake is. Bakers make them in this order.</summary>
public static class RecipePartKinds
{
    public const string Dough = "Dough";
    public const string Filling = "Filling";
    public const string Icing = "Icing";
    public const string Topping = "Topping";

    public static readonly IReadOnlyList<string> All = [Dough, Filling, Icing, Topping];

    public static int OrderOf(string? kind) => All.ToList().IndexOf(kind ?? string.Empty) is >= 0 and var order ? order : All.Count;
}

/// <summary>The steps and notes of a recipe, with one of them on each line.</summary>
public static partial class RecipeText
{
    public const int StepsLimit = 4000;
    public const int NotesLimit = 2000;

    /// <summary>The filled in lines, without the numbers someone typed in front of them.</summary>
    public static IReadOnlyList<string> Lines(string? text) => (text ?? string.Empty)
        .Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
        .Select(l => TypedNumber().Replace(l, string.Empty))
        .Where(l => l.Length > 0)
        .ToList();

    /// <summary>Both texts under each other, or null when that is too long.</summary>
    public static string? Join(string? first, string? second, int limit)
    {
        string both = string.Join('\n', new[] { first.TrimToNull(), second.TrimToNull() }.OfType<string>());
        return both.Length <= limit ? both : null;
    }

    [GeneratedRegex(@"^\d{1,2}[.)]\s+")]
    private static partial Regex TypedNumber();
}

/// <summary>A dough, filling, icing or topping with its own recipe. Bakes are made of them and can share one; changing it changes every bake that uses it.</summary>
public class RecipePart
{
    public const int NameLimit = 80;

    public int Id { get; set; }

    [Required]
    [MaxLength(NameLimit)]
    public string Name { get; set; } = string.Empty;

    /// <summary>One of <see cref="RecipePartKinds.All"/>.</summary>
    [Required]
    [MaxLength(20)]
    public string Kind { get; set; } = RecipePartKinds.Dough;

    /// <summary>How to make it, one step on each line.</summary>
    [MaxLength(RecipeText.StepsLimit)]
    public string? Steps { get; set; }

    /// <summary>What to remember next time, one note on each line.</summary>
    [MaxLength(RecipeText.NotesLimit)]
    public string? Notes { get; set; }

    public List<RecipePartIngredient> Lines { get; set; } = [];
    public List<Product> Products { get; set; } = [];
}

/// <summary>A part that a bake is made of, with what is different about it in that bake.</summary>
public class ProductRecipePart
{
    public const int NoteLimit = 200;

    public int PartsId { get; set; }
    public RecipePart Part { get; set; } = null!;

    public int ProductsId { get; set; }
    public Product Bake { get; set; } = null!;

    /// <summary>What to remember about the part in this bake only, such as "roll it thinner". <see cref="RecipePart.Notes"/> is for every bake.</summary>
    [MaxLength(NoteLimit)]
    public string? Note { get; set; }
}

/// <summary>A recipe line of a part.</summary>
public class RecipePartIngredient : RecipeLine
{
    public int PartId { get; set; }
    public RecipePart Part { get; set; } = null!;
}

/// <summary>A cleanup the owner said no to, so it isn't suggested again.</summary>
public class DismissedCleanup
{
    public int Id { get; set; }

    /// <summary>What it was about, such as "link:12:3" (see RecipeCleanup).</summary>
    [Required]
    [MaxLength(400)]
    public string Key { get; set; } = string.Empty;
}

/// <summary>What the shop knows about an ingredient, whichever recipe it is in. Recipes find it by name, ignoring case.</summary>
public class PantryItem
{
    public int Id { get; set; }

    [Required]
    [MaxLength(160)]
    public string Name { get; set; } = string.Empty;

    /// <summary>The unit and aisle it was last used with, filled in the next time its name is typed.</summary>
    [Required]
    [MaxLength(40)]
    public string Unit { get; set; } = "cups";

    [MaxLength(60)]
    public string Category { get; set; } = IngredientCategories.Baking;

    /// <summary>The package it is bought in, such as 5 lbs for $4.99. Null until the owner fills it in.</summary>
    public decimal? PackageAmount { get; set; }

    [MaxLength(40)]
    public string? PackageUnit { get; set; }

    public int? PackagePriceCents { get; set; }

    /// <summary>Already at home, so it stays off the shopping list until the owner puts it back.</summary>
    public bool HaveIt { get; set; }
}
