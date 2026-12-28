using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Services;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.UI.Pages.Owner;

/// <summary>Every recipe in one place: the bakes, and the doughs, fillings and icings they are made of.</summary>
public class CookbookModel(StoreDbContext db, RecipeCleanup cleanup, RecipeSplitter splitter, AiHelper ai) : PageModel
{
    /// <summary>Bakes by type. A type without any isn't there.</summary>
    public IReadOnlyList<IGrouping<ProductType, Product>> Bakes { get; private set; } = [];

    public ILookup<string, RecipePart> Parts { get; private set; } = null!;

    /// <summary>How many suggestions there are to tidy up the recipes.</summary>
    public int Cleanups { get; private set; }

    /// <summary>How many bakes have a list long enough to split.</summary>
    public int LongRecipes { get; private set; }

    public bool HasAi { get; private set; }

    public async Task OnGetAsync(CancellationToken cancellationToken)
    {
        List<Product> bakes = await db.Products.AsNoTracking()
            .Include(p => p.RecipeIngredients)
            .Include(p => p.Parts)
            .Include(p => p.PartLinks)
            .AsSplitQuery()
            .OrderBy(p => p.Name)
            .ToListAsync(cancellationToken);
        Bakes = bakes.GroupBy(p => p.Type).OrderBy(g => g.Key).ToList();
        Parts = (await db.RecipeParts.AsNoTracking()
                .Include(p => p.Lines)
                .Include(p => p.Products)
                .AsSplitQuery()
                .OrderBy(p => p.Name)
                .ToListAsync(cancellationToken))
            .ToLookup(p => p.Kind);
        Cleanups = (await cleanup.FindAsync(cancellationToken)).Count;
        HasAi = await ai.IsOnAsync(cancellationToken);
        LongRecipes = (await splitter.LongAsync(cancellationToken)).Count;
    }
}
