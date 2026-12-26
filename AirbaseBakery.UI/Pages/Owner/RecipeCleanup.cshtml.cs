using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Services;
using AirbaseBakery.UI.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace AirbaseBakery.UI.Pages.Owner;

/// <summary>Suggestions to tidy up the recipes, each to accept or turn down.</summary>
public class RecipeCleanupModel(RecipeCleanup cleanup) : PageModel
{
    public IReadOnlyList<CleanupSuggestion> Suggestions { get; private set; } = [];

    public async Task OnGetAsync(CancellationToken cancellationToken) => Suggestions = await cleanup.FindAsync(cancellationToken);

    public async Task<IActionResult> OnPostAcceptAsync(string? key, bool keepOther, CancellationToken cancellationToken)
    {
        string? done = await cleanup.AcceptAsync(key ?? string.Empty, keepOther, cancellationToken) switch
        {
            LinkSuggestion link => $"{link.Bake.Name} now uses {link.Part.Name}.",
            MergeSuggestion merge => $"{(keepOther ? merge.Other : merge.Keep).Name} replaced {(keepOther ? merge.Keep : merge.Other).Name}.",
            NameSuggestion name => $"It's {(keepOther ? name.Other : name.Keep).Name} in every recipe now.",
            _ => null
        };
        if (done is null)
        {
            TempData.Error("Those recipes have changed since, so nothing was done.");
        }
        else
        {
            TempData.Success(done);
        }

        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostDismissAsync(string? key, CancellationToken cancellationToken)
    {
        await cleanup.DismissAsync(key ?? string.Empty, cancellationToken);
        TempData.Success("Left as it is. It won't be suggested again.");
        return RedirectToPage();
    }
}
