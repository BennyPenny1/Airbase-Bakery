using AirbaseBakery.Core.Images;
using AirbaseBakery.Core.Security;
using AirbaseBakery.Core.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AirbaseBakery.UI.Controllers;

/// <summary>Owner-only: fills in recipe rows and prices from pasted text or a photo. Nothing is saved here.</summary>
[ApiController]
[Authorize(Roles = Roles.Owner)]
[ResponseCache(NoStore = true)]
public sealed class RecipeReaderController(RecipeReader reader, ImageUploads images) : ControllerBase
{
    private const int MaxText = 20_000;
    public const int MaxNote = 300;

    /// <param name="withParts">For a bake: separates its dough, filling and icing.</param>
    [HttpPost("/owner/read-recipe")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Recipe([FromForm] string? text, [FromForm] string? note, IFormFile? photo, [FromForm] bool withParts, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(text) && photo is null)
        {
            return Refuse("Paste a recipe or choose a photo first.");
        }

        if (text?.Length > MaxText)
        {
            return Refuse($"That's too long. Paste only the recipe, up to {MaxText:N0} characters.");
        }

        if (note?.Length > MaxNote)
        {
            return Refuse($"Keep the note to {MaxNote} characters or fewer.");
        }

        try
        {
            RecipeRead read = await reader.ReadRecipeAsync(
                text, note, photo is null ? null : await OpenAsync(photo, cancellationToken), withParts, cancellationToken);
            return Ok(new { rolls = read.Rolls, parts = read.Parts, lines = read.Lines, skipped = read.Skipped, problem = read.Problem });
        }
        catch (Exception exception) when (exception is RecipeReaderException or AiException or InvalidDataException)
        {
            return Refuse(exception.Message);
        }
    }

    [HttpPost("/owner/read-receipt")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Receipt(IFormFile? photo, CancellationToken cancellationToken)
    {
        if (photo is null)
        {
            return Refuse("Choose a photo of the receipt first.");
        }

        try
        {
            return Ok(new { prices = await reader.ReadReceiptAsync(await OpenAsync(photo, cancellationToken), cancellationToken) });
        }
        catch (Exception exception) when (exception is RecipeReaderException or AiException or InvalidDataException)
        {
            return Refuse(exception.Message);
        }
    }

    private async Task<byte[]> OpenAsync(IFormFile photo, CancellationToken cancellationToken)
    {
        await using Stream stream = photo.OpenReadStream();
        return await images.ReadAsync(stream, photo.Length, cancellationToken);
    }

    private BadRequestObjectResult Refuse(string error) => BadRequest(new { error });
}
