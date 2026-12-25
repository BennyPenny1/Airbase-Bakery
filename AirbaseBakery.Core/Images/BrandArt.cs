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

    private const string Swirl =
        "M32 37a2 2 0 0 1 4 0a4 4 0 0 1-8 0a6 6 0 0 1 12 0a8 8 0 0 1-16 0a10 10 0 0 1 20 0a12 12 0 0 1-24 0";

    private const string Star =
        "M32 9.5l1.41 4.06 4.3.09-3.43 2.59 1.25 4.11L32 17.9l-3.53 2.45 1.25-4.11-3.43-2.59 4.3-.09Z";

    /// <summary>Changes with the colors, so saved copies of the logo are replaced when the theme is.</summary>
    public static string Version(SitePalette colors) =>
        (SitePalette.Canonical(colors.Primary) + SitePalette.Canonical(colors.Surface)).Replace("#", string.Empty);

    public static string Svg(SitePalette colors) => $"""
        <svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 64 64">
            <circle cx="32" cy="32" r="31" fill="{colors.Primary}"/>
            <g fill="none" stroke="{colors.Surface}" stroke-linecap="round">
                <circle cx="32" cy="32" r="27" stroke-width="2"/>
                <path d="{Swirl}" stroke-width="2.4"/>
            </g>
            <path d="{Star}" fill="{colors.Surface}"/>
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
            // Keeps the ring inside the part every phone shows.
            canvas.Scale(0.86f, 0.86f, ViewBox / 2, ViewBox / 2);
        }

        using var fill = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Fill, Color = ink };
        using var line = new SKPaint
        {
            IsAntialias = true, Style = SKPaintStyle.Stroke, Color = paper, StrokeWidth = 2, StrokeCap = SKStrokeCap.Round
        };
        canvas.DrawCircle(32, 32, 31, fill);
        canvas.DrawCircle(32, 32, 27, line);
        using SKPath swirl = SKPath.ParseSvgPathData(Swirl);
        line.StrokeWidth = 2.4f;
        canvas.DrawPath(swirl, line);
        using SKPath star = SKPath.ParseSvgPathData(Star);
        fill.Color = paper;
        canvas.DrawPath(star, fill);

        using SKImage image = surface.Snapshot();
        using SKData png = image.Encode(SKEncodedImageFormat.Png, 100);
        return png.ToArray();
    }
}
