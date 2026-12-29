using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Services;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.UI.Infrastructure;

/// <summary>The steps of a pickup date, in the order the owner does them. Looking through its orders isn't one, but keeps the date.</summary>
public enum PickupStep
{
    Orders,
    Bake,
    Labels,
    Pickup
}

/// <param name="Orders">Paid orders for the date.</param>
/// <param name="Open">Those not picked up yet.</param>
/// <param name="Unpaid">Requests with a price sent, waiting for the customer to pay.</param>
public sealed record PickupRunDate(DateOnly Date, int Orders, int Open, int Unpaid);

/// <summary>An order that began as a request, on a pickup date.</summary>
/// <param name="Place">"2:00 PM · Main gate". Empty when neither is known.</param>
/// <param name="IsPrivate">Handed over on its own day, or at its own time or place, rather than with everyone else's.</param>
public sealed record RequestedPickup(int OrderId, int? RequestId, string Name, string Place, bool IsPrivate, bool IsPaid, bool IsDone);

/// <summary>One pickup on the owner's calendar: a date's lineup, or one customer's private pickup.</summary>
/// <param name="Customer">Whose private pickup it is. Null for the lineup.</param>
/// <param name="Where">Only when it isn't the usual place.</param>
/// <param name="PickupDayId">The pickup date. Null for a private pickup, and for orders whose date is gone.</param>
/// <param name="OrderId">The private pickup's order. Null for the lineup.</param>
public sealed record CalendarPickup(
    DateOnly Date, string? Customer, string? Hours, string? Where, int Orders, int Bakes, int? PickupDayId = null, int? OrderId = null, bool IsHidden = false);

/// <summary>The pickup date the owner is working on, shown in the bar over each of its steps.</summary>
/// <param name="Date">Null before there is any pickup date or order.</param>
/// <param name="ToBake">"30 rolls and 12 cookies".</param>
/// <param name="Overdue">Orders still open from days that have passed.</param>
public sealed record PickupRun(PickupRunDate? Date, PickupStep Step, string ToBake, IReadOnlyList<PickupRunDate> Dates, int Overdue, DateOnly Today)
{
    /// <summary>With the unpaid ones last.</summary>
    public IReadOnlyList<RequestedPickup> Private { get; init; } = [];

    /// <summary>Custom bakes to hand over with everyone else's, once the customer has paid.</summary>
    public IReadOnlyList<RequestedPickup> UnpaidBakes { get; init; } = [];

    /// <summary>Paid orders to hand over at the date's usual time and place.</summary>
    public int UsualOrders => (Date?.Orders ?? 0) - Private.Count(p => p.IsPaid);

    /// <summary>When and where everyone else picks up. Null on a date that was never opened to everyone.</summary>
    public string? UsualPlace { get; init; }

    public string When => Date is null ? string.Empty : (Date.Date.DayNumber - Today.DayNumber) switch
    {
        0 => "Today",
        1 => "Tomorrow",
        > 1 and var days => $"In {days} days",
        _ => "Passed"
    };
}

/// <summary>Finds the pickup date the owner is working on, so every step opens on the same one.</summary>
public sealed class PickupRuns(StoreDbContext db, StoreCalendar calendar, OrderCustomers customers, PickupPlaces places)
{
    /// <param name="chosen">Null opens the next date with orders still to hand over.</param>
    public async Task<PickupRun> LoadAsync(DateOnly? chosen, PickupStep step, CancellationToken cancellationToken = default)
    {
        DateOnly today = calendar.Today;
        IQueryable<Order> paid = db.Orders.AsNoTracking().Where(o => o.PaymentStatus == PaymentStatuses.Paid);
        Dictionary<DateOnly, int> orders = (await Handover.DatesAsync(paid, cancellationToken)).CountBy(d => d).ToDictionary();
        Dictionary<DateOnly, int> open = (await Handover.DatesAsync(paid.Where(o => FulfillmentStatuses.Open.Contains(o.FulfillmentStatus)), cancellationToken))
            .CountBy(d => d).ToDictionary();
        IQueryable<Order> waiting = Waiting(db, today);
        Dictionary<DateOnly, int> unpaid = await waiting.GroupBy(o => o.PickupDate)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.Key, g => g.Count, cancellationToken);
        List<DateOnly> scheduled = await db.PickupDays.Select(d => d.Date).ToListAsync(cancellationToken);

        // Upcoming dates first, nearest first, then the ones that have passed, latest first.
        List<PickupRunDate> dates = scheduled.Concat(orders.Keys).Concat(unpaid.Keys).Concat(chosen is { } asked ? [asked] : [])
            .Distinct()
            .Select(d => new PickupRunDate(d, orders.GetValueOrDefault(d), open.GetValueOrDefault(d), unpaid.GetValueOrDefault(d)))
            .OrderBy(d => d.Date < today)
            .ThenBy(d => Math.Abs(d.Date.DayNumber - today.DayNumber))
            .ToList();
        PickupRunDate? current = chosen is { } date
            ? dates.First(d => d.Date == date)
            : dates.FirstOrDefault(d => d.Date >= today && d.Open > 0) ?? dates.FirstOrDefault();

        string toBake = string.Empty;
        if (current is { Orders: > 0 })
        {
            Dictionary<int, ProductType> types = await db.Products.AsNoTracking().ToDictionaryAsync(p => p.Id, p => p.Type, cancellationToken);
            List<Order> all = await paid.Include(o => o.Items).Where(o => o.PickupDate == current.Date).ToListAsync(cancellationToken);
            toBake = BakeCount.OfOrdered(all.SelectMany(o => o.Bakes), types);
        }

        string? usualPlace = null;
        List<RequestedPickup> requested = [];
        if (current is not null)
        {
            usualPlace = UsualPlace(await db.PickupDays.AsNoTracking().FirstOrDefaultAsync(d => d.Date == current.Date, cancellationToken));
            requested = await RequestedAsync(paid.Where(o => o.IsCustomOrder), current.Date, usualPlace, cancellationToken);
            requested.AddRange(await RequestedAsync(waiting, current.Date, usualPlace, cancellationToken));
        }

        return new PickupRun(current, step, toBake, dates, dates.Where(d => d.Date < today).Sum(d => d.Open), today)
        {
            Private = requested.Where(r => r.IsPrivate).ToList(),
            UnpaidBakes = requested.Where(r => r is { IsPrivate: false, IsPaid: false }).ToList(),
            UsualPlace = usualPlace
        };
    }

    /// <summary>Every pickup from one day up to another, with what is paid for: the lineup of each date, and each private pickup on its own.</summary>
    /// <param name="to">The day after the last one.</param>
    public async Task<List<CalendarPickup>> BetweenAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken = default)
    {
        List<Order> orders = await db.Orders.AsNoTracking().Include(o => o.Items)
            .Where(o => o.PaymentStatus == PaymentStatuses.Paid && o.PickupDate >= from && o.PickupDate < to)
            .OrderBy(o => o.Id)
            .ToListAsync(cancellationToken);
        Dictionary<DateOnly, PickupDay> days = await db.PickupDays.AsNoTracking()
            .Where(d => d.Date >= from && d.Date < to)
            .ToDictionaryAsync(d => d.Date, cancellationToken);
        string? usualWhere = await db.PickupDays.Where(d => d.Location != "").GroupBy(d => d.Location)
            .OrderByDescending(g => g.Count()).ThenByDescending(g => g.Max(d => d.Date))
            .Select(g => g.Key)
            .FirstOrDefaultAsync(cancellationToken);
        Dictionary<int, OrderCustomer> people = await customers.FindAsync(orders, cancellationToken);
        Dictionary<int, string> kinds = await RequestNames.OfAsync(db, orders, cancellationToken);
        Dictionary<int, PickupPlace> handovers = await places.FindAsync(orders, cancellationToken);
        string? Unusual(string? where) => string.IsNullOrWhiteSpace(where) || where == usualWhere ? null : where;

        ILookup<bool, Order> byPrivate = orders.ToLookup(o =>
            o.IsCustomOrder && IsPrivate(kinds[o.Id], handovers[o.Id], UsualPlace(days.GetValueOrDefault(o.PickupDate))));
        List<CalendarPickup> found = byPrivate[true].Select(o => new CalendarPickup(
            o.PickupDate, people[o.Id].Label, handovers[o.Id].Hours, Unusual(handovers[o.Id].Where), 1, o.Bakes.Sum(i => i.Quantity), OrderId: o.Id)).ToList();
        ILookup<DateOnly, Order> lineups = byPrivate[false].ToLookup(o => o.PickupDate);
        foreach (DateOnly date in days.Keys.Union(lineups.Select(g => g.Key)))
        {
            PickupDay? day = days.GetValueOrDefault(date);
            found.Add(new CalendarPickup(
                date, null, day?.PickupWindow, Unusual(day?.Location), Handover.Group(lineups[date]).Count,
                lineups[date].SelectMany(o => o.Bakes).Sum(i => i.Quantity), day?.Id, IsHidden: day is { IsPublished: false }));
        }

        return found.OrderBy(p => p.Date).ThenBy(p => p.Customer is not null).ThenBy(p => p.OrderId).ToList();
    }

    /// <summary>Requests the customer can still pay for. They aren't baked until then, but their date shouldn't be forgotten.</summary>
    public static IQueryable<Order> Waiting(StoreDbContext db, DateOnly today) => db.Orders.AsNoTracking().Where(o =>
        o.IsCustomOrder && o.PaymentStatus == PaymentStatuses.Pending && o.PickupDate >= today &&
        db.CustomRequests.Any(r => r.OrderId == o.Id && r.Status == CustomRequestStatuses.Quoted));

    private static string PlaceText(params string?[] parts) => string.Join(" · ", parts.Where(x => !string.IsNullOrWhiteSpace(x)));

    private static string PlaceText(PickupPlace handover) => PlaceText(handover.Hours, handover.Where);

    /// <summary>When and where everyone picks up on a date. Null for a date that was never opened to everyone.</summary>
    private static string? UsualPlace(PickupDay? day) => day is null ? null : PlaceText(day.PickupWindow, day.Location);

    /// <summary>Whether an order that began as a request is handed over on its own, rather than with everyone else's.</summary>
    private static bool IsPrivate(string kind, PickupPlace handover, string? usualPlace) =>
        kind == RequestNames.PrivatePickup || PlaceText(handover) != usualPlace;

    private async Task<List<RequestedPickup>> RequestedAsync(IQueryable<Order> orders, DateOnly date, string? usualPlace, CancellationToken cancellationToken)
    {
        List<Order> found = await orders.Where(o => o.PickupDate == date).OrderBy(o => o.Id).ToListAsync(cancellationToken);
        Dictionary<int, OrderCustomer> people = await customers.FindAsync(found, cancellationToken);
        Dictionary<int, string> kinds = await RequestNames.OfAsync(db, found, cancellationToken);
        Dictionary<int, PickupPlace> handovers = await places.FindAsync(found, cancellationToken);
        var list = new List<RequestedPickup>();
        foreach (Order order in found)
        {
            PickupPlace handover = handovers[order.Id];
            list.Add(new RequestedPickup(
                order.Id, order.CustomRequestId, people[order.Id].Label,
                PlaceText(handover), IsPrivate(kinds[order.Id], handover, usualPlace),
                order.PaymentStatus == PaymentStatuses.Paid, !FulfillmentStatuses.Open.Contains(order.FulfillmentStatus)));
        }

        return list;
    }
}
