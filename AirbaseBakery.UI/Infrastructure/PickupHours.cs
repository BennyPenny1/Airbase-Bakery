using System.Globalization;

namespace AirbaseBakery.UI.Infrastructure;

/// <summary>Pickup hours as the owner picks them, a start and an end, and as they are kept and shown: "9:00 AM – 12:00 PM".</summary>
public static class PickupHours
{
    private static readonly CultureInfo Us = CultureInfo.GetCultureInfo("en-US");

    private static readonly List<(string Value, string Label)> HalfHours =
        [.. Enumerable.Range(0, 31).Select(i => new TimeOnly(6, 0).AddMinutes(30 * i)).Select(time => (Value(time), Label(time)))];

    /// <summary>Every half hour from 6 AM to 9 PM, plus the time that is already picked when it is another one.</summary>
    public static IEnumerable<(string Value, string Label)> Choices(string? picked) =>
        HalfHours.Any(choice => choice.Value == picked) || !TryRead(picked, out TimeOnly time)
            ? HalfHours
            : HalfHours.Append((Value(time), Label(time))).OrderBy(choice => choice.Item1, StringComparer.Ordinal);

    /// <summary>Null when either isn't a time.</summary>
    public static string? Between(string? start, string? end) =>
        TryRead(start, out TimeOnly from) && TryRead(end, out TimeOnly until) ? $"{Label(from)} – {Label(until)}" : null;

    public const string EndsTooSoon = "Pickup has to end after it starts.";

    /// <summary>False when either isn't a time.</summary>
    public static bool EndTooSoon(string? start, string? end) =>
        TryRead(start, out TimeOnly from) && TryRead(end, out TimeOnly until) && until <= from;

    /// <summary>The start and end of saved hours. Mornings, 9 to 12, when they can't be read.</summary>
    public static (string Start, string End) Parse(string? window)
    {
        string[] parts = (window ?? string.Empty).Split(['–', '-', '—'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        return parts.Length == 2 && TimeOnly.TryParse(parts[0], Us, out TimeOnly start) && TimeOnly.TryParse(parts[1], Us, out TimeOnly end)
            ? (Value(start), Value(end))
            : ("09:00", "12:00");
    }

    private static bool TryRead(string? value, out TimeOnly time) =>
        TimeOnly.TryParseExact(value, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out time);

    private static string Value(TimeOnly time) => time.ToString("HH:mm", CultureInfo.InvariantCulture);
    private static string Label(TimeOnly time) => time.ToString("h:mm tt", Us);
}
