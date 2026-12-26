using System.Globalization;
using System.Xml.Linq;
using AirbaseBakery.Core.Models;
using SkiaSharp;

namespace AirbaseBakery.Core.Images;

/// <summary>
/// Draws the logo for places that can't use the page's styles: browser tabs, phone home screens and emails. That is the
/// owner's picture, or the built-in roll in the site's colors, which the pages show from <c>icons.svg</c>.
/// </summary>
public static class BrandArt
{
    private const float ViewBox = 64;

    /// <summary>A cinnamon roll with a loose end, 62 wide in the middle of the drawing.</summary>
    private const string Roll =
        "M30.2 32a5.9 5.9 0 0 1 11.8 0a14.1 14.1 0 0 1-28.2 0a22.3 22.3 0 0 1 44.6 0A30.5 30.5 0 0 1 26.2 62.45A31 31 0 1 0 12.75 7.7A33.7 33.7 0 0 0 2.4 32a25.5 25.5 0 0 0 51 0a17.3 17.3 0 0 0-34.6 0a9.1 9.1 0 0 0 18.2 0a.9.9 0 0 0-1.8 0a2.5 2.5 0 0 1-5 0Z";

    private const float RollScale = 0.8f;

    /// <summary>Raise this when the drawing changes, so browsers and mail apps stop using their saved copy.</summary>
    private const string Drawing = "2";

    /// <summary>Changes with the colors and picture, so saved copies of the logo are replaced when they are.</summary>
    public static string Version(SitePalette colors, string? pictureName = null) =>
        (Drawing + SitePalette.Canonical(colors.Primary) + SitePalette.Canonical(colors.Surface)).Replace("#", string.Empty) +
        Path.GetFileNameWithoutExtension(pictureName);

    public static string Svg(SitePalette colors) => $"""
        <svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 64 64">
            <circle cx="32" cy="32" r="31" fill="{colors.Primary}"/>
            <path transform="translate(6.4 6.4) scale(.8)" d="{Roll}" fill="{colors.Surface}"/>
        </svg>
        """;

    /// <summary>
    /// The built-in roll for the round sender picture in an inbox. Mail services only take a strict kind of drawing (SVG
    /// Tiny PS, from the BIMI standard): a title, a filled square, and no photos, so an uploaded logo can't be used.
    /// </summary>
    public static string SenderSvg(SitePalette colors) => $"""
        <svg xmlns="http://www.w3.org/2000/svg" version="1.2" baseProfile="tiny-ps" viewBox="0 0 64 64">
            <title>Airbase Bakery</title>
            <rect width="64" height="64" fill="{colors.Primary}"/>
            <path transform="translate(6.4 6.4) scale(.8)" d="{Roll}" fill="{colors.Surface}"/>
        </svg>
        """;

    /// <summary>The owner's picture as a square PNG, or null when it can't be read.</summary>
    /// <param name="fillSquare">Puts the background color behind see-through parts, which phones would turn black.</param>
    /// <param name="keepInside">Leaves room around it, for phones that cut icons into a circle.</param>
    public static byte[]? Png(byte[] picture, SitePalette colors, int size, bool fillSquare = false, bool keepInside = false)
    {
        using SKImage? source = SKImage.FromEncodedData(picture);
        if (source is null)
        {
            return null;
        }

        using var surface = SKSurface.Create(new SKImageInfo(size, size, SKColorType.Rgba8888, SKAlphaType.Premul));
        surface.Canvas.Clear(fillSquare ? SKColor.Parse(colors.Surface) : SKColors.Transparent);
        float side = Math.Min(source.Width, source.Height);
        SKRect middle = SKRect.Create((source.Width - side) / 2, (source.Height - side) / 2, side, side);
        SKRect spot = SKRect.Create(size, size);
        if (keepInside)
        {
            using SKBitmap corner = SKBitmap.FromImage(source.Subset(SKRectI.Create((int)middle.Left, (int)middle.Top, 1, 1)));
            SKColor edge = corner.GetPixel(0, 0);
            if (edge.Alpha == 255)
            {
                surface.Canvas.Clear(edge); // Its own background carries on, instead of a frame in another color.
            }

            spot.Inflate(-size * 0.12f, -size * 0.12f);
        }

        surface.Canvas.DrawImage(
            source, middle, spot, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        return Encode(surface);
    }

    /// <param name="fillSquare">Fills the corners too, for phones that cut icons to their own shape.</param>
    public static byte[] Png(SitePalette colors, int size, bool fillSquare = false)
    {
        SKColor ink = SKColor.Parse(colors.Primary);
        SKColor paper = SKColor.Parse(colors.Surface);
        using var surface = SKSurface.Create(new SKImageInfo(size, size, SKColorType.Rgba8888, SKAlphaType.Premul));
        SKCanvas canvas = surface.Canvas;
        canvas.Clear(fillSquare ? ink : SKColors.Transparent);
        canvas.Scale(size / ViewBox);
        if (fillSquare)
        {
            // Keeps the roll inside the part every phone shows.
            canvas.Scale(0.86f, 0.86f, ViewBox / 2, ViewBox / 2);
        }

        using var fill = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Fill, Color = ink };
        canvas.DrawCircle(32, 32, 31, fill);
        using SKPath roll = SKPath.ParseSvgPathData(Roll);
        fill.Color = paper;
        canvas.Scale(RollScale, RollScale, ViewBox / 2, ViewBox / 2);
        canvas.DrawPath(roll, fill);

        return Encode(surface);
    }

    /// <summary>The roll by itself. Android draws the small picture at the top of the screen in one color of its own.</summary>
    public static byte[] Badge(int size)
    {
        using var surface = SKSurface.Create(new SKImageInfo(size, size, SKColorType.Rgba8888, SKAlphaType.Premul));
        surface.Canvas.Clear(SKColors.Transparent);
        surface.Canvas.Scale(size / ViewBox);
        using SKPath roll = SKPath.ParseSvgPathData(Roll);
        using var fill = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Fill, Color = SKColors.White };
        surface.Canvas.DrawPath(roll, fill);
        return Encode(surface);
    }

    /// <summary>
    /// A season's border as a picture, twice side by side, for emails: mail apps don't show the drawing itself. It reads the
    /// circles, ellipses and paths those drawings are made of.
    /// </summary>
    public static byte[] Season(string svg, SitePalette colors)
    {
        const int width = 1200, margin = 14;
        XElement tile = XDocument.Parse(svg).Descendants().First(e => e.Name.LocalName == "symbol");
        float[] box = Numbers(tile.Attribute("viewBox")!.Value);
        float scale = width / 2f / box[2];
        using var surface = SKSurface.Create(new SKImageInfo(width, (int)(box[3] * scale) + 2 * margin, SKColorType.Rgba8888, SKAlphaType.Premul));
        SKCanvas canvas = surface.Canvas;
        canvas.Clear(SKColor.Parse(colors.Surface));
        for (int i = 0; i < 2; i++)
        {
            canvas.Save();
            canvas.Translate(i * width / 2f, margin);
            canvas.Scale(scale);
            foreach (XElement shape in tile.Elements())
            {
                DrawShape(canvas, shape, colors);
            }

            canvas.Restore();
        }

        return Encode(surface);
    }

    private static void DrawShape(SKCanvas canvas, XElement shape, SitePalette colors)
    {
        canvas.Save();
        if (shape.Attribute("transform")?.Value is { } turn)
        {
            float[] rotate = Numbers(turn["rotate(".Length..^1]);
            canvas.RotateDegrees(rotate[0], rotate[1], rotate[2]);
        }

        float Number(string name) => float.Parse(shape.Attribute(name)?.Value ?? "0", CultureInfo.InvariantCulture);
        SKColor? ColorOf(string name) => shape.Attribute(name)?.Value switch
        {
            "var(--color-primary)" => SKColor.Parse(colors.Primary),
            "var(--color-secondary)" => SKColor.Parse(colors.Accent),
            "var(--color-surface)" => SKColor.Parse(colors.Surface),
            _ => null
        };
        if (ColorOf("fill") is { } fill)
        {
            using var paint = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Fill, Color = fill };
            Draw(paint);
        }

        if (ColorOf("stroke") is { } stroke)
        {
            bool isRound = shape.Attribute("stroke-linecap") is not null;
            using var paint = new SKPaint
            {
                IsAntialias = true, Style = SKPaintStyle.Stroke, Color = stroke, StrokeWidth = Number("stroke-width"),
                StrokeCap = isRound ? SKStrokeCap.Round : SKStrokeCap.Butt, StrokeJoin = isRound ? SKStrokeJoin.Round : SKStrokeJoin.Miter
            };
            Draw(paint);
        }

        canvas.Restore();

        void Draw(SKPaint paint)
        {
            switch (shape.Name.LocalName)
            {
                case "circle":
                    canvas.DrawCircle(Number("cx"), Number("cy"), Number("r"), paint);
                    break;
                case "ellipse":
                    canvas.DrawOval(Number("cx"), Number("cy"), Number("rx"), Number("ry"), paint);
                    break;
                default:
                    using (SKPath path = SKPath.ParseSvgPathData(shape.Attribute("d")!.Value))
                    {
                        canvas.DrawPath(path, paint);
                    }

                    break;
            }
        }
    }

    private static float[] Numbers(string text) =>
        text.Split([' ', ','], StringSplitOptions.RemoveEmptyEntries).Select(n => float.Parse(n, CultureInfo.InvariantCulture)).ToArray();

    /// <summary>Changes with the colors, like <see cref="Version"/>.</summary>
    public static string SeasonVersion(SitePalette colors) => Version(colors) + SitePalette.Canonical(colors.Accent).TrimStart('#');

    private static byte[] Encode(SKSurface surface)
    {
        using SKImage image = surface.Snapshot();
        using SKData png = image.Encode(SKEncodedImageFormat.Png, 100);
        return png.ToArray();
    }
}
