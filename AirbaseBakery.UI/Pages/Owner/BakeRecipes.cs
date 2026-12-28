using System.ComponentModel.DataAnnotations;
using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Services;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.UI.Pages.Owner;

/// <summary>The recipe boxes of a bake, the same on its product page and in the cookbook.</summary>
public class BakeRecipeInput
{
    public int? RecipeMakes { get; set; } = RecipeForm.DefaultMakes;
    public List<RecipeIngredientInput> RecipeIngredients { get; set; } = [];

    /// <summary>The saved doughs, fillings and icings it is made of.</summary>
    public List<int> PartIds { get; set; } = [];

    /// <summary>What is different about each of those in this bake, by its id.</summary>
    public Dictionary<int, string?> PartNotes { get; set; } = [];

    /// <summary>Those written on this page, saved with the bake.</summary>
    public List<NewPartInput> NewParts { get; set; } = [];

    [StringLength(500)]
    [Display(Name = "Allergens")]
    public string? Allergens { get; set; }

    [StringLength(2000)]
    [Display(Name = "Ingredients (optional)")]
    public string? Ingredients { get; set; }
}

/// <summary>A bake's recipe that was checked and can be saved.</summary>
public sealed record BakeRecipe(
    List<ProductIngredient> Own, List<(RecipePart Part, string? Note)> Chosen, List<(RecipePart Part, string? Note)> Added, string? Allergens, string? Ingredients);

/// <summary>Shows and saves a bake's recipe, for every page where it can be edited.</summary>
public sealed class BakeRecipes(StoreDbContext db, Pantry pantry, RecipeReader reader)
{
    /// <summary>Fills in the boxes from a saved bake, with its recipe loaded.</summary>
    public static void Fill(BakeRecipeInput form, Product bake)
    {
        (form.RecipeIngredients, form.RecipeMakes) = RecipeForm.Rows(bake.RecipeIngredients);
        form.PartIds = bake.PartLinks.Select(l => l.PartsId).ToList();
        form.PartNotes = bake.PartLinks.ToDictionary(l => l.PartsId, l => l.Note);
        form.Allergens = bake.Allergens;
        form.Ingredients = bake.Ingredients;
    }

    public async Task<RecipeEditorModel> EditorAsync(BakeRecipeInput form)
    {
        List<RecipePart> parts = await db.RecipeParts.AsNoTracking().OrderBy(p => p.Name).ToListAsync();
        return new RecipeEditorModel(
            form.RecipeIngredients, form.RecipeMakes, await pantry.ListAsync(), await reader.IsOnAsync(),
            new BakePartsModel(parts.OrderBy(p => RecipePartKinds.OrderOf(p.Kind)).ToList(), form.PartIds, form.PartNotes, form.NewParts));
    }

    /// <summary>What was posted. It may only be saved when <paramref name="state"/> is still valid.</summary>
    public async Task<BakeRecipe> CheckAsync(BakeRecipeInput form, ModelStateDictionary state) => new(
        RecipeForm.Check<ProductIngredient>(form.RecipeIngredients, form.RecipeMakes, state),
        (await db.RecipeParts.Where(p => form.PartIds.Contains(p.Id)).ToListAsync())
            .Select(p => (p, CheckNote(form.PartNotes.GetValueOrDefault(p.Id), $"Input.PartNotes[{p.Id}]", state))).ToList(),
        await CheckNewPartsAsync(form, state),
        form.Allergens.TrimToNull(),
        form.Ingredients.TrimToNull());

    /// <summary>Puts the recipe on the bake, which has its old one loaded. Saving is up to the caller.</summary>
    /// <returns>Whether what is in it changed but its allergens didn't, which customers with allergies rely on.</returns>
    public bool Apply(Product bake, BakeRecipe recipe)
    {
        bool hasNewIngredients = recipe.Added.Count > 0 ||
            !bake.Parts.Select(p => p.Id).ToHashSet().SetEquals(recipe.Chosen.Select(c => c.Part.Id)) ||
            !bake.RecipeIngredients.Select(l => l.Name).ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(recipe.Own.Select(l => l.Name));
        bool isUnchecked = bake.Id != 0 && hasNewIngredients && bake.Allergens == recipe.Allergens;
        db.ProductIngredients.RemoveRange(bake.RecipeIngredients);
        bake.RecipeIngredients.Clear();
        bake.RecipeIngredients.AddRange(recipe.Own);
        bake.PartLinks.RemoveAll(l => recipe.Chosen.All(c => c.Part.Id != l.PartsId));
        foreach ((RecipePart part, string? note) in recipe.Chosen.Concat(recipe.Added))
        {
            ProductRecipePart? link = part.Id == 0 ? null : bake.PartLinks.FirstOrDefault(l => l.PartsId == part.Id);
            if (link is null)
            {
                bake.PartLinks.Add(link = new ProductRecipePart { Part = part });
            }

            link.Note = note;
        }

        bake.Allergens = recipe.Allergens;
        bake.Ingredients = recipe.Ingredients;
        return isUnchecked;
    }

    /// <summary>After saving: remembers the ingredients, and works out the costs that depend on them.</summary>
    public async Task LearnAsync(BakeRecipe recipe)
    {
        await pantry.RememberAsync([.. recipe.Own, .. recipe.Added.SelectMany(a => a.Part.Lines)]);
        await pantry.UpdateCostsAsync();
    }

    private static string? CheckNote(string? note, string key, ModelStateDictionary state)
    {
        note = note.TrimToNull();
        if (note?.Length > ProductRecipePart.NoteLimit)
        {
            state.AddModelError(key, $"A note can have up to {ProductRecipePart.NoteLimit} characters.");
        }

        return note;
    }

    /// <summary>The new doughs, fillings and icings, ready to save. Says what is wrong with them otherwise.</summary>
    private async Task<List<(RecipePart Part, string? Note)>> CheckNewPartsAsync(BakeRecipeInput form, ModelStateDictionary state)
    {
        var parts = new List<(RecipePart Part, string? Note)>();
        if (form.NewParts.All(p => p.IsEmpty))
        {
            return parts;
        }

        var taken = (await db.RecipeParts.Select(p => p.Name).ToListAsync()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < form.NewParts.Count; i++)
        {
            NewPartInput input = form.NewParts[i];
            if (input.IsEmpty)
            {
                continue;
            }

            string prefix = $"Input.NewParts[{i}]";
            string name = input.Name.TrimToNull() ?? string.Empty;
            bool isOnPage = form.NewParts.Take(i).Any(p => !p.IsEmpty && string.Equals(p.Name?.Trim(), name, StringComparison.OrdinalIgnoreCase));
            string? problem = name.Length == 0 ? "Give it a name."
                : name.Length > RecipePart.NameLimit ? $"Name must be {RecipePart.NameLimit} characters or fewer."
                : isOnPage ? $"Two of these are called {name}. Remove one, or give it a different name."
                : taken.Contains(name) ? $"You already have {name}. Choose it above, or use a different name."
                : null;
            if (problem is not null)
            {
                state.AddModelError($"{prefix}.Name", problem);
            }

            parts.Add((new RecipePart
            {
                Name = name,
                Kind = RecipePartKinds.All.Contains(input.Kind ?? string.Empty) ? input.Kind! : RecipePartKinds.Dough,
                Lines = RecipeForm.Check<RecipePartIngredient>(input.RecipeIngredients, input.RecipeMakes, state, prefix)
            }, CheckNote(input.Note, $"{prefix}.Note", state)));
        }

        return parts;
    }
}
