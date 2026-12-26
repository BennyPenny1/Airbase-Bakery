namespace AirbaseBakery.Core.Models;

/// <summary>One run of a season, first and last day included.</summary>
public readonly record struct SeasonDates(DateOnly Start, DateOnly End)
{
    public bool Contains(DateOnly date) => date >= Start && date <= End;
}

/// <summary>A holiday season: when it runs, what the banner says, and which effect the storefront shows.</summary>
/// <param name="Key">Saved with bakes and settings, and names the visual effect. Don't change it once in use.</param>
/// <param name="Name">What the owner sees.</param>
/// <param name="Greeting">What the banner says.</param>
/// <param name="DatesFrom">The run that starts in the given year.</param>
public sealed record Season(
    string Key,
    string Name,
    string Greeting,
    Func<int, SeasonDates> DatesFrom)
{
    /// <summary>The subject of its message, until the owner writes another.</summary>
    public string Subject { get; init; } = $"{Greeting} from Airbase Bakery";

    /// <summary>What its message says, until the owner writes something else. The code and the button go under it.</summary>
    public string Message { get; init; } = "I hope your days are full of family, good company and something warm from the oven.\n\nWarmly,\nCarmen";

    /// <summary>The run on now, or else the next one.</summary>
    public SeasonDates CurrentOrNext(DateOnly today) =>
        // Last year's run may still be going, such as New Year's on January 1.
        Enumerable.Range(today.Year - 1, 3).Select(DatesFrom).First(dates => dates.End >= today);
}

/// <summary>
/// The only place seasons are declared. To change one, edit its line; to add or remove one, add or remove a line,
/// and its effect in the UI project's SeasonEffects.
/// Seasons must not overlap, which the tests check.
/// </summary>
public static class Seasons
{
    public static IReadOnlyList<Season> All { get; } =
    [
        new("new-years", "New Year's", "Happy New Year",
            year => new(new(year, 12, 27), new(year + 1, 1, 2))),
        new("valentines", "Valentine's Day", "Happy Valentine's Day",
            year => new(new(year, 2, 1), new(year, 2, 14))),
        new("st-patricks", "St. Patrick's Day", "Happy St. Patrick's Day",
            year => new(new(year, 3, 10), new(year, 3, 17))),
        new("easter", "Easter", "Happy Easter",
            year => new(Later(Easter(year).AddDays(-14), new(year, 3, 18)), Easter(year).AddDays(1))),
        new("mothers-day", "Mother's Day", "Happy Mother's Day",
            year => new(Nth(2, DayOfWeek.Sunday, year, 5).AddDays(-10), Nth(2, DayOfWeek.Sunday, year, 5))),
        new("memorial-day", "Memorial Day", "Remembering those who gave their lives in service",
            year => new(Last(DayOfWeek.Monday, year, 5).AddDays(-7), Last(DayOfWeek.Monday, year, 5)))
        {
            Subject = "Remembering this Memorial Day",
            Message = "This Memorial Day, we remember the men and women who gave their lives in service, and the families who miss them.\n\nWarmly,\nCarmen"
        },
        new("independence-day", "Fourth of July", "Happy Fourth of July",
            year => new(new(year, 6, 25), new(year, 7, 4))),
        new("labor-day", "Labor Day", "Happy Labor Day",
            year => new(Nth(1, DayOfWeek.Monday, year, 9).AddDays(-7), Nth(1, DayOfWeek.Monday, year, 9))),
        new("halloween", "Halloween", "Happy Halloween",
            year => new(new(year, 10, 1), new(year, 10, 31))),
        new("veterans-day", "Veterans Day", "Thank you, veterans",
            year => new(new(year, 11, 4), new(year, 11, 11)))
        {
            Subject = "Thank you, veterans, from Airbase Bakery",
            Message = "Thank you to everyone who has served, and to the families who served beside you.\n\nWarmly,\nCarmen"
        },
        new("thanksgiving", "Thanksgiving", "Happy Thanksgiving",
            year => new(new(year, 11, 12), Nth(4, DayOfWeek.Thursday, year, 11))),
        new("christmas", "Christmas", "Merry Christmas",
            year => new(Nth(4, DayOfWeek.Thursday, year, 11).AddDays(1), new(year, 12, 26)))
    ];

    public static Season? Find(string? key) => All.FirstOrDefault(season => season.Key == key);

    public static Season? On(DateOnly date) => All.FirstOrDefault(season => season.CurrentOrNext(date).Contains(date));

    private static DateOnly Later(DateOnly a, DateOnly b) => a > b ? a : b;

    private static DateOnly Nth(int n, DayOfWeek day, int year, int month)
    {
        var first = new DateOnly(year, month, 1);
        return first.AddDays((day - first.DayOfWeek + 7) % 7 + 7 * (n - 1));
    }

    private static DateOnly Last(DayOfWeek day, int year, int month)
    {
        DateOnly last = new DateOnly(year, month, 1).AddMonths(1).AddDays(-1);
        return last.AddDays(-((last.DayOfWeek - day + 7) % 7));
    }

    /// <summary>Easter Sunday in the Gregorian calendar (the "anonymous" algorithm).</summary>
    private static DateOnly Easter(int year)
    {
        int a = year % 19, b = year / 100, c = year % 100;
        int d = (19 * a + b - b / 4 - (b - (b + 8) / 25 + 1) / 3 + 15) % 30;
        int e = (32 + 2 * (b % 4) + 2 * (c / 4) - d - c % 4) % 7;
        int f = d + e - 7 * ((a + 11 * d + 22 * e) / 451) + 114;
        return new DateOnly(year, f / 31, f % 31 + 1);
    }
}
