using System.Globalization;
using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.Core.Services;

/// <summary>Reminds customers of a pickup at the times they chose. Guests get the usual one, the evening before.</summary>
public sealed class PickupReminders(StoreDbContext db, StoreCalendar calendar, OrderNotifications notifications, TimeProvider clock)
{
    public async Task<PickupReminderChoice> ChoiceAsync(string userId, CancellationToken cancellationToken = default) =>
        await db.PickupReminderChoices.AsNoTracking().FirstOrDefaultAsync(c => c.UserId == userId, cancellationToken)
        ?? new PickupReminderChoice { UserId = userId };

    public async Task SaveAsync(PickupReminderChoice choice, CancellationToken cancellationToken = default)
    {
        PickupReminderChoice? saved = await db.PickupReminderChoices.FirstOrDefaultAsync(c => c.UserId == choice.UserId, cancellationToken);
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

    /// <summary>"6 PM"</summary>
    public static string Hour(int hour) => new TimeOnly(hour, 0).ToString("h tt", CultureInfo.GetCultureInfo("en-US"));

    /// <summary>"the day before at 6 PM and that morning at 7 AM", or null when they're all off.</summary>
    public static string? Describe(PickupReminderChoice choice)
    {
        string[] times = new[]
        {
            choice.TwoDaysBeforeHour is { } two ? $"2 days before at {Hour(two)}" : null,
            choice.DayBeforeHour is { } one ? $"the day before at {Hour(one)}" : null,
            choice.SameDayHour is { } same ? $"that morning at {Hour(same)}" : null
        }.OfType<string>().ToArray();
        return times.Length switch
        {
            0 => null,
            1 => times[0],
            _ => $"{string.Join(", ", times[..^1])} and {times[^1]}"
        };
    }

    /// <summary>Sends every reminder whose time has come today. One that failed is tried again until midnight.</summary>
    public async Task SendDueAsync(string? origin, CancellationToken cancellationToken = default)
    {
        DateTime now = calendar.Local(clock.GetUtcNow()).DateTime;
        DateOnly today = DateOnly.FromDateTime(now), last = today.AddDays(PickupReminderChoice.MostDaysBefore);
        List<Order> orders = await db.Orders.AsNoTracking()
            .Where(o => o.PaymentStatus == PaymentStatuses.Paid && o.PickupDate >= today && o.PickupDate <= last &&
                        FulfillmentStatuses.Open.Contains(o.FulfillmentStatus))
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
        HashSet<(int, DateOnly, int)> sent = (await db.SentReminders.AsNoTracking()
                .Where(s => s.PickupDate >= today && s.PickupDate <= last)
                .ToListAsync(cancellationToken))
            .Select(s => (s.OrderId, s.PickupDate, s.DaysBefore)).ToHashSet();
        var usual = new PickupReminderChoice();
        foreach (List<Order> together in Handover.Group(orders)) // one reminder for all they pick up
        {
            Order order = together[0];
            int daysBefore = order.PickupDate.DayNumber - today.DayNumber;
            if (choices.GetValueOrDefault(order.CustomerId, usual).HourFor(daysBefore) is not { } hour ||
                together.Any(o => sent.Contains((o.Id, o.PickupDate, daysBefore))))
            {
                continue;
            }

            // Someone who orders after that hour has only just had their confirmation.
            DateTime due = today.ToDateTime(new TimeOnly(hour, 0));
            if (now < due || calendar.Local(order.SoldAt).DateTime >= due)
            {
                continue;
            }

            if (await notifications.SendPickupReminderAsync(order.Id, daysBefore, origin, cancellationToken))
            {
                // For each order, so the others don't get it again if this one is refunded.
                db.SentReminders.AddRange(together.Select(o =>
                    new SentReminder { OrderId = o.Id, PickupDate = o.PickupDate, DaysBefore = daysBefore, SentAt = clock.GetUtcNow() }));
                await db.SaveChangesAsync(cancellationToken);
            }
        }
    }
}
