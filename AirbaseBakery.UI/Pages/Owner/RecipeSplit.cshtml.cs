using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Services;
using AirbaseBakery.UI.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace AirbaseBakery.UI.Pages.Owner;

/// <summary>What the AI suggests for bakes with one long list of ingredients. Asked for in the cookbook.</summary>
public class RecipeSplitModel(RecipeSplitter splitter) : PageModel
{
    public class SplitInput
    {
        public int BakeId { get; set; }

        /// <summary>Whether it is ticked.</summary>
        public bool Use { get; set; }

        public List<PartInput> Parts { get; set; } = [];
    }

    public class PartInput
    {
        public string? Kind { get; set; }
        public string? Name { get; set; }
        public List<int> LineIds { get; set; } = [];
    }

    [BindProperty]
    public List<SplitInput> Splits { get; set; } = [];

    public IReadOnlyList<RecipeSplit> Suggestions { get; private set; } = [];

    /// <summary>The bakes that were looked at.</summary>
    public IReadOnlyDictionary<int, Product> Bakes { get; private set; } = new Dictionary<int, Product>();

    // Only the button asks the AI, never opening or reloading a page.
    public IActionResult OnGet() => RedirectToPage("/Owner/Cookbook");

    public async Task<IActionResult> OnPostLookAsync(CancellationToken cancellationToken)
    {
        try
        {
            Suggestions = await splitter.SuggestAsync(cancellationToken);
        }
        catch (AiException exception)
        {
            TempData.Error(exception.Message);
            return RedirectToPage("/Owner/Cookbook");
        }

        if (Suggestions.Count == 0)
        {
            TempData.Success("The AI found no recipes to split.");
            return RedirectToPage("/Owner/Cookbook");
        }

        Bakes = (await splitter.LongAsync(cancellationToken)).ToDictionary(b => b.Id);
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken cancellationToken)
    {
        List<RecipeSplit> chosen = Splits.Where(s => s.Use)
            .Select(s => new RecipeSplit(s.BakeId, s.Parts.Select(p => new SplitPart(p.Kind ?? string.Empty, p.Name ?? string.Empty, p.LineIds)).ToList()))
            .ToList();
        IReadOnlyList<string> done = await splitter.ApplyAsync(chosen, cancellationToken);
        if (done.Count < chosen.Count)
        {
            TempData.Error("Some recipes have changed since, so those were left alone.");
        }

        if (done.Count > 0)
        {
            TempData.Success($"Split into parts: {string.Join(", ", done)}.");
        }

        return RedirectToPage("/Owner/Cookbook");
    }
}
