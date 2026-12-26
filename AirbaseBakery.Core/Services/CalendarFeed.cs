using System.Globalization;
using System.Text;
using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.Core.Services;

/// <summary>
/// Builds the owner's private iCalendar (.ics) feed: closed days and paid pickup orders as all-day events.
/// Google Calendar, Apple Calendar and Outlook can subscribe to the feed URL and refresh it periodically.
/// No customer names or emails are included, only order numbers and items.
/// </summary>
public class CalendarFeed(StoreDbContext db, StoreCalendar calendar, TimeProvider clock)
{
    private const int DaysBack = 60;
    private const int DaysAhead = 365;

    public async Task<bool> IsValidTokenAsync(string? token, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(token) || token.Length > 64)
        {
            return false;
        }

        string? expected = await db.StoreSettings.AsNoTracking()
            .OrderBy(x => x.Id)
            .Select(x => x.CalendarFeedToken)
            .FirstOrDefaultAsync(cancellationToken);
        return expected is not null &&
               System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(
                   Encoding.UTF8.GetBytes(token),
                   Encoding.UTF8.GetBytes(expected));
    }

    public async Task<string> BuildAsync(CancellationToken cancellationToken = default)
    {
        DateOnly today = calendar.Today;
        DateOnly from = today.AddDays(-DaysBack), to = today.AddDays(DaysAhead);
        List<DateOnly> closed = await db.BlockedDates.AsNoTracking()
            .Where(d => d.Date >= from && d.Date <= to)
            .OrderBy(d => d.Date)
            .Select(d => d.Date)
            .ToListAsync(cancellationToken);
        List<Order> orders = await db.Orders.AsNoTracking()
            .Include(o => o.Items)
            .Where(o => o.PaymentStatus == PaymentStatuses.Paid && o.PickupDate >= from && o.PickupDate <= to)
            .OrderBy(o => o.PickupDate)
            .ThenBy(o => o.Id)
            .ToListAsync(cancellationToken);

        string stamp = clock.GetUtcNow().UtcDateTime.ToString("yyyyMMdd'T'HHmmss'Z'");
        var ics = new StringBuilder();

        void Line(string text)
        {
            ics.Append(Fold(text)).Append("\r\n");
        }

        Line("BEGIN:VCALENDAR");
        Line("VERSION:2.0");
        Line("PRODID:-//Airbase Bakery//Owner calendar//EN");
        Line("CALSCALE:GREGORIAN");
        Line("METHOD:PUBLISH");
        Line("X-WR-CALNAME:Airbase Bakery");
        Line("X-PUBLISHED-TTL:PT1H");
        Line("REFRESH-INTERVAL;VALUE=DURATION:PT1H");

        foreach (DateOnly day in closed)
        {
            Event(
                Line,
                $"closed-{day:yyyyMMdd}@airbasebakery",
                stamp,
                day,
                "Bakery closed (no pickups)",
                null,
                "TRANSPARENT");
        }

        foreach (Order order in orders)
        {
            string items = string.Join(", ", order.Bakes.Select(i => $"{i.Quantity}× {i.ProductName}").Concat(order.GiftName is { } gift ? [$"free gift: {gift}"] : []));
            Event(
                Line,
                $"order-{order.Id}@airbasebakery",
                stamp,
                order.PickupDate,
                $"Pickup #{order.Id}: {items}",
                $"Order #{order.Id} ({order.FulfillmentStatus}). {items}",
                "OPAQUE");
        }

        Line("END:VCALENDAR");
        return ics.ToString();
    }

    /// <summary>One customer's pickup, for the "Add to calendar" button on their confirmation.</summary>
    public static string BuildPickup(Order order, PickupPlace place, string? confirmationCode, DateTimeOffset now)
    {
        string items = string.Join(", ", order.Bakes.Select(i => $"{i.Quantity}× {i.ProductName}").Concat(order.GiftName is { } gift ? [$"free gift: {gift}"] : []));
        var ics = new StringBuilder();
        void Line(string text) => ics.Append(Fold(text)).Append("\r\n");

        Line("BEGIN:VCALENDAR");
        Line("VERSION:2.0");
        Line("PRODID:-//Airbase Bakery//Pickup//EN");
        (TimeOnly Start, TimeOnly End)? hours = ReadHours(place.Hours);
        Event(
            Line,
            $"pickup-{order.Id}@airbasebakery",
            now.UtcDateTime.ToString("yyyyMMdd'T'HHmmss'Z'"),
            order.PickupDate,
            place.Hours is null || hours is not null ? "Airbase Bakery pickup" : $"Airbase Bakery pickup, {place.Hours}",
            $"Order #{order.Id}: {items}" + (place.Where is null ? string.Empty : $"\nWhere: {place.Where}") + (string.IsNullOrWhiteSpace(confirmationCode) ? string.Empty : $"\nConfirmation code: {confirmationCode}"),
            "TRANSPARENT",
            hours,
            place.Where);
        Line("END:VCALENDAR");
        return ics.ToString();
    }

    /// <summary>"9:00 AM – 11:00 AM" as times. Null when it was written another way, and then the whole day is used.</summary>
    private static (TimeOnly Start, TimeOnly End)? ReadHours(string? hours)
    {
        string[] parts = (hours ?? string.Empty).Split(['–', '—', '-'], StringSplitOptions.TrimEntries);
        return parts.Length == 2 &&
               TimeOnly.TryParse(parts[0], CultureInfo.InvariantCulture, out TimeOnly start) &&
               TimeOnly.TryParse(parts[1], CultureInfo.InvariantCulture, out TimeOnly end) && start < end
            ? (start, end)
            : null;
    }

    /// <summary>One entry: the whole day, or the given hours by the clock where the bakery is.</summary>
    private static void Event(
        Action<string> line,
        string uid,
        string stamp,
        DateOnly day,
        string summary,
        string? description,
        string transparency,
        (TimeOnly Start, TimeOnly End)? hours = null,
        string? where = null)
    {
        line("BEGIN:VEVENT");
        line("UID:" + uid);
        line("DTSTAMP:" + stamp);
        if (hours is { } open)
        {
            line($"DTSTART:{day:yyyyMMdd}T{open.Start:HHmmss}");
            line($"DTEND:{day:yyyyMMdd}T{open.End:HHmmss}");
        }
        else
        {
            line($"DTSTART;VALUE=DATE:{day:yyyyMMdd}");
            line($"DTEND;VALUE=DATE:{day.AddDays(1):yyyyMMdd}");
        }

        line("SUMMARY:" + Escape(summary));
        if (description is not null)
        {
            line("DESCRIPTION:" + Escape(description));
        }

        if (!string.IsNullOrWhiteSpace(where))
        {
            line("LOCATION:" + Escape(where));
        }

        line("TRANSP:" + transparency);
        line("END:VEVENT");
    }

    /// <summary>RFC 5545 text escaping.</summary>
    public static string Escape(string text) =>
        text.Replace("\\", "\\\\")
            .Replace(";", "\\;")
            .Replace(",", "\\,")
            .Replace("\r\n", "\\n")
            .Replace("\n", "\\n")
            .Replace("\r", string.Empty);

    /// <summary>RFC 5545 line folding: lines longer than 75 octets continue on the next line after a space.</summary>
    public static string Fold(string line)
    {
        if (Encoding.UTF8.GetByteCount(line) <= 75)
        {
            return line;
        }

        var result = new StringBuilder();
        int octets = 0;
        foreach (Rune rune in line.EnumerateRunes())
        {
            int size = rune.Utf8SequenceLength;
            if (octets + size > 75)
            {
                result.Append("\r\n ");
                octets = 1;
            }

            result.Append(rune.ToString());
            octets += size;
        }

        return result.ToString();
    }
}