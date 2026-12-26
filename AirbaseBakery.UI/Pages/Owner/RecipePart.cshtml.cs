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

    /// <summary>Where the owner came from. The cookbook when it's missing.</summary>
    [BindProperty(SupportsGet = true)]
    public string? ReturnUrl { get; set; }

    public string BackUrl => Url.IsLocalUrl(ReturnUrl) ? ReturnUrl : Url.Page("/Owner/Cookbook")!;

    [BindProperty]
    public RecipeTextInput Text { get; set; } = new();

    public class PartInput
    {
        [Required(ErrorMessage = "Give it a name.")]
        [StringLength(RecipePart.NameLimit, ErrorMessage = "Name must be 80 characters or fewer.")]
        public string? Name { get; set; }

        public string? Kind { get; set; } = RecipePartKinds.Dough;
        public int? RecipeMakes { get; set; } = RecipeForm.DefaultMakes;
        public List<RecipeIngredientInput> RecipeIngredients { get; set; } = [];
    }

    /// <param name="id">The one to edit, or null for a new one.</param>
    /// <param name="kind">What a new one is.</param>
    /// <param name="copy">The one a new one starts as.</param>
    public async Task<IActionResult> OnGetAsync(int? id, string? kind, int? copy)
    {
        if (await FindAsync(id) is not { } part)
        {
            return NotFound();
        }

        (List<RecipeIngredientInput> rows, int makes) = RecipeForm.Rows(part.Lines);
        Input = new PartInput { Kind = part.Kind, Name = part.Name, RecipeIngredients = rows, RecipeMakes = makes };
        Text = new RecipeTextInput { Steps = part.Steps, Notes = part.Notes };
        if (id is null && RecipePartKinds.All.Contains(kind ?? string.Empty))
        {
            Input.Kind = kind;
        }

        if (id is null && copy is not null &&
            await db.RecipeParts.AsNoTracking().Include(p => p.Lines).FirstOrDefaultAsync(p => p.Id == copy) is { } original)
        {
            (rows, makes) = RecipeForm.Rows(original.Lines);
            string name = original.Name[..Math.Min(original.Name.Length, RecipePart.NameLimit - 5)];
            Input = new PartInput { Kind = original.Kind, Name = $"{name} copy", RecipeIngredients = rows, RecipeMakes = makes };
            Text = new RecipeTextInput { Steps = original.Steps, Notes = original.Notes };
        }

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
        (part.Steps, part.Notes) = (Text.Steps.TrimToNull(), Text.Notes.TrimToNull());
        bool hasNewIngredients = !lines.Select(l => l.Name).ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(part.Lines.Select(l => l.Name));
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
        // Customers with allergies rely on what each bake says.
        TempData.Success(hasNewIngredients && UsedIn.Count > 0
            ? $"{name} was saved. Its ingredients changed, so check the allergens of {string.Join(", ", UsedIn)}."
            : $"{name} was saved.");
        return Url.IsLocalUrl(ReturnUrl) ? LocalRedirect(ReturnUrl) : RedirectToPage("/Owner/Cookbook", null, null, $"recipe-{part.Id}");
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
        return RedirectToPage("/Owner/Cookbook");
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
