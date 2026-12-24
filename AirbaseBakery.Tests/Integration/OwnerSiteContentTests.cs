using System.Net;
using System.Net.Http.Json;
using AirbaseBakery.Core.Models;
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
    public async Task OwnerEditsStampsInTheForm()
    {
        using var factory = new StoreFactory();
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        (await owner.GetStringAsync(Editor)).Should()
            .Contain("Step 1 stamp word")
            .And.Contain("placeholder=\"Choose your date\"", "the example text is the built-in text");
        Dictionary<string, string> copy = RequiredCopy();
        copy["Copy.Step1StampWord"] = " Plan ";
        copy["Copy.Step1StampTop"] = "Pick a day";

        (await owner.PostFormAsync(Editor, copy, Editor + "?handler=Copy")).Location().Should().Be(Editor);

        (await factory.CreateBrowser().GetStringAsync("/")).Should()
            .Contain("<span class=\"m-stamp__word\">Plan</span>")
            .And.Contain("<tspan>Pick a day</tspan>")
            .And.Contain("<tspan>choose your rolls</tspan>", "a blank saying shows the built-in one");
    }

    [Test]
    public async Task OwnerEditsAStampOnThePage()
    {
        using var factory = new StoreFactory();
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        (await owner.GetStringAsync("/")).Should().Contain("data-inline-field=\"Step1StampWord\"");
        (await factory.CreateBrowser().GetStringAsync("/")).Should().NotContain("data-inline-field");

        HttpResponseMessage saved = await SaveInlineAsync(owner, new() { ["Step1StampWord"] = "Plan", ["Step1StampTop"] = "" });

        saved.StatusCode.Should().Be(HttpStatusCode.OK);
        (await saved.Content.ReadAsStringAsync()).Should().Contain("Plan").And.Contain("Choose your date");
        (await factory.CreateBrowser().GetStringAsync("/")).Should().Contain("<span class=\"m-stamp__word\">Plan</span>");
    }

    [TestCase("Step1StampWord", "Far too long for a stamp")]
    [TestCase("AboutHeading", " ")]
    [TestCase("HeroPhotoPath", "photo.png")]
    [TestCase("Id", "2")]
    public async Task InlineEditSavesNothingWhenOneFieldIsRejected(string field, string value)
    {
        using var factory = new StoreFactory();
        HttpClient owner = await factory.CreateOwnerBrowserAsync();

        HttpResponseMessage response = await SaveInlineAsync(owner, new() { ["HeroHeading"] = "Changed", [field] = value });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await factory.CreateBrowser().GetStringAsync("/")).Should().NotContain("Changed");
    }

    [Test]
    public void EveryTextPropertyIsEditable()
    {
        IEnumerable<string> text = typeof(SiteCopy).GetProperties()
            .Where(p => p.PropertyType == typeof(string) && !p.Name.EndsWith("PhotoPath"))
            .Select(p => p.Name);

        SiteCopyField.All.Keys.Should().BeEquivalentTo(text);
        SiteCopyField.All.Values.Should().OnlyContain(f => f.Validate(f.DefaultText ?? "Text") == null);
        SiteCopyField.All.Values.Select(f => f.Label).Should().OnlyHaveUniqueItems();
    }

    private static Dictionary<string, string> RequiredCopy() => new()
    {
        ["Copy.HomeAboutHeading"] = "About",
        ["Copy.HomeAboutBody"] = "Body",
        ["Copy.AboutHeading"] = "Heading",
        ["Copy.AboutIntro"] = "Intro",
        ["Copy.AboutBody"] = "Story",
        ["Copy.FooterAbout"] = "Footer"
    };

    private static async Task<HttpResponseMessage> SaveInlineAsync(HttpClient client, Dictionary<string, string> fields)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/owner/inline-content");
        request.Headers.Add("RequestVerificationToken", await client.TokenAsync(Editor));
        request.Content = JsonContent.Create(new { fields });
        return await client.SendAsync(request);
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
