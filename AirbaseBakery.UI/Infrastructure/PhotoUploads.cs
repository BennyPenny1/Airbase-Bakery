using AirbaseBakery.Core.Images;

namespace AirbaseBakery.UI.Infrastructure;

/// <summary>Photos from the framing popup (photo-framer.js), which sends the full photo along with each framed one.</summary>
public static class PhotoUploads
{
    private const string FullSuffix = ".Full";

    /// <summary>Stores a framed photo and, when it was sent, the full one it came from.</summary>
    public static async Task<string> SaveFramedAsync(
        this ImageUploads images,
        IFormFile framed,
        IFormFileCollection sent,
        CancellationToken cancellationToken = default)
    {
        await using Stream stream = framed.OpenReadStream();
        string name = await images.SaveAsync(stream, framed.Length, cancellationToken);

        // The full photos come in the same order as the framed ones.
        var framedFiles = sent.GetFiles(framed.Name).ToList();
        IReadOnlyList<IFormFile> fullFiles = sent.GetFiles(framed.Name + FullSuffix);
        int index = framedFiles.IndexOf(framed);
        if (index >= 0 && fullFiles.Count == framedFiles.Count)
        {
            try
            {
                await using Stream full = fullFiles[index].OpenReadStream();
                await images.SaveFullAsync(name, full, fullFiles[index].Length, cancellationToken);
            }
            catch (InvalidDataException)
            {
                // The framed photo is what the site shows; without the full one, it can still be framed again as it is.
            }
        }

        return name;
    }
}
