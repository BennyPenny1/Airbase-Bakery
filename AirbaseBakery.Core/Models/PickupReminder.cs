using System.ComponentModel.DataAnnotations;

namespace AirbaseBakery.Core.Models;

/// <summary>When one reminder goes out, counted from the pickup.</summary>
/// <param name="DaysBefore">0 is the pickup day itself.</param>
/// <param name="Minutes">On the pickup day, how long before pickup starts. On an earlier day, the time as minutes after midnight.</param>
public readonly record struct ReminderTime(int DaysBefore, int Minutes)
{
    public const int MostDaysBefore = 5;
    public static readonly ReminderTime Usual = new(1, 18 * 60);

    /// <summary>The first and last time to choose on an earlier day.</summary>
    public static readonly TimeOnly Earliest = new(5, 0), Latest = new(22, 0);

    /// <summary>The fewest and most minutes before pickup starts, on the day itself.</summary>
    public const int Shortest = 10, Longest = 6 * 60;

    /// <summary>What it says when someone chooses a time outside those.</summary>
    public static readonly string WrongTime = $"Choose between {Shortest} minutes and {Longest / 60} hours before pickup.";

    public bool IsValid => DaysBefore == 0
        ? Minutes is >= Shortest and <= Longest
        : DaysBefore is > 0 and <= MostDaysBefore && Minutes >= Earliest.Hour * 60 && Minutes <= Latest.Hour * 60;

    /// <summary>When it is due on its day, by the clock at the bakery.</summary>
    public TimeOnly DueAt(TimeOnly pickupStart) =>
        DaysBefore > 0 ? new TimeOnly(Minutes / 60, Minutes % 60) : pickupStart.ToTimeSpan() > TimeSpan.FromMinutes(Minutes) ? pickupStart.AddMinutes(-Minutes) : TimeOnly.MinValue;
}

/// <summary>
/// When one customer's pickup reminders go out, and how things reach them. Nobody has a row until they change something.
/// </summary>
public class PickupReminderChoice
{
    public const int Most = 3;

    [Key]
    [MaxLength(450)]
    public string UserId { get; set; } = string.Empty;

    public List<ReminderTime> Times { get; set; } = [ReminderTime.Usual];

    /// <summary>When the times last changed. One that had already passed by then doesn't go out late.</summary>
    public DateTimeOffset? TimesChangedAt { get; set; }

    /// <summary>Whether they come by email, on the customer's phones, or both.</summary>
    public bool ByEmail { get; set; } = true;
    public bool ByPhone { get; set; } = true;

    /// <summary>Whether a phone they add starts with news and offers on. By email that is <see cref="PickupSubscriber.IsSubscribed"/>.</summary>
    public bool NewsByPhone { get; set; } = true;

    /// <summary>
    /// What they chose for news and offers by email before they confirmed their address. It counts once they do. Null when
    /// nothing is waiting.
    /// </summary>
    public bool? NewsOnceConfirmed { get; set; }

    /// <summary>The times that count: none when both email and phone are off.</summary>
    public IReadOnlyList<ReminderTime> Active => ByEmail || ByPhone ? Times : [];

    public bool IsValid => Times.Count <= Most && Times.All(t => t.IsValid);
}

/// <summary>A reminder that went out, so it can't go twice. It has the date, so an order that moves gets a new one.</summary>
public class SentReminder
{
    public int Id { get; set; }
    public int OrderId { get; set; }
    public DateOnly PickupDate { get; set; }
    public int DaysBefore { get; set; }

    /// <summary>Which one that day (<see cref="ReminderTime.Minutes"/>). Null on old ones, when there was only one a day.</summary>
    public int? Minutes { get; set; }

    public DateTimeOffset SentAt { get; set; }
}
