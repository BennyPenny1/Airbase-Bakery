using AirbaseBakery.Core.Options;
using Microsoft.Extensions.Options;
using System.Text.RegularExpressions;
using SkiaSharp;

namespace AirbaseBakery.Core.Images;

/// <summary>
/// Validates uploaded PNG/JPEG images, re-encodes them as PNG (dropping metadata and any embedded payloads)
/// and saves them under a random name in the configured <see cref="IImageStore"/>.
/// </summary>
public sealed partial class ImageUploads(IImageStore store, IOptions<ImageStorageOptions> options)
{
    public long MaxBytes => options.Value.MaxPhotoBytes;

    public string SizeLimit =>
        MaxBytes % (1024 * 1024) == 0 ? $"{MaxBytes / (1024 * 1024)} MB" : $"{MaxBytes:N0} bytes";

    public const int MaxDimension = 8192;
    public const int MaxStoredDimension = 1600;
    private const int WebpQuality = 85;
    private const int VariantQuality = 78;

    /// <summary>Widths the site asks for. Fixed so a visitor can't make the server generate endless sizes.</summary>
    public static readonly IReadOnlyList<int> VariantWidths = [160, 480, 960];

    // Resizing is memory-heavy, so only a couple run at once.
    private static readonly SemaphoreSlim ResizeGate = new(2);

    /// <summary>Validates and stores an upload. Throws <see cref="InvalidDataException"/> with a user-facing message.</summary>
    public async Task<string> SaveAsync(Stream upload, long length, CancellationToken cancellationToken = default)
    {
        if (length <= 0 || length > MaxBytes)
        {
            throw new InvalidDataException($"Choose an image no larger than {SizeLimit}.");
        }

        await using var input = new MemoryStream();
        byte[] buffer = new byte[81920];
        while (await upload.ReadAsync(buffer, cancellationToken) is int count && count > 0)
        {
            if (input.Length + count > MaxBytes)
            {
                throw new InvalidDataException($"Choose an image no larger than {SizeLimit}.");
            }

            input.Write(buffer, 0, count);
        }

        input.Position = 0;
        using SKCodec codec = SKCodec.Create(input, out _) ?? throw new InvalidDataException("Choose a valid image.");
        if (codec.EncodedFormat is not (SKEncodedImageFormat.Png or SKEncodedImageFormat.Jpeg))
        {
            throw new InvalidDataException("Choose a PNG or JPEG image.");
        }

        SKImageInfo info = codec.Info;
        // JPEGs decode straight to a smaller size, so even 48-megapixel phone photos are cheap; PNGs need full memory.
        long maxPixels = codec.EncodedFormat == SKEncodedImageFormat.Jpeg ? 50_000_000 : 16_000_000;
        if (info.Width > MaxDimension || info.Height > MaxDimension || (long)info.Width * info.Height > maxPixels)
        {
            throw new InvalidDataException(
                "That photo's dimensions are too large. Try a smaller copy.");
        }

        SKBitmap current = DecodeScaled(codec, info);
        try
        {
            // Re-encoding drops all metadata (EXIF, GPS) and anything appended to the file; apply the camera rotation first.
            SKBitmap oriented = Orient(current, codec.EncodedOrigin);
            if (!ReferenceEquals(oriented, current))
            {
                current.Dispose();
                current = oriented;
            }

            SKBitmap sized = DownscaleIfNeeded(current, MaxStoredDimension);
            if (!ReferenceEquals(sized, current))
            {
                current.Dispose();
                current = sized;
            }

            using SKData encoded = current.Encode(SKEncodedImageFormat.Webp, WebpQuality) ??
                                   throw new InvalidDataException("Choose a valid image.");
            await using var output = new MemoryStream(encoded.ToArray());
            string name = Guid.NewGuid().ToString("N") + ".webp";
            await store.SaveAsync(name, output, cancellationToken);
            return name;
        }
        finally
        {
            current.Dispose();
        }
    }

    private static SKBitmap DecodeScaled(SKCodec codec, SKImageInfo info)
    {
        int width = info.Width;
        int height = info.Height;
        if (width > MaxStoredDimension || height > MaxStoredDimension)
        {
            float scale = Math.Min((float)MaxStoredDimension / width, (float)MaxStoredDimension / height);
            SKSizeI scaled = codec.GetScaledDimensions(scale);
            width = scaled.Width;
            height = scaled.Height;
        }

        var decodeInfo = new SKImageInfo(width, height);
        var bitmap = new SKBitmap(decodeInfo);
        SKCodecResult result = codec.GetPixels(decodeInfo, bitmap.GetPixels());
        if (result is not (SKCodecResult.Success or SKCodecResult.IncompleteInput))
        {
            bitmap.Dispose();
            throw new InvalidDataException("Choose a valid image.");
        }

        return bitmap;
    }

    private static SKBitmap DownscaleIfNeeded(SKBitmap source, int maxEdge)
    {
        if (source.Width <= maxEdge && source.Height <= maxEdge)
        {
            return source;
        }

        float scale = Math.Min((float)maxEdge / source.Width, (float)maxEdge / source.Height);
        int width = Math.Max(1, (int)Math.Round(source.Width * scale));
        int height = Math.Max(1, (int)Math.Round(source.Height * scale));
        var info = new SKImageInfo(width, height, source.ColorType, source.AlphaType);
        return source.Resize(info, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear))
               ?? source;
    }

    /// <summary>Returns a bitmap drawn the right way up for the photo's EXIF orientation.</summary>
    private static SKBitmap Orient(SKBitmap source, SKEncodedOrigin origin)
    {
        if (origin is SKEncodedOrigin.TopLeft or SKEncodedOrigin.Default)
        {
            return source;
        }

        bool swap = origin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop or SKEncodedOrigin.RightBottom
            or SKEncodedOrigin.LeftBottom;
        var result = new SKBitmap(swap ? source.Height : source.Width, swap ? source.Width : source.Height);
        using var canvas = new SKCanvas(result);
        float w = source.Width, h = source.Height;
        switch (origin)
        {
            case SKEncodedOrigin.TopRight:
                canvas.Scale(-1, 1);
                canvas.Translate(-w, 0);
                break;
            case SKEncodedOrigin.BottomRight:
                canvas.RotateDegrees(180);
                canvas.Translate(-w, -h);
                break;
            case SKEncodedOrigin.BottomLeft:
                canvas.Scale(1, -1);
                canvas.Translate(0, -h);
                break;
            case SKEncodedOrigin.LeftTop:
                canvas.RotateDegrees(90);
                canvas.Scale(1, -1);
                break;
            case SKEncodedOrigin.RightTop:
                canvas.Translate(h, 0);
                canvas.RotateDegrees(90);
                break;
            case SKEncodedOrigin.RightBottom:
                canvas.Translate(h, w);
                canvas.RotateDegrees(90);
                canvas.Scale(-1, 1);
                break;
            case SKEncodedOrigin.LeftBottom:
                canvas.Translate(0, w);
                canvas.RotateDegrees(270);
                break;
        }

        canvas.DrawBitmap(source, 0, 0, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None));
        return result;
    }

    /// <summary>Opens a stored image if <paramref name="name"/> is a well-formed generated name.</summary>
    public Task<Stream?> OpenAsync(string? name, CancellationToken cancellationToken = default) =>
        IsValidName(name) ? store.OpenReadAsync(name!, cancellationToken) : Task.FromResult<Stream?>(null);

    /// <summary>
    /// Opens a WebP copy no wider than <paramref name="width"/>, creating and storing it on first use so phones
    /// never download the full-size photo for a small slot. Falls back to the original if it can't be resized.
    /// </summary>
    public async Task<(Stream Content, string ContentType)?> OpenVariantAsync(
        string name,
        int width,
        CancellationToken cancellationToken = default)
    {
        if (!IsValidName(name) || !VariantWidths.Contains(width))
        {
            return null;
        }

        string variant = VariantName(name, width);
        if (await store.OpenReadAsync(variant, cancellationToken) is { } existing)
        {
            return (existing, "image/webp");
        }

        await ResizeGate.WaitAsync(cancellationToken);
        try
        {
            if (await store.OpenReadAsync(variant, cancellationToken) is { } created)
            {
                return (created, "image/webp");
            }

            await using Stream? source = await store.OpenReadAsync(name, cancellationToken);
            if (source is null)
            {
                return null;
            }

            using var original = new MemoryStream();
            await source.CopyToAsync(original, cancellationToken);
            byte[]? resized = Resize(original.ToArray(), width);
            if (resized is null)
            {
                return (new MemoryStream(original.ToArray()), GetContentType(name));
            }

            try
            {
                await store.SaveAsync(variant, new MemoryStream(resized), cancellationToken);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Azure.RequestFailedException)
            {
                // Another server saved it first, or storage is read-only: the resized bytes are still good to serve.
            }

            return (new MemoryStream(resized), "image/webp");
        }
        finally
        {
            ResizeGate.Release();
        }
    }

    private static byte[]? Resize(byte[] bytes, int width)
    {
        using SKBitmap? source = SKBitmap.Decode(bytes);
        if (source is null)
        {
            return null;
        }

        int targetWidth = Math.Min(width, source.Width);
        int targetHeight = Math.Max(1, (int)Math.Round(source.Height * (targetWidth / (double)source.Width)));
        using SKBitmap? sized = source.Resize(
            new SKImageInfo(targetWidth, targetHeight, source.ColorType, source.AlphaType),
            new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        using SKData? encoded = sized?.Encode(SKEncodedImageFormat.Webp, VariantQuality);
        return encoded?.ToArray();
    }

    public async Task DeleteAsync(string? name, CancellationToken cancellationToken = default)
    {
        if (!IsValidName(name))
        {
            return;
        }

        await store.DeleteAsync(name!, cancellationToken);
        foreach (int width in VariantWidths)
        {
            await store.DeleteAsync(VariantName(name!, width), cancellationToken);
        }
    }

    private static string VariantName(string name, int width) => $"{Path.GetFileNameWithoutExtension(name)}-w{width}.webp";

    /// <summary>Names a store may hold: originals plus their generated smaller copies.</summary>
    internal static bool IsStorableName(string? name) => name is not null && StorablePattern().IsMatch(name);

    public static bool IsValidName(string? name) => name is not null && NamePattern().IsMatch(name);

    public static string GetContentType(string name) =>
        name.EndsWith(".webp", StringComparison.OrdinalIgnoreCase) ? "image/webp" : "image/png";

    [GeneratedRegex(@"^[a-f0-9]{32}\.(png|webp)$")]
    private static partial Regex NamePattern();

    [GeneratedRegex(@"^[a-f0-9]{32}(-w[0-9]{3,4}\.webp|\.(png|webp))$")]
    private static partial Regex StorablePattern();
}