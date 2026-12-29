using System.ComponentModel.DataAnnotations;

namespace AirbaseBakery.Core.Models;

/// <summary>
/// The hour each pickup reminder goes out for one customer, and how things reach them. A null hour is off; nobody has a row
/// until they change something.
/// </summary>
public class PickupReminderChoice
{
    public const int UsualHour = 18;
    public const int MostDaysBefore = 2;

    [Key]
    [MaxLength(450)]
    public string UserId { get; set; } = string.Empty;

    public int? SameDayHour { get; set; }
    public int? DayBeforeHour { get; set; } = UsualHour;
    public int? TwoDaysBeforeHour { get; set; }

    /// <summary>Whether they come by email, on the customer's phones, or both.</summary>
    public bool ByEmail { get; set; } = true;
    public bool ByPhone { get; set; } = true;

    /// <summary>Whether a phone they add starts with news and offers on. By email that is <see cref="PickupSubscriber.IsSubscribed"/>.</summary>
    public bool NewsByPhone { get; set; } = true;

    public int? HourFor(int daysBefore) => !ByEmail && !ByPhone ? null : daysBefore switch
    {
        0 => SameDayHour,
        1 => DayBeforeHour,
        2 => TwoDaysBeforeHour,
        _ => null
    };

    /// <summary>The hours to choose from. On the day itself it has to come before the pickup.</summary>
    public static IEnumerable<int> Hours(int daysBefore) => daysBefore == 0 ? Enumerable.Range(5, 4) : Enumerable.Range(7, 15);

    public bool IsValid => Enumerable.Range(0, MostDaysBefore + 1).All(days => (days switch { 0 => SameDayHour, 1 => DayBeforeHour, _ => TwoDaysBeforeHour }) is not { } hour || Hours(days).Contains(hour));
}

/// <summary>A reminder that went out, so it can't go twice. It has the date, so an order that moves gets a new one.</summary>
public class SentReminder
{
    public int Id { get; set; }
    public int OrderId { get; set; }
    public DateOnly PickupDate { get; set; }
    public int DaysBefore { get; set; }
    public DateTimeOffset SentAt { get; set; }
}
