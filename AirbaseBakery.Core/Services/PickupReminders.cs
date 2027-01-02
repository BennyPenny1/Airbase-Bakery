using System.Globalization;
using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.Core.Services;

/// <summary>Reminds customers of a pickup at the times they chose. Guests get the usual one, the evening before.</summary>
public sealed class PickupReminders(StoreDbContext db, StoreCalendar calendar, PickupPlaces places, OrderNotifications notifications, TimeProvider clock)
{
    private static readonly TimeOnly UnknownStart = new(8, 0);

    public async Task<PickupReminderChoice> ChoiceAsync(string userId, CancellationToken cancellationToken = default) =>
        await db.PickupReminderChoices.AsNoTracking().FirstOrDefaultAsync(c => c.UserId == userId, cancellationToken)
        ?? new PickupReminderChoice { UserId = userId };

    public async Task SaveAsync(PickupReminderChoice choice, CancellationToken cancellationToken = default)
    {
        PickupReminderChoice? saved = await db.PickupReminderChoices.FirstOrDefaultAsync(c => c.UserId == choice.UserId, cancellationToken);
        PickupReminderChoice before = saved ?? new PickupReminderChoice();
        choice.TimesChangedAt = before.Times.SequenceEqual(choice.Times) ? before.TimesChangedAt : clock.GetUtcNow();
        choice.NewsOnceConfirmed = before.NewsOnceConfirmed; // PickupBroadcastService looks after this one
        if (saved is null)
        {
            db.PickupReminderChoices.Add(choice);
        }
        else
        {
            db.Entry(saved).CurrentValues.SetValues(choice);
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>"6 PM" or "6:30 PM"</summary>
    private static string Time(int minutes) => new TimeOnly(minutes / 60, minutes % 60).ToString(minutes % 60 == 0 ? "h tt" : "h:mm tt", CultureInfo.GetCultureInfo("en-US"));

    /// <summary>"30 minutes before", "1 hour 30 minutes before"</summary>
    private static string Before(int minutes) =>
        string.Join(" ", new[] { (minutes / 60, "hour"), (minutes % 60, "minute") }.Where(p => p.Item1 > 0).Select(p => $"{p.Item1} {p.Item2}{(p.Item1 == 1 ? string.Empty : "s")}")) + " before";

    /// <summary>"2 days before"</summary>
    public static string Day(int daysBefore) => daysBefore switch { 0 => "Pickup day", 1 => "The day before", _ => $"{daysBefore} days before" };

    /// <summary>"the day before at 6 PM and 1 hour before pickup", or null when there are none.</summary>
    public static string? Describe(PickupReminderChoice choice)
    {
        string[] times = InOrder(choice.Active)
            .Select(t => t.DaysBefore == 0 ? $"{Before(t.Minutes)} pickup" : $"{Day(t.DaysBefore).ToLowerInvariant()} at {Time(t.Minutes)}").ToArray();
        return times.Length switch
        {
            0 => null,
            1 => times[0],
            _ => $"{string.Join(", ", times[..^1])} and {times[^1]}"
        };
    }

    /// <summary>The first to go out comes first.</summary>
    public static IEnumerable<ReminderTime> InOrder(IEnumerable<ReminderTime> times) =>
        times.OrderByDescending(t => t.DaysBefore).ThenBy(t => t.DaysBefore == 0 ? -t.Minutes : t.Minutes);

    /// <summary>
    /// Sends every reminder whose time has come today. One that failed is tried again until midnight, or on the pickup day
    /// until pickup starts.
    /// </summary>
    public async Task SendDueAsync(string? origin, CancellationToken cancellationToken = default)
    {
        DateTime now = calendar.Local(clock.GetUtcNow()).DateTime;
        DateOnly today = DateOnly.FromDateTime(now), last = today.AddDays(ReminderTime.MostDaysBefore);
        List<Order> orders = await db.Orders.AsNoTracking()
            .ToHandOver().Where(o => o.PickupDate >= today && o.PickupDate <= last)
            .OrderBy(o => o.Id)
            .ToListAsync(cancellationToken);
        if (orders.Count == 0)
        {
            return;
        }

        List<string> customers = orders.Select(o => o.CustomerId).Distinct().ToList();
        Dictionary<string, PickupReminderChoice> choices = await db.PickupReminderChoices.AsNoTracking()
            .Where(c => customers.Contains(c.UserId))
            .ToDictionaryAsync(c => c.UserId, cancellationToken);
        HashSet<(int, DateOnly, int, int?)> sent = (await db.SentReminders.AsNoTracking()
                .Where(s => s.PickupDate >= today && s.PickupDate <= last)
                .ToListAsync(cancellationToken))
            .Select(s => (s.OrderId, s.PickupDate, s.DaysBefore, s.Minutes)).ToHashSet();
        var usual = new PickupReminderChoice();
        foreach (List<Order> together in Handover.Group(orders)) // one reminder for all they pick up
        {
            Order order = together[0];
            int daysBefore = order.PickupDate.DayNumber - today.DayNumber;
            PickupReminderChoice choice = choices.GetValueOrDefault(order.CustomerId, usual);
            List<ReminderTime> todays = choice.Active.Where(t => t.DaysBefore == daysBefore).ToList();
            if (todays.Count == 0)
            {
                continue;
            }

            // Hours written some other way can't be read. The morning is early enough for almost any pickup.
            TimeOnly start = daysBefore > 0 ? default : (PickupPlace.ReadHours((await places.FindAsync(order, cancellationToken)).Hours)?.Start ?? UnknownStart);
            if (daysBefore == 0 && now >= today.ToDateTime(start))
            {
                continue;
            }

            // Someone who orders after that time has only just had their confirmation, and a time chosen too late waits for the next pickup.
            DateTime since = calendar.Local(order.SoldAt).DateTime;
            if (choice.TimesChangedAt is { } changed && calendar.Local(changed).DateTime is var chosen && chosen > since)
            {
                since = chosen;
            }

            List<ReminderTime> due = todays.Where(t =>
                today.ToDateTime(t.DueAt(start)) is var at && now >= at && since < at &&
                !together.Any(o => sent.Contains((o.Id, o.PickupDate, daysBefore, t.Minutes)) || sent.Contains((o.Id, o.PickupDate, daysBefore, null)))).ToList();
            if (due.Count == 0)
            {
                continue;
            }

            // After a break in service several can be due at once. One message is enough.
            if (await notifications.SendPickupReminderAsync(order.Id, due.MaxBy(t => t.DueAt(start)), origin, choice, cancellationToken))
            {
                // For each order, so the others don't get it again if this one is refunded.
                db.SentReminders.AddRange(together.SelectMany(o => due.Select(t =>
                    new SentReminder { OrderId = o.Id, PickupDate = o.PickupDate, DaysBefore = daysBefore, Minutes = t.Minutes, SentAt = clock.GetUtcNow() })));
                await db.SaveChangesAsync(cancellationToken);
            }
        }
    }
}
