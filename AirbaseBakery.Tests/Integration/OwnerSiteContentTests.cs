using AirbaseBakery.Tests.TestSupport;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.Tests;

[Category("Integration")]
[Category("Owner")]
public class OwnerSiteContentTests
{
    private const string Editor = "/Owner/SiteContent";

    [Test]
    public async Task OwnerPublishesSiteCopyAcrossThePublicPages()
    {
        using var factory = new StoreFactory();
        HttpClient client = await factory.CreateOwnerBrowserAsync();
        (await client.GetStringAsync("/About")).Should().Contain("Welcome to Airbase Bakery").And.Contain("Psalm 34:8");
        var copy = new Dictionary<string, string>
        {
            ["Copy.HomeAboutHeading"] = "About our kitchen",
            ["Copy.HomeAboutBody"] = "I bake every batch by hand.",
            ["Copy.AboutHeading"] = "Meet the baker",
            ["Copy.AboutIntro"] = "A little about my kitchen.",
            ["Copy.AboutBody"] = "My updated story.",
            ["Copy.AboutVerse"] = "Let all that you do be done in love.",
            ["Copy.AboutVerseReference"] = "1 Corinthians 16:14",
            ["Copy.FooterAbout"] = "A neighborhood bakery.",
            ["Copy.FooterVerse"] = string.Empty,
            ["Copy.FooterVerseReference"] = string.Empty,
            ["Copy.HeroHeading"] = "Custom hangar headline",
            ["Copy.DropAlertsHeading"] = "Get roll alerts",
            ["Copy.CatalogHeading"] = "Weekend bake menu"
        };

        (await client.PostFormAsync(Editor, copy, Editor + "?handler=Copy")).Location().Should().Be(Editor);

        (await client.GetStringAsync("/")).Should()
            .Contain("About our kitchen")
            .And.Contain("I bake every batch by hand.")
            .And.Contain("Custom hangar headline")
            .And.Contain("Get roll alerts");
        (await client.GetStringAsync("/About")).Should()
            .Contain("Meet the baker")
            .And.Contain("My updated story.")
            .And.Contain("1 Corinthians 16:14");
        (await client.GetStringAsync("/Catalog")).Should()
            .Contain("A neighborhood bakery.")
            .And.Contain("Weekend bake menu")
            .And.NotContain("Psalm 34:8", "the footer verse was cleared");
    }

    [Test]
    public async Task OwnerAddsEditsAndDeletesTestimonials()
    {
        using var factory = new StoreFactory();
        HttpClient client = await factory.CreateOwnerBrowserAsync();
        var quote = new Dictionary<string, string>
            { ["input.Quote"] = "Delicious <rolls>!", ["input.Attribution"] = "Sam", };

        (await client.PostFormAsync(Editor, quote, Editor + "?handler=Testimonial")).Location()
            .Should()
            .Contain("#testimonials");
        (await client.GetStringAsync("/")).Should().Contain("Delicious &lt;rolls&gt;!", "quotes are HTML-encoded").And.Contain("Sam");

        int id = await factory.QueryDbAsync(db => db.Testimonials.Select(t => t.Id).SingleAsync());
        quote["input.Quote"] = "Even better warm.";
        await client.PostFormAsync(Editor, quote, Editor + $"?handler=Testimonial&id={id}");
        (await client.GetStringAsync("/")).Should().Contain("Even better warm.").And.NotContain("Delicious");

        await client.PostEmptyFormAsync(Editor, Editor + $"?handler=DeleteTestimonial&id={id}");
        (await client.GetStringAsync("/")).Should().NotContain("What customers say");
    }
}
