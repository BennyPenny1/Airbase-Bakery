using System.Xml.Linq;
using AirbaseBakery.Core.Models;
using AirbaseBakery.UI.Infrastructure;

namespace AirbaseBakery.Tests;

[Category("Unit")]
public class SeasonEffectsTests
{
    [Test]
    public void EverySeasonHasAMovementAndABorder()
    {
        SeasonEffects.Keys.Should().BeEquivalentTo(Seasons.All.Select(season => season.Key));

        string root = Directory.GetParent(TestContext.CurrentContext.TestDirectory)!.FullName;
        while (!Directory.Exists(Path.Combine(root, "AirbaseBakery.UI", "wwwroot")) && Directory.GetParent(root) is { } parent)
        {
            root = parent.FullName;
        }

        string web = Path.Combine(root, "AirbaseBakery.UI", "wwwroot");
        if (!Directory.Exists(web))
        {
            Assert.Ignore("Needs the source folder.");
        }

        string script = File.ReadAllText(Path.Combine(web, "js", "season-scene.js"));
        foreach (string key in SeasonEffects.Keys)
        {
            script.Should().Contain($" {SeasonEffects.Find(key)!.Motion}({{", "season-scene.js draws each motion");
            XElement art = XElement.Load(Path.Combine(web, "img", "seasons", key + ".svg"));
            art.Descendants().Should().Contain(e => (string?)e.Attribute("id") == "border");
        }
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("not-a-season")]
    public void UnknownSeasonHasNoEffect(string? key) => SeasonEffects.Find(key).Should().BeNull();
}
