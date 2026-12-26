using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Services;
using AirbaseBakery.UI.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.UI.Pages.Owner;

/// <summary>Only the recipe of one bake, opened from the cookbook or the planner.</summary>
public class BakeRecipeModel(StoreDbContext db, BakeRecipes recipes, AiHelper ai) : PageModel
{
    [BindProperty]
    public BakeRecipeInput Input { get; set; } = new();

    [BindProperty]
    public RecipeTextInput Text { get; set; } = new();

    /// <summary>Where the owner came from. The cookbook when it's missing.</summary>
    [BindProperty(SupportsGet = true)]
    public string? ReturnUrl { get; set; }

    public int Id { get; private set; }
    public string Name { get; private set; } = string.Empty;
    public bool CanDescribe { get; private set; }
    public RecipeEditorModel Recipe { get; private set; } = null!;

    public string BackUrl => Url.IsLocalUrl(ReturnUrl) ? ReturnUrl : Url.Page("/Owner/Cookbook", null, null, null, null, $"bake-{Id}")!;

    public async Task<IActionResult> OnGetAsync(int id)
    {
        if (await FindAsync(id) is not { } bake)
        {
            return NotFound();
        }

        BakeRecipes.Fill(Input, bake);
        Text = new RecipeTextInput { Steps = bake.RecipeSteps, Notes = bake.RecipeNotes };
        return await ShowAsync();
    }

    public async Task<IActionResult> OnPostAsync(int id)
    {
        if (await FindAsync(id) is not { } bake)
        {
            return NotFound();
        }

        BakeRecipe recipe = await recipes.CheckAsync(Input, ModelState);
        if (!ModelState.IsValid)
        {
            return await ShowAsync();
        }

        bool checkAllergens = recipes.Apply(bake, recipe);
        (bake.RecipeSteps, bake.RecipeNotes) = (Text.Steps.TrimToNull(), Text.Notes.TrimToNull());
        await db.SaveChangesAsync();
        await recipes.LearnAsync(recipe);
        TempData.Success($"The recipe of {bake.Name} was saved." + (checkAllergens ? " Its ingredients changed, so check its allergens." : string.Empty));
        return LocalRedirect(BackUrl);
    }

    private async Task<Product?> FindAsync(int id)
    {
        Product? bake = await db.Products.Include(p => p.RecipeIngredients).Include(p => p.Parts).AsSplitQuery().FirstOrDefaultAsync(p => p.Id == id);
        (Id, Name) = (id, bake?.Name ?? string.Empty);
        return bake;
    }

    private async Task<IActionResult> ShowAsync()
    {
        Recipe = await recipes.EditorAsync(Input);
        CanDescribe = await ai.IsOnAsync();
        return Page();
    }
}
