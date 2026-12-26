using System.ComponentModel.DataAnnotations;
using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Services;
using AirbaseBakery.UI.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.UI.Pages.Owner;

/// <summary>The recipe of one dough, filling, icing or topping, which several bakes can share.</summary>
public class RecipePartModel(StoreDbContext db, Pantry pantry, RecipeReader reader) : PageModel
{
    /// <summary>Null while adding a new one.</summary>
    public int? Id { get; private set; }

    public string SavedName { get; private set; } = string.Empty;
    public IReadOnlyList<string> UsedIn { get; private set; } = [];
    public RecipeEditorModel Recipe { get; private set; } = null!;

    public string DeleteQuestion => UsedIn.Count == 0
        ? $"Delete {SavedName}?"
        : $"Delete {SavedName}? These bakes lose it: {string.Join(", ", UsedIn)}.";

    [BindProperty]
    public PartInput Input { get; set; } = new();

    public class PartInput
    {
        [Required(ErrorMessage = "Give it a name.")]
        [StringLength(RecipePart.NameLimit, ErrorMessage = "Name must be 80 characters or fewer.")]
        public string? Name { get; set; }

        public string? Kind { get; set; } = RecipePartKinds.Dough;
        public int? RecipeMakes { get; set; } = RecipeForm.DefaultMakes;
        public List<RecipeIngredientInput> RecipeIngredients { get; set; } = [];
    }

    public async Task<IActionResult> OnGetAsync(int? id)
    {
        if (await FindAsync(id) is not { } part)
        {
            return NotFound();
        }

        (List<RecipeIngredientInput> rows, int makes) = RecipeForm.Rows(part.Lines);
        Input = new PartInput { Kind = part.Kind, Name = part.Name, RecipeIngredients = rows, RecipeMakes = makes };
        return await ShowAsync();
    }

    public async Task<IActionResult> OnPostAsync(int? id)
    {
        if (await FindAsync(id) is not { } part)
        {
            return NotFound();
        }

        string name = Input.Name.TrimToNull() ?? string.Empty;
        string lowered = name.ToLower();
        if (name.Length > 0 && await db.RecipeParts.AnyAsync(p => p.Id != part.Id && p.Name.ToLower() == lowered))
        {
            ModelState.AddModelError("Input.Name", $"You already have {name}. Use a different name.");
        }

        List<RecipePartIngredient> lines = RecipeForm.Check<RecipePartIngredient>(Input.RecipeIngredients, Input.RecipeMakes, ModelState);
        if (!ModelState.IsValid)
        {
            return await ShowAsync();
        }

        part.Name = name;
        part.Kind = RecipePartKinds.All.Contains(Input.Kind ?? string.Empty) ? Input.Kind! : RecipePartKinds.Dough;
        db.RemoveRange(part.Lines);
        part.Lines.Clear();
        part.Lines.AddRange(lines);
        if (id is null)
        {
            db.RecipeParts.Add(part);
        }

        await db.SaveChangesAsync();
        await pantry.RememberAsync(lines);
        await pantry.UpdateCostsAsync();
        TempData.Success($"{name} was saved.");
        return RedirectToPage("/Owner/Recipes");
    }

    public async Task<IActionResult> OnPostDeleteAsync(int? id)
    {
        if (id is null || await FindAsync(id) is not { } part)
        {
            return NotFound();
        }

        part.Products.Clear(); // so their cost is worked out without it
        db.RecipeParts.Remove(part);
        await db.SaveChangesAsync();
        await pantry.UpdateCostsAsync();
        TempData.Success($"{part.Name} was deleted.");
        return RedirectToPage("/Owner/Recipes");
    }

    /// <summary>The saved part, a new one without an id, or null when it is gone.</summary>
    private async Task<RecipePart?> FindAsync(int? id)
    {
        RecipePart? part = id is null
            ? new RecipePart()
            : await db.RecipeParts.Include(p => p.Lines).Include(p => p.Products).FirstOrDefaultAsync(p => p.Id == id);
        if (part is not null)
        {
            Id = id;
            SavedName = part.Name;
            UsedIn = part.Products.Select(p => p.Name).Order().ToList();
        }

        return part;
    }

    private async Task<IActionResult> ShowAsync()
    {
        Recipe = new RecipeEditorModel(Input.RecipeIngredients, Input.RecipeMakes, await pantry.ListAsync(), await reader.IsOnAsync());
        return Page();
    }
}
