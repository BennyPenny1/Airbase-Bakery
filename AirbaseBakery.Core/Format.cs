using System.Globalization;
using AirbaseBakery.Core.Models;

namespace AirbaseBakery.Core;

/// <summary>How prices and dates are written on every page and in every email: American style, whatever computer the site runs on.</summary>
public static class Format
{
    private static readonly CultureInfo Us = CultureInfo.GetCultureInfo("en-US");

    public static string Money(long cents) => (cents / 100m).ToString("C", Us);

    /// <summary>What the owner typed in dollars, in whole cents.</summary>
    /// <summary>For words that start a line: "sets of 2" becomes "Sets of 2".</summary>
    public static string Capital(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];

    /// <summary>Anything over $20 million counts as that, so a slip of the keyboard is refused as a price and not a crash.</summary>
    public static int Cents(decimal dollars) => (int)Math.Round(Math.Clamp(dollars, -20_000_000m, 20_000_000m) * 100m, MidpointRounding.AwayFromZero);

    public static int? Cents(decimal? dollars) => dollars is { } typed ? Cents(typed) : null;

    /// <summary>Jan 2</summary>
    public static string Day(DateOnly date) => date.ToString("MMM d", Us);

    /// <summary>January 2</summary>
    public static string MonthDay(DateOnly date) => date.ToString("MMMM d", Us);

    /// <summary>Saturday</summary>
    public static string Weekday(DateOnly date) => date.ToString("dddd", Us);

    /// <summary>Saturday, January 2</summary>
    public static string WeekdayAndDay(DateOnly date) => date.ToString("dddd, MMMM d", Us);

    /// <summary>Sat, Jan 2</summary>
    public static string ShortDate(DateOnly date) => date.ToString("ddd, MMM d", Us);

    /// <summary>Sat, Jan 2, 2027</summary>
    public static string Date(DateOnly date) => date.ToString("ddd, MMM d, yyyy", Us);

    /// <summary>Jan 2, 2027</summary>
    public static string PlainDate(DateOnly date) => date.ToString("MMM d, yyyy", Us);

    /// <summary>Saturday, January 2, 2027</summary>
    public static string LongDate(DateOnly date) => date.ToString("dddd, MMMM d, yyyy", Us);

    /// <summary>January 2, 2027</summary>
    public static string FullDate(DateOnly date) => date.ToString("MMMM d, yyyy", Us);

    public static string DateRange(SeasonDates dates) => $"{Day(dates.Start)} – {dates.End.ToString("MMM d, yyyy", Us)}";

    /// <summary>"1 roll", "2 rolls".</summary>
    public static string Count(int number, string thing) => $"{number} {thing}{(number == 1 ? string.Empty : "s")}";

    public static string Iso(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    public static string Timestamp(DateTimeOffset value) => value.ToString("MMM d, yyyy, h:mm tt", Us);

    /// <summary>
    /// One text cell for a CSV file. Customers choose some of these values, and a spreadsheet runs any cell that starts
    /// like a formula, so those get a leading apostrophe that keeps them plain text.
    /// </summary>
    public static string Csv(string? value)
    {
        string text = value ?? string.Empty;
        if (text.Length > 0 && "=+-@\t\r".Contains(text[0]))
        {
            text = "'" + text;
        }

        return text.AsSpan().IndexOfAny(",\"\r\n") >= 0 ? "\"" + text.Replace("\"", "\"\"") + "\"" : text;
    }
}