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

    /// <param name="message">What the owner typed or pasted: a recipe, something about the photo, or both.</param>
    /// <param name="withParts">For a bake: separates its dough, filling and icing.</param>
    [HttpPost("/owner/read-recipe")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Recipe([FromForm] string? message, IFormFile? photo, [FromForm] bool withParts, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(message) && photo is null)
        {
            return Refuse("Type or paste a recipe, or add a photo first.");
        }

        if (message?.Length > MaxText)
        {
            return Refuse($"That's too long. Paste only the recipe, up to {MaxText:N0} characters.");
        }

        try
        {
            RecipeRead read = await reader.ReadRecipeAsync(
                message, photo is null ? null : await OpenAsync(photo, cancellationToken), withParts, cancellationToken);
            return Ok(new { rolls = read.Rolls, parts = read.Parts, lines = read.Lines, skipped = read.Skipped, problem = read.Problem, note = read.Note });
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
