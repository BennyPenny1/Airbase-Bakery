using System.Globalization;
using System.Text.RegularExpressions;
using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.Core.Services;

/// <summary>When on the day, where, and how an order is handed over. Any of them can be unknown.</summary>
/// <param name="CancelRule">Until when the customer can cancel for a refund, in words. Null for a custom order, which is agreed by message.</param>
public sealed partial record PickupPlace(string? Hours, string? Where, string? Instructions = null, string? CancelRule = null)
{
    /// <summary>What customers are told before and after paying, so the last day to cancel is never a surprise.</summary>
    public static string CancelRuleFor(DateOnly? lastDay, DateOnly today) =>
        lastDay is { } day && today <= day
            ? $"Cancel by {day.ToString("dddd, MMMM d", CultureInfo.GetCultureInfo("en-US"))} for a full refund. After that, all orders are final."
            : "All orders for this pickup date are final.";

    /// <summary>A map link for a full address. Null for a loose description ("by the main gate"), which a map would get wrong.</summary>
    public static string? MapUrl(string? where) =>
        where is not null && Postcode().IsMatch(where)
            ? $"https://www.google.com/maps/search/?api=1&query={Uri.EscapeDataString(where.Trim())}"
            : null;

    /// <summary>What makes a place a full address: a UK postcode, or a US state and ZIP code. address-picker.js reads it too.</summary>
    public const string PostcodePattern = @"\b[A-Z]{1,2}\d[A-Z\d]? ?\d[A-Z]{2}\b|\b[A-Z]{2} \d{5}\b";

    [GeneratedRegex(PostcodePattern, RegexOptions.IgnoreCase)]
    private static partial Regex Postcode();
}

/// <summary>Answers "what time, where and how?" for an order, the same way on every page and in every email.</summary>
public sealed class PickupPlaces(StoreDbContext db, StoreConfigReader store, StoreCalendar calendar)
{
    public async Task<PickupPlace> FindAsync(Order order, CancellationToken cancellationToken = default)
    {
        // A custom order can have its own hours and place.
        PickupPlace? own = order.CustomRequestId is { } requestId
            ? await db.CustomRequests.Where(r => r.Id == requestId)
                .Select(r => new PickupPlace(r.ApprovedPickupWindow, r.ApprovedPickupLocation, r.ApprovedPickupInstructions))
                .FirstOrDefaultAsync(cancellationToken)
            : null;
        var day = await db.PickupDays.Where(d => d.Date == order.PickupDate)
            .Select(d => new { Hours = d.PickupWindow, Where = d.Location, d.Instructions, d.FreeRefundDeadlineDate })
            .FirstOrDefaultAsync(cancellationToken);
        string? where = First(own?.Where, day?.Where);
        return new PickupPlace(
            First(own?.Hours, day?.Hours),
            where ?? First((await store.GetAsync()).CommonPickupLocation), // only when the date itself is gone
            // Directions to the usual place would be wrong for an order handed over somewhere else.
            string.IsNullOrWhiteSpace(own?.Where) ? First(own?.Instructions, day?.Instructions) : First(own.Instructions),
            order.IsCustomOrder ? null : PickupPlace.CancelRuleFor(day?.FreeRefundDeadlineDate, calendar.Today));
    }

    private static string? First(params string?[] options) => options.FirstOrDefault(o => !string.IsNullOrWhiteSpace(o));
}
