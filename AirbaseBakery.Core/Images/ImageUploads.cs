using System.Text.RegularExpressions;
using SkiaSharp;

namespace AirbaseBakery.Core.Images;

/// <summary>
/// Validates uploaded PNG/JPEG images, re-encodes them as PNG (dropping metadata and any embedded payloads)
/// and saves them under a random name in the configured <see cref="IImageStore"/>.
/// </summary>
public sealed partial class ImageUploads(IImageStore store)
{
    public const long MaxBytes = 5 * 1024 * 1024;
    public const int MaxDimension = 4000;

    /// <summary>Validates and stores an upload. Throws <see cref="InvalidDataException"/> with a user-facing message.</summary>
    public async Task<string> SaveAsync(Stream upload, long length, CancellationToken cancellationToken = default)
    {
        if (length <= 0 || length > MaxBytes)
            throw new InvalidDataException("Choose an image no larger than 5 MB.");
        await using var input = new MemoryStream();
        await upload.CopyToAsync(input, cancellationToken);
        if (input.Length > MaxBytes) throw new InvalidDataException("Choose an image no larger than 5 MB.");
        input.Position = 0;
        using var codec = SKCodec.Create(input, out _) ?? throw new InvalidDataException("Choose a valid image.");
        if (codec.EncodedFormat is not (SKEncodedImageFormat.Png or SKEncodedImageFormat.Jpeg))
            throw new InvalidDataException("Choose a PNG or JPEG image.");
        var info = codec.Info;
        if (info.Width > MaxDimension || info.Height > MaxDimension || (long)info.Width * info.Height > 16_000_000)
            throw new InvalidDataException($"Image dimensions must not exceed {MaxDimension} by {MaxDimension} pixels.");
        using var decoded = SKBitmap.Decode(codec) ?? throw new InvalidDataException("Choose a valid image.");
        // Re-encoding drops all metadata (EXIF, GPS) and anything appended to the file; apply the camera rotation first.
        using var upright = Orient(decoded, codec.EncodedOrigin);
        using var encoded = upright.Encode(SKEncodedImageFormat.Png, 100) ?? throw new InvalidDataException("Choose a valid image.");
        await using var png = new MemoryStream(encoded.ToArray());
        var name = Guid.NewGuid().ToString("N") + ".png";
        await store.SaveAsync(name, png, cancellationToken);
        return name;
    }

    /// <summary>Returns a bitmap drawn the right way up for the photo's EXIF orientation.</summary>
    private static SKBitmap Orient(SKBitmap source, SKEncodedOrigin origin)
    {
        if (origin is SKEncodedOrigin.TopLeft or SKEncodedOrigin.Default) return source.Copy();
        var swap = origin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;
        var result = new SKBitmap(swap ? source.Height : source.Width, swap ? source.Width : source.Height);
        using var canvas = new SKCanvas(result);
        float w = source.Width, h = source.Height;
        switch (origin)
        {
            case SKEncodedOrigin.TopRight: canvas.Scale(-1, 1); canvas.Translate(-w, 0); break;
            case SKEncodedOrigin.BottomRight: canvas.RotateDegrees(180); canvas.Translate(-w, -h); break;
            case SKEncodedOrigin.BottomLeft: canvas.Scale(1, -1); canvas.Translate(0, -h); break;
            case SKEncodedOrigin.LeftTop: canvas.RotateDegrees(90); canvas.Scale(1, -1); break;
            case SKEncodedOrigin.RightTop: canvas.Translate(h, 0); canvas.RotateDegrees(90); break;
            case SKEncodedOrigin.RightBottom: canvas.Translate(h, w); canvas.RotateDegrees(90); canvas.Scale(-1, 1); break;
            case SKEncodedOrigin.LeftBottom: canvas.Translate(0, w); canvas.RotateDegrees(270); break;
        }
        canvas.DrawBitmap(source, 0, 0);
        return result;
    }

    /// <summary>Opens a stored image if <paramref name="name"/> is a well-formed generated name.</summary>
    public Task<Stream?> OpenAsync(string? name, CancellationToken cancellationToken = default) =>
        IsValidName(name) ? store.OpenReadAsync(name!, cancellationToken) : Task.FromResult<Stream?>(null);

    public Task DeleteAsync(string? name, CancellationToken cancellationToken = default) =>
        IsValidName(name) ? store.DeleteAsync(name!, cancellationToken) : Task.CompletedTask;

    public static bool IsValidName(string? name) => name is not null && NamePattern().IsMatch(name);

    [GeneratedRegex("^[a-f0-9]{32}\\.png$")]
    private static partial Regex NamePattern();
}
