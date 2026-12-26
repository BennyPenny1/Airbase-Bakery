using System.ComponentModel.DataAnnotations;
using AirbaseBakery.Core.Models;

namespace AirbaseBakery.UI.Pages.Owner;

/// <summary>
/// The steps and notes of a recipe (_RecipeText), posted under "Text". A browser counts a new line as one character but
/// sends two, so they are made one before the length is checked.
/// </summary>
public class RecipeTextInput
{
    [StringLength(RecipeText.StepsLimit, ErrorMessage = "Steps must be 4,000 characters or fewer.")]
    public string? Steps { get; set => field = value?.ReplaceLineEndings("\n"); }

    [StringLength(RecipeText.NotesLimit, ErrorMessage = "Notes must be 2,000 characters or fewer.")]
    public string? Notes { get; set => field = value?.ReplaceLineEndings("\n"); }
}
