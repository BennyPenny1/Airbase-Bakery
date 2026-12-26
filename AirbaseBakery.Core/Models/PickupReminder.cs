using System.ComponentModel.DataAnnotations;

namespace AirbaseBakery.Core.Models;

/// <summary>The hour each pickup reminder goes out for one customer. Null is off; nobody has a row until they change something.</summary>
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

    public int? HourFor(int daysBefore) => daysBefore switch
    {
        0 => SameDayHour,
        1 => DayBeforeHour,
        2 => TwoDaysBeforeHour,
        _ => null
    };

    /// <summary>The hours to choose from. On the day itself it has to come before the pickup.</summary>
    public static IEnumerable<int> Hours(int daysBefore) => daysBefore == 0 ? Enumerable.Range(5, 5) : Enumerable.Range(7, 15);

    public bool IsValid => Enumerable.Range(0, MostDaysBefore + 1).All(days => HourFor(days) is not { } hour || Hours(days).Contains(hour));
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
