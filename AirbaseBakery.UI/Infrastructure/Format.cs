using System.Globalization;
using AirbaseBakery.Core.Models;

namespace AirbaseBakery.UI.Infrastructure;

/// <summary>Display formatting shared by all pages (prices are USD; dates are UK calendar dates).</summary>
public static class Format
{
    private static readonly CultureInfo Usd = CultureInfo.GetCultureInfo("en-US");
    private static readonly CultureInfo Uk = CultureInfo.GetCultureInfo("en-GB");

    public static string Money(long cents) => (cents / 100m).ToString("C", Usd);
    public static string Date(DateOnly date) => date.ToString("ddd d MMM yyyy", Uk);
    public static string LongDate(DateOnly date) => date.ToString("dddd d MMMM yyyy", Uk);
    public static string DateRange(SeasonDates dates) =>
        $"{dates.Start.ToString("d MMM", Uk)} – {dates.End.ToString("d MMM yyyy", Uk)}";
    public static string Iso(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    public static string Timestamp(DateTimeOffset value) => value.ToString("d MMM yyyy, HH:mm", Uk);
}