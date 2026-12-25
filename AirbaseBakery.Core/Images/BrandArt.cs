using AirbaseBakery.Core.Models;
using SkiaSharp;

namespace AirbaseBakery.Core.Images;

/// <summary>
/// Draws the built-in logo in the site's own three colors, for places that can't use the page's styles: browser tabs,
/// phone home screens and emails. The pages use the same shapes from <c>icons.svg</c>.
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

    /// <summary>Changes with the colors, so saved copies of the logo are replaced when the theme is.</summary>
    public static string Version(SitePalette colors) =>
        (Drawing + SitePalette.Canonical(colors.Primary) + SitePalette.Canonical(colors.Surface)).Replace("#", string.Empty);

    public static string Svg(SitePalette colors) => $"""
        <svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 64 64">
            <circle cx="32" cy="32" r="31" fill="{colors.Primary}"/>
            <path transform="translate(6.4 6.4) scale(.8)" d="{Roll}" fill="{colors.Surface}"/>
        </svg>
        """;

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

        using SKImage image = surface.Snapshot();
        using SKData png = image.Encode(SKEncodedImageFormat.Png, 100);
        return png.ToArray();
    }
}
