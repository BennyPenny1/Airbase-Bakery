using System.ComponentModel.DataAnnotations;
using AirbaseBakery.Core.Models;

namespace AirbaseBakery.UI.Pages.Owner;

/// <summary>
/// The steps and notes of a recipe (_RecipeText), posted under "Text". A browser counts a new line as one character but
/// sends two, so they are made one before the length is checked.
/// </summary>
public class RecipeTextInput
{
    /// <summary>One box for each step. An empty one is left out.</summary>
    public List<string?> Steps { get; set; } = [];

    /// <summary>The steps as they are saved, one on each line, or null when there are none.</summary>
    [StringLength(RecipeText.StepsLimit, ErrorMessage = "Steps must be 4,000 characters or fewer.")]
    public string? StepsText => string.Join('\n', Steps.SelectMany(RecipeText.Lines)).TrimToNull();

    [StringLength(RecipeText.NotesLimit, ErrorMessage = "Notes must be 2,000 characters or fewer.")]
    public string? Notes { get; set => field = value?.ReplaceLineEndings("\n"); }

    public static RecipeTextInput From(string? steps, string? notes) => new() { Steps = [.. RecipeText.Lines(steps)], Notes = notes };
}
