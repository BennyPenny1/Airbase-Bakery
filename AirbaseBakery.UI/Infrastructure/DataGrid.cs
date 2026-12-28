using System.Globalization;
using Microsoft.AspNetCore.Html;

namespace AirbaseBakery.UI.Infrastructure;

/// <summary>
/// A table shown a page at a time that sorts by its headings (<c>data-grid.js</c>, <c>data-grid.css</c>). DESIGN.md says how to
/// build one from <c>_GridHead</c> and <c>_GridPager</c>.
/// </summary>
public static class DataGrid
{
    /// <summary>How many rows a page shows.</summary>
    public const int PageSize = 10;

    /// <summary>How many rows a page can show instead, chosen under the table. The browser remembers it for each table.</summary>
    public static readonly int[] PageSizes = [PageSize, 25, 50, 100];

    /// <summary>The width of a row's bar next to the biggest one, for its <c>style</c>.</summary>
    public static string BarWidth(long value, long biggest) =>
        $"width: {(biggest > 0 ? Math.Max(0, value) * 100m / biggest : 0).ToString("0.#", CultureInfo.InvariantCulture)}%";

    /// <summary>An amount of money. Below zero it gets a minus and turns red (<c>--color-cost</c>).</summary>
    /// <param name="signed">Puts a plus on what came in, for a list that mixes both.</param>
    public static IHtmlContent Amount(long cents, bool signed = false) =>
        Signed(cents < 0, (signed && cents >= 0 ? "+" : null) + Format.Money(Math.Abs(cents)));

    /// <summary>Money that went out, so it always reads as a cost: a minus, in red.</summary>
    public static IHtmlContent Cost(long cents) => Amount(-cents);

    /// <summary>A percentage, shown the same way.</summary>
    public static IHtmlContent Percent(decimal percent) =>
        Signed(percent < 0, Math.Abs(percent).ToString("0.0", CultureInfo.InvariantCulture) + "%");

    private static HtmlString Signed(bool isNegative, string text) =>
        new(isNegative ? $"<span class=\"is-negative\">−{text}</span>" : text);
}

/// <summary>A heading that sorts. Give each row what to sort by as <c>data-{Key}</c>, blank when it isn't known.</summary>
/// <param name="BiggestFirst">Numbers and dates start from the biggest or newest, names from A.</param>
/// <param name="Chosen">The rows already come sorted by this one, from the biggest.</param>
/// <param name="Rising">With <paramref name="Chosen"/>: from the smallest instead.</param>
public sealed record GridHead(string Key, string Text, string? Css = null, bool BiggestFirst = false, bool Chosen = false, bool Rising = false);

/// <summary>Where a list of cards is (<c>_ListPager</c>), with as many on a page as a data grid. A page that isn't there becomes the nearest one.</summary>
public sealed record ListPager(int Asked, int Total)
{
    public int Pages => Math.Max(1, (Total + DataGrid.PageSize - 1) / DataGrid.PageSize);
    public int Page => Math.Clamp(Asked, 1, Pages);
    public int Skip => (Page - 1) * DataGrid.PageSize;
    public int First => Skip + 1;
    public int Last => Math.Min(Skip + DataGrid.PageSize, Total);
}
