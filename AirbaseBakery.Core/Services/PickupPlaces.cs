using System.Globalization;
using System.Text.RegularExpressions;
using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.Core.Services;

/// <summary>When on the day, where, and how an order is handed over. Any of them can be unknown.</summary>
/// <param name="CancelRule">Until when the customer can cancel for a refund, in words. Null for a private pickup or custom bake, which is final once paid.</param>
public sealed partial record PickupPlace(string? Hours, string? Where, string? Instructions = null, string? CancelRule = null)
{
    /// <summary>What customers are told before and after paying, so the last day to cancel is never a surprise.</summary>
    public static string CancelRuleFor(DateOnly? lastDay, DateOnly today) =>
        lastDay is { } day && today <= day
            ? $"Cancel by {Format.WeekdayAndDay(day)} for a full refund. After that, all orders are final."
            : "All orders for this pickup date are final.";

    /// <summary>A map link for a full address. Null for a loose description ("by the main gate"), which a map would get wrong.</summary>
    public static string? MapUrl(string? where) =>
        where is not null && Postcode().IsMatch(where)
            ? $"https://www.google.com/maps/search/?api=1&query={Uri.EscapeDataString(where.Trim())}"
            : null;

    /// <summary>"9:00 AM – 11:00 AM" as times. Null when it was written another way, and then the whole day is used.</summary>
    public static (TimeOnly Start, TimeOnly End)? ReadHours(string? hours)
    {
        string[] parts = (hours ?? string.Empty).Split(['–', '—', '-'], StringSplitOptions.TrimEntries);
        return parts.Length == 2 &&
               TimeOnly.TryParse(parts[0], CultureInfo.InvariantCulture, out TimeOnly start) &&
               TimeOnly.TryParse(parts[1], CultureInfo.InvariantCulture, out TimeOnly end) && start < end
            ? (start, end)
            : null;
    }

    /// <summary>What makes a place a full address: a UK postcode, or a US state and ZIP code. address-picker.js reads it too.</summary>
    public const string PostcodePattern = @"\b[A-Z]{1,2}\d[A-Z\d]? ?\d[A-Z]{2}\b|\b[A-Z]{2} \d{5}\b";

    [GeneratedRegex(PostcodePattern, RegexOptions.IgnoreCase)]
    private static partial Regex Postcode();
}

/// <summary>Answers "what time, where and how?" for an order, the same way on every page and in every email.</summary>
public sealed class PickupPlaces(StoreDbContext db, StoreConfigReader store, StoreCalendar calendar)
{
    public async Task<PickupPlace> FindAsync(Order order, CancellationToken cancellationToken = default) =>
        (await FindAsync([order], cancellationToken))[order.Id];

    /// <summary>The same for many orders, by order number.</summary>
    public async Task<Dictionary<int, PickupPlace>> FindAsync(IReadOnlyCollection<Order> orders, CancellationToken cancellationToken = default)
    {
        List<int> requestIds = orders.Select(o => o.CustomRequestId).OfType<int>().Distinct().ToList();
        List<DateOnly> dates = orders.Select(o => o.PickupDate).Distinct().ToList();
        // A custom order can have its own hours and place.
        Dictionary<int, PickupPlace> requested = requestIds.Count == 0 ? [] : await db.CustomRequests.Where(r => requestIds.Contains(r.Id))
            .Select(r => new { r.Id, Place = new PickupPlace(r.ApprovedPickupWindow, r.ApprovedPickupLocation, r.ApprovedPickupInstructions, null) })
            .ToDictionaryAsync(r => r.Id, r => r.Place, cancellationToken);
        var days = await db.PickupDays.Where(d => dates.Contains(d.Date))
            .Select(d => new { d.Date, Hours = d.PickupWindow, Where = d.Location, d.Instructions, d.FreeRefundDeadlineDate })
            .ToDictionaryAsync(d => d.Date, cancellationToken);
        var places = new Dictionary<int, PickupPlace>();
        foreach (Order order in orders)
        {
            PickupPlace? own = order.CustomRequestId is { } requestId ? requested.GetValueOrDefault(requestId) : null;
            var day = days.GetValueOrDefault(order.PickupDate);
            places[order.Id] = new PickupPlace(
                First(own?.Hours, day?.Hours),
                First(own?.Where, day?.Where) ?? First((await store.GetAsync()).CommonPickupLocation), // only when the date itself is gone
                // Directions to the usual place would be wrong for an order handed over somewhere else.
                string.IsNullOrWhiteSpace(own?.Where) ? First(own?.Instructions, day?.Instructions) : First(own.Instructions),
                order.IsCustomOrder ? null : PickupPlace.CancelRuleFor(day?.FreeRefundDeadlineDate, calendar.Today));
        }

        return places;
    }

    private static string? First(params string?[] options) => options.FirstOrDefault(o => !string.IsNullOrWhiteSpace(o));
}
