using System.Xml.Linq;
using AirbaseBakery.UI.Infrastructure;

namespace AirbaseBakery.Tests;

[Category("Unit")]
public class SeasonEffectsTests
{
    [Test]
    public void EverySeasonHasADrawableEffect()
    {
        SeasonEffects.Keys.Should().BeEquivalentTo(
            "new-years", "valentines", "st-patricks", "easter", "mothers-day", "memorial-day", "independence-day",
            "labor-day", "halloween", "veterans-day", "thanksgiving", "christmas");
        foreach (string shape in SeasonEffects.Keys.SelectMany(key => SeasonEffects.Find(key)!.Shapes))
        {
            FluentActions.Invoking(() => XElement.Parse($"<svg>{shape}</svg>")).Should().NotThrow();
        }
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("not-a-season")]
    public void UnknownSeasonHasNoEffect(string? key) => SeasonEffects.Find(key).Should().BeNull();
}
