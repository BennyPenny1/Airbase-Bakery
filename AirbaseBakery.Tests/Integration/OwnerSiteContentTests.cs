using System.Net;
using System.Net.Http.Json;
using AirbaseBakery.Core.Email;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Services;
using AirbaseBakery.Tests.TestSupport;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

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
        (await factory.CreateBrowser().GetStringAsync("/About")).Should().Contain("Welcome to Airbase Bakery").And.Contain("Psalm 34:8");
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

        (await factory.CreateBrowser().GetStringAsync("/")).Should()
            .Contain("About our kitchen")
            .And.Contain("I bake every batch by hand.")
            .And.Contain("Custom hangar headline")
            .And.Contain("Get roll alerts");
        (await factory.CreateBrowser().GetStringAsync("/About")).Should()
            .Contain("Meet the baker")
            .And.Contain("My updated story.")
            .And.Contain("1 Corinthians 16:14");
        (await factory.CreateBrowser().GetStringAsync("/Catalog")).Should()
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
            .And.Contain("<tspan>choose your bakes</tspan>", "a blank saying shows the built-in one");
    }

    [Test]
    public async Task OwnerEditsAStampOnThePage()
    {
        using var factory = new StoreFactory();
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        await owner.GetAsync("/edit-site");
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
    public async Task ABakesPhotoNeverFillsAnEmptyPhotoSpot()
    {
        const string bakePhoto = "0123456789abcdef0123456789abcdef.webp";
        using var factory = new StoreFactory();
        await factory.WithDbAsync(async db =>
        {
            db.Products.Add(new Product { Name = "Classic", PriceCents = 400, IsAvailable = true, ImagePath = bakePhoto });
            await db.SaveChangesAsync();
        });

        string home = await factory.CreateBrowser().GetStringAsync("/");
        home.Should().Contain("opening__placeholder").And.Contain("refills__placeholder").And.Contain("visit__placeholder");
        (await factory.CreateBrowser().GetStringAsync("/About")).Should().Contain("about-photo-placeholder").And.NotContain(bakePhoto);
    }

    [Test]
    public async Task TheMainPhotoIsShownInTheShapeItIsFramedIn()
    {
        const string photo = "0123456789abcdef0123456789abcdef.webp";
        using var factory = new StoreFactory();
        await factory.WithDbAsync(async db =>
        {
            db.Products.Add(new Product { Name = "Classic", PriceCents = 400, IsAvailable = true, ImagePath = photo });
            db.SiteCopy.Add(new SiteCopy { HeroPhotoPath = photo });
            await db.SaveChangesAsync();
        });

        string editor = await (await factory.CreateOwnerBrowserAsync()).GetStringAsync(Editor);

        editor.Should().MatchRegex("id=\"upload-hero\"[^>]*data-frame=\"4/5\"")
            .And.Contain("data-frame-into=\"#upload-hero\"", "a roll photo is another shape, so it is framed for the spot too");
        (await factory.CreateBrowser().GetStringAsync("/")).Should()
            .MatchRegex("fetchpriority=\"high\"[^>]*width=\"1000\"\\s+height=\"1250\"");
    }

    [Test]
    public void AnEmailShowsItsPhotoWhole() =>
        EmailLayout.Render(new EmailLook(null, SitePalette.Default, "Tagline"), "Hello", "<p>Hi</p>", photoUrl: "https://example.com/photo.webp")
            .Should().Contain("https://example.com/photo.webp").And.NotContain("max-height").And.NotContain("object-fit");

    [Test]
    public async Task OneTaglineIsUsedInEveryEmailAndPreview()
    {
        const string builtIn = "Faith · Family · Homemade cinnamon rolls";
        using var factory = new StoreFactory();
        await factory.WithDbAsync(async db =>
        {
            // The pickup date page shows its email preview once there is something to bake.
            db.Products.Add(new Product { Name = "Classic", PriceCents = 400, IsAvailable = true, ImagePath = "roll.png" });
            await db.SaveChangesAsync();
        });
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        async Task<string[]> EverywhereAsync()
        {
            using IServiceScope scope = factory.Services.CreateScope();
            EmailLook look = await scope.ServiceProvider.GetRequiredService<EmailBrand>().GetLookAsync();
            string[] pages =
            [
                EmailLayout.Render(look, "Hello", "<p>Hi</p>"),
                await PreviewAsync("/Owner/Emails"),
                await PreviewAsync("/Owner/PickupDateWizard"),
            ];
            return [.. pages.Select(p => System.Net.WebUtility.HtmlDecode(p)!)];
        }

        async Task<string> PreviewAsync(string page)
        {
            using HttpResponseMessage answer = await owner.PostEmptyFormAsync(page, page + "?handler=Preview");
            return System.Text.Json.JsonDocument.Parse(await answer.Content.ReadAsStringAsync()).RootElement.GetProperty("html").GetString()!;
        }

        (await EverywhereAsync()).Should().OnlyContain(p => p.Contains(builtIn));

        (await SaveInlineAsync(owner, new() { ["Tagline"] = "Rolls & <love>" })).EnsureSuccessStatusCode();

        (await EverywhereAsync()).Should().OnlyContain(p => p.Contains("Rolls & <love>") && !p.Contains(builtIn));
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
    public async Task OwnerAddsEditsAndRemovesCommonQuestions()
    {
        using var factory = new StoreFactory();
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        HttpClient guest = factory.CreateBrowser();
        await owner.GetAsync("/edit-site");
        (await owner.GetStringAsync("/Contact")).Should().Contain("Edit questions");
        (await guest.GetStringAsync("/Contact")).Should()
            .Contain("What about food allergies?")
            .And.Contain("Can I cancel and get a refund?").And.Contain("all orders are final")
            .And.Contain("Send me a request</a>")
            .And.NotContain("Edit questions");

        await SaveQuestionAsync(owner, 0, " Do you <ship>? ", "No.\nSorry <b>!");
        (await guest.GetStringAsync("/Contact")).Should()
            .Contain("Do you &lt;ship&gt;?")
            .And.Contain("Sorry &lt;b&gt;!");
        List<CommonQuestion> questions = await QuestionsAsync(factory);
        questions[^1].Question.Should().Be("Do you <ship>?", "new questions go last");

        await SaveQuestionAsync(owner, questions[^1].Id, "Do you mail rolls?", "Not yet.");
        (await guest.GetStringAsync("/Contact")).Should().Contain("Do you mail rolls?").And.NotContain("&lt;ship&gt;");

        foreach (CommonQuestion question in questions)
        {
            (await owner.PostEmptyFormAsync(Editor, Editor + $"?handler=DeleteQuestion&id={question.Id}"))
                .Location().Should().Contain("#questions");
        }

        (await guest.GetStringAsync("/Contact")).Should().NotContain("Common questions");
    }

    [Test]
    public async Task OwnerPutsTheCommonQuestionsInOrder()
    {
        using var factory = new StoreFactory();
        HttpClient owner = await factory.CreateOwnerBrowserAsync();

        (await ReorderAsync(1, 5, 3, 2, 4)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await QuestionsAsync(factory)).Select(q => q.Id).Should().Equal(1, 5, 3, 2, 4);

        (await ReorderAsync(3, 1, 5)).StatusCode.Should().Be(HttpStatusCode.Conflict, "some are missing");
        (await QuestionsAsync(factory)).Select(q => q.Id).Should().Equal(1, 5, 3, 2, 4);

        Task<HttpResponseMessage> ReorderAsync(params int[] ids) => owner.PostFormAsync(
            Editor, ids.Index().ToDictionary(x => $"ids[{x.Index}]", x => x.Item.ToString()), Editor + "?handler=ReorderQuestions");
    }

    [Test]
    public async Task OwnerPutsTheContactChannelsInOrder()
    {
        const string page = "/Owner/Settings";
        using var factory = new StoreFactory();
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        await factory.WithDbAsync(async db =>
        {
            db.ContactChannels.RemoveRange(db.ContactChannels);
            db.ContactChannels.AddRange(new[] { "Text", "Email", "Shop" }.Select((name, i) =>
                new ContactChannelConfig { Name = name, ChannelType = ContactChannelTypes.Social, Value = "https://example.com/" + name, SortOrder = i }));
            await db.SaveChangesAsync();
        });
        List<int> ids = await factory.QueryDbAsync(db => db.ContactChannels.OrderByDescending(c => c.SortOrder).Select(c => c.Id).ToListAsync());

        (await owner.PostFormAsync(page, ids.Index().ToDictionary(x => $"ids[{x.Index}]", x => x.Item.ToString()), page + "?handler=ReorderChannels"))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);

        (await factory.QueryDbAsync(db => db.ContactChannels.OrderBy(c => c.SortOrder).Select(c => c.Name).ToListAsync())).Should().Equal("Shop", "Email", "Text");
    }

    [TestCase("", "An answer")]
    [TestCase("A question", " ")]
    public async Task IncompleteCommonQuestionIsRejected(string question, string answer)
    {
        using var factory = new StoreFactory();
        HttpClient owner = await factory.CreateOwnerBrowserAsync();

        await SaveQuestionAsync(owner, 0, question, answer);
        await SaveQuestionAsync(owner, 1, question, answer);
        await SaveQuestionAsync(owner, 0, new string('q', 201), "An answer");

        List<CommonQuestion> questions = await QuestionsAsync(factory);
        questions.Should().HaveCount(5);
        questions[0].Question.Should().Be("How do pickup dates work?");
    }

    [Test]
    public async Task CustomerCannotChangeCommonQuestions()
    {
        using var factory = new StoreFactory();
        HttpClient customer = factory.CreateBrowser();
        await customer.RegisterAsync("customer@example.com");

        foreach (string handler in new[] { "DeleteQuestion", "ReorderQuestions", "Question" })
        {
            HttpResponseMessage response = await customer.PostFormAsync(
                "/Contact",
                new Dictionary<string, string> { ["input.Question"] = "Hacked", ["input.Answer"] = "Hacked" },
                Editor + $"?handler={handler}&id=2");
            response.Location().Should().Contain("AccessDenied");
        }

        List<CommonQuestion> questions = await QuestionsAsync(factory);
        questions.Select(q => q.Id).Should().Equal(1, 5, 2, 3, 4);
        questions.Should().NotContain(q => q.Question == "Hacked");
    }

    private static Task<HttpResponseMessage> SaveQuestionAsync(HttpClient client, int id, string question, string answer) =>
        client.PostFormAsync(
            Editor,
            new Dictionary<string, string> { ["input.Question"] = question, ["input.Answer"] = answer },
            Editor + $"?handler=Question&id={id}");

    private static Task<List<CommonQuestion>> QuestionsAsync(StoreFactory factory) =>
        factory.QueryDbAsync(db => db.CommonQuestions.OrderBy(q => q.SortOrder).ToListAsync());

    [Test]
    public async Task OwnerAddsEditsAndDeletesTestimonials()
    {
        using var factory = new StoreFactory();
        HttpClient client = await factory.CreateOwnerBrowserAsync();
        HttpClient customer = await factory.CreateAlertedCustomerBrowserAsync();
        var quote = new Dictionary<string, string>
            { ["input.Quote"] = "Delicious <rolls>!", ["input.Attribution"] = "Sam", };

        (await client.PostFormAsync(Editor, quote, Editor + "?handler=Testimonial")).Location()
            .Should()
            .Contain("#testimonials");
        (await customer.GetStringAsync("/")).Should().Contain("Delicious &lt;rolls&gt;!", "quotes are HTML-encoded").And.Contain("Sam")
            .And.NotContain("id=\"refills\"", "a review takes the place of the alerts");
        (await factory.CreateBrowser().GetStringAsync("/")).Should().Contain("id=\"refills\"").And.NotContain("What customers say");

        int id = await factory.QueryDbAsync(db => db.Testimonials.Select(t => t.Id).SingleAsync());
        quote["input.Quote"] = "Even better warm.";
        await client.PostFormAsync(Editor, quote, Editor + $"?handler=Testimonial&id={id}");
        (await customer.GetStringAsync("/")).Should().Contain("Even better warm.").And.NotContain("Delicious");

        await client.PostEmptyFormAsync(Editor, Editor + $"?handler=DeleteTestimonial&id={id}");
        (await customer.GetStringAsync("/")).Should().NotContain("What customers say");
    }
}
