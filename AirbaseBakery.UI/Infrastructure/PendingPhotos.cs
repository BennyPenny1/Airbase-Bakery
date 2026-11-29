using System.Globalization;
using AirbaseBakery.Core.Images;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace AirbaseBakery.UI.Infrastructure;

/// <summary>
/// Shared plumbing for the owner's photo sorters (bake photos and homepage slideshow), where "Add files" stores
/// photos straight away and shows them as "New" tiles to arrange before pressing Save.
/// A tile's key is the saved row's id, or for a photo that isn't saved yet, its stored file name.
/// </summary>
public static class PendingPhotos
{
    public static string KeyOf(int id) => id.ToString(CultureInfo.InvariantCulture);

    /// <summary>File names in <paramref name="order"/> that look like stored photos and aren't saved rows yet.</summary>
    public static IEnumerable<string>
        PendingKeys(IEnumerable<string> order, IReadOnlySet<string> savedPaths, int max) =>
        order.Where(k => ImageUploads.IsValidName(k) && !savedPaths.Contains(k)).Distinct().Take(max);

    /// <summary>Sorts tiles by their position in <paramref name="order"/>; tiles missing from it keep their place at the end.</summary>
    public static List<T> Arrange<T>(IEnumerable<T> tiles, Func<T, string> key, IList<string> order) =>
        tiles.Select((tile, i) => (tile, i))
            .OrderBy(x => order.IndexOf(key(x.tile)) is var index and >= 0 ? index : int.MaxValue)
            .ThenBy(x => x.i)
            .Select(x => x.tile)
            .ToList();

    /// <summary>
    /// Validates and stores uploaded photos, returning their file names, or null (with an error on
    /// <paramref name="errorKey"/>) if there isn't room or a file was rejected. Nothing is kept on failure.
    /// </summary>
    public static async Task<List<string>?> StoreAsync(
        ImageUploads images,
        IEnumerable<IFormFile> files,
        int room,
        ModelStateDictionary modelState,
        string errorKey,
        string tooManyMessage)
    {
        var uploads = files.Where(f => f.Length > 0).ToList();
        if (uploads.Count > room)
        {
            modelState.AddModelError(errorKey, tooManyMessage);
            return null;
        }

        var saved = new List<string>();
        foreach (IFormFile upload in uploads)
        {
            try
            {
                await using Stream stream = upload.OpenReadStream();
                saved.Add(await images.SaveAsync(stream, upload.Length));
            }
            catch (InvalidDataException ex)
            {
                foreach (string name in saved)
                {
                    await images.DeleteAsync(name);
                }

                modelState.AddModelError(errorKey, $"{upload.FileName}: {ex.Message}");
                return null;
            }
        }

        return saved;
    }
}