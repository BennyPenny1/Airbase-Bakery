using System.ComponentModel.DataAnnotations;

namespace AirbaseBakery.Core.Models;

/// <summary>
/// How far the owner moved a season from its usual dates. Kept in days, so it works every year and follows a holiday that moves.
/// </summary>
public class SeasonShift
{
    /// <summary>One of the <see cref="Seasons"/>.</summary>
    [Key]
    [MaxLength(40)]
    public string SeasonKey { get; set; } = string.Empty;

    /// <summary>Days later that it starts. Less than zero is earlier.</summary>
    public int StartDays { get; set; }

    /// <summary>Days later that it ends. Less than zero is earlier.</summary>
    public int EndDays { get; set; }
}

/// <summary>When each season runs, with the owner's changes.</summary>
public sealed class SeasonCalendar(IEnumerable<SeasonShift> shifts)
{
    /// <summary>The most days a season can move, so it can't become another year's.</summary>
    public const int MaxShift = 120;

    private readonly Dictionary<string, SeasonShift> shifts = shifts.ToDictionary(s => s.SeasonKey);

    /// <summary>The dates before the owner changes any.</summary>
    public static SeasonCalendar Usual { get; } = new([]);

    /// <summary>The run on now, or else the next one.</summary>
    public SeasonDates CurrentOrNext(Season season, DateOnly today) => Find(season, today).Dates;

    /// <summary>What that same run would be without the owner's change.</summary>
    public SeasonDates UsualFor(Season season, DateOnly today) => Find(season, today).Usual;

    /// <summary>The season on a date. In a year when two changed ones meet, the one that started last.</summary>
    public Season? On(DateOnly date) =>
        Seasons.All.Where(s => CurrentOrNext(s, date).Contains(date)).MaxBy(s => CurrentOrNext(s, date).Start);

    /// <summary>Another season on some of these dates.</summary>
    public Season? InTheWay(Season season, SeasonDates dates) =>
        Seasons.All.FirstOrDefault(other => other != season && CurrentOrNext(other, dates.Start).Start <= dates.End);

    /// <summary>Whether <paramref name="date"/> falls in one of the bake's seasons; always true for a year-round bake.</summary>
    public bool Includes(Product bake, DateOnly date) =>
        !bake.IsSeasonal || On(date) is { } season && bake.SeasonKeys.Contains(season.Key);

    /// <summary>The season the bake is labelled with on <paramref name="date"/>; null all year round or out of season.</summary>
    public Season? LabelFor(Product bake, DateOnly date) => bake.IsSeasonal && Includes(bake, date) ? On(date) : null;

    private (SeasonDates Dates, SeasonDates Usual) Find(Season season, DateOnly today)
    {
        SeasonShift? shift = shifts.GetValueOrDefault(season.Key);
        // Last year's run may still be going, such as New Year's on January 1.
        return Enumerable.Range(today.Year - 2, 5)
            .Select(season.DatesFrom)
            .Select(usual => (Dates: new SeasonDates(usual.Start.AddDays(shift?.StartDays ?? 0), usual.End.AddDays(shift?.EndDays ?? 0)), Usual: usual))
            .First(run => run.Dates.End >= today);
    }
}
