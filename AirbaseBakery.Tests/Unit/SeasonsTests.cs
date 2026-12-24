using AirbaseBakery.Core.Models;

namespace AirbaseBakery.Tests;

[Category("Unit")]
public class SeasonsTests
{
    [Test]
    public void SeasonsNeverOverlap()
    {
        List<(string Key, SeasonDates Dates)> runs = Enumerable.Range(2020, 200)
            .SelectMany(year => Seasons.All.Select(season => (season.Key, Dates: season.DatesFrom(year))))
            .OrderBy(run => run.Dates.Start)
            .ToList();

        runs.Should().OnlyContain(run => run.Dates.Start <= run.Dates.End);
        runs.Zip(runs.Skip(1)).Should().OnlyContain(pair => pair.First.Dates.End < pair.Second.Dates.Start);
        Seasons.All.Select(season => season.Key).Should().OnlyHaveUniqueItems();
    }

    [TestCase("new-years", 2026, "2026-12-27", "2027-01-02")]
    [TestCase("easter", 2026, "2026-03-22", "2026-04-06")]
    [TestCase("easter", 2027, "2027-03-18", "2027-03-29", Description = "Starts late so it doesn't overlap St. Patrick's Day")]
    [TestCase("mothers-day", 2026, "2026-04-30", "2026-05-10")]
    [TestCase("memorial-day", 2026, "2026-05-18", "2026-05-25")]
    [TestCase("labor-day", 2026, "2026-08-31", "2026-09-07")]
    [TestCase("thanksgiving", 2026, "2026-11-12", "2026-11-26")]
    [TestCase("christmas", 2026, "2026-11-27", "2026-12-26")]
    public void DatesFollowTheHoliday(string key, int year, string start, string end) =>
        Seasons.Find(key)!.DatesFrom(year).Should().Be(new SeasonDates(DateOnly.Parse(start), DateOnly.Parse(end)));

    [TestCase("2026-12-26", "christmas")]
    [TestCase("2026-12-27", "new-years")]
    [TestCase("2027-01-02", "new-years")]
    [TestCase("2027-01-03", null)]
    public void FindsTheSeasonOnADate(string date, string? key) =>
        (Seasons.On(DateOnly.Parse(date))?.Key).Should().Be(key);

    [Test]
    public void CurrentOrNextRollsOverOnceASeasonEnds()
    {
        Season newYears = Seasons.Find("new-years")!;

        newYears.CurrentOrNext(new DateOnly(2027, 1, 2)).Start.Should().Be(new DateOnly(2026, 12, 27));
        newYears.CurrentOrNext(new DateOnly(2027, 1, 3)).Start.Should().Be(new DateOnly(2027, 12, 27));
    }

    [Test]
    public void ASeasonalBakeIsOnlyActiveInItsSeasons()
    {
        var bake = new Product { IsAvailable = true, SeasonKeys = ["halloween", "christmas"], };

        bake.IsActiveInCatalog(new DateOnly(2027, 10, 31)).Should().BeTrue();
        bake.IsActiveInCatalog(new DateOnly(2027, 12, 1)).Should().BeTrue();
        bake.IsActiveInCatalog(new DateOnly(2027, 11, 1)).Should().BeFalse();
        new Product { IsAvailable = true, }.IsActiveInCatalog(new DateOnly(2027, 11, 1)).Should().BeTrue();
    }
}
