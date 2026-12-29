using System.Net;
using System.Text.RegularExpressions;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Tests.TestSupport;

namespace AirbaseBakery.Tests;

[Category("Integration")]
[Category("Storefront")]
public partial class StorefrontTests
{
    [Test]
    public async Task CatalogShowsOnlyVisiblePricedBakesAndTheCustomOrderCard()
    {
        using var factory = new StoreFactory();
        await factory.SeedProductAsync("Visible roll", 425);
        await factory.SeedProductAsync("Hidden roll", 400, hasPhotos: false, schedule: false);
        await factory.SeedProductAsync("Unpriced roll", 0);

        string catalog = await factory.CreateBrowser().GetStringAsync("/Catalog");

        catalog.Should()
            .Contain("Visible roll")
            .And.Contain("$4.25")
            .And.NotContain("Hidden roll")
            .And.NotContain("Unpriced roll")
            .And.Contain("Request a bake");
    }

    [Test]
    public async Task ABakeWithoutAPhotoIsSoldOnItsDateWithTheLogoButLeftOffTheHomepage()
    {
        using var factory = new StoreFactory(FakeStripe.Settings(), stripeHandler: FakeStripe.Accepting());
        await factory.SeedProductAsync("Classic roll", 425);
        int plain = await factory.SeedProductAsync("Plain roll", 400, hasPhotos: false);
        HttpClient client = factory.CreateBrowser();

        string lineup = await client.GetStringAsync("/Catalog");
        lineup.Should().Contain("Plain roll").And.Contain("placeholder-mark");
        (await client.GetStringAsync("/")).Should().Contain("Classic roll").And.NotContain("Plain roll").And.Contain("Showing 1 of 2 bakes");
        (await client.GetStringAsync("/CustomRequest")).Should().Contain("Plain roll", "customers can ask for it like any other");

        await client.RegisterAsync("customer@example.com");
        await client.AddToCartAsync(plain, 1);
        (await client.GetStringAsync("/Cart")).Should().Contain("Plain roll");
        (await client.CheckoutAsync()).StatusCode.Should().Be(HttpStatusCode.Redirect);
    }

    [Test]
    public async Task CatalogShowsASalePriceOnlyForThePickupDateItWasSetOn()
    {
        using var factory = new StoreFactory();
        await factory.WithDbAsync(async db =>
        {
            var saleRoll = new Product { Name = "Sale roll", IsAvailable = true, ImagePath = "roll.png", PriceCents = 500, };
            db.PickupDays.AddRange(
                new PickupDay
                {
                    Date = StoreFactory.OpenPickupDate,
                    IsPublished = true,
                    Items = [new PickupDayItem { Product = saleRoll, SalePriceCents = 350, }],
                },
                new PickupDay
                {
                    Date = StoreFactory.OpenPickupDate.AddDays(7),
                    IsPublished = true,
                    Items = [new PickupDayItem { Product = saleRoll, }],
                });
            await db.SaveChangesAsync();
        });
        HttpClient client = factory.CreateBrowser();

        (await client.GetStringAsync("/Catalog?date=2099-01-01")).Should()
            .Contain("Sale price")
            .And.Contain("$3.50")
            .And.Contain("$5.00");
        (await client.GetStringAsync("/Catalog?date=2099-01-08")).Should()
            .Contain("$5.00")
            .And.NotContain("$3.50", "the sale belongs to the other date");
    }

    [Test]
    public async Task HomepageShowsAvailableBakesBeforeAnyFavoritesAreChosen()
    {
        using var factory = new StoreFactory();
        await factory.SeedProductAsync("Maple pecan", 500, schedule: false);

        (await factory.CreateBrowser().GetStringAsync("/")).Should()
            .Contain("Maple pecan")
            .And.Contain("Request a bake")
            .And.NotContain("Add to cart", "nothing can be ordered until a pickup date is open");
    }

    [Test]
    public async Task ABakeWithNoPickupDateCanOnlyBeRequested()
    {
        using var factory = new StoreFactory();
        await factory.SeedProductAsync("Roll", 400, schedule: false);
        HttpClient client = factory.CreateBrowser();
        (await client.GetStringAsync("/Catalog")).Should().Contain("Request this bake").And.NotContain("Add to cart").And.NotContain("Add a new bake");
    }

    [Test]
    public async Task ContactChannelsComeFromConfiguration()
    {
        using var factory = new StoreFactory(
            new Dictionary<string, string?>
            {
                ["Store:Channels:1:Url"] = "baker@example.com",
                ["Store:Channels:2:Name"] = "Instagram",
                ["Store:Channels:2:Url"] = "https://instagram.com/airbasebakery"
            });

        string contact = await factory.CreateBrowser().GetStringAsync("/Contact");

        contact.Should()
            .Contain("facebook.com/p/Airbase-Bakery")
            .And.Contain("mailto:baker@example.com")
            .And.Contain("https://instagram.com/airbasebakery");
    }

    [Test]
    public async Task PrivacyNoticeUsesConfiguredDetails()
    {
        using var factory = new StoreFactory(
            new Dictionary<string, string?>
            {
                ["Store:Channels:1:Url"] = "jane@example.com",
                ["Store:Location:ShortName"] = "St Edmund"
            });

        string privacy = await factory.CreateBrowser().GetStringAsync("/Privacy");

        privacy.Should().Contain("mailto:jane@example.com", "contact email should render as a mailto link");
        privacy.Should().Contain("St Edmund", "location short name should render");
    }

    [Test]
    public async Task ConfiguredLogoReachesThePage()
    {
        using var factory = new StoreFactory(
            new Dictionary<string, string?>
            {
                ["Branding:LogoUrl"] = "/img/logo.png"
            });

        string page = await factory.CreateBrowser().GetStringAsync("/");

        page.Should()
            .Contain("src=\"/img/logo.png\"")
            .And.Contain("rel=\"icon\" href=\"/img/logo.png\"", "the tab uses the configured logo");
    }

    [TestCase(false, false, "Menu")]
    [TestCase(true, false, "Customer favorites")]
    [TestCase(true, true, "Jan 1 lineup")]
    public async Task HomepageLineupHeadingSaysWhatIsBelowIt(bool isFavorite, bool hasPickupDate, string expected)
    {
        using var factory = new StoreFactory();
        await factory.WithDbAsync(async db =>
        {
            var roll = new Product { Name = "Classic roll", IsAvailable = true, ImagePath = "roll.png", PriceCents = 500, IsFavorite = isFavorite, };
            db.Products.Add(roll);
            if (hasPickupDate)
            {
                db.PickupDays.Add(new PickupDay
                {
                    Date = StoreFactory.OpenPickupDate, IsPublished = true, Items = [new PickupDayItem { Product = roll, }],
                });
            }

            await db.SaveChangesAsync();
        });

        (await factory.CreateBrowser().GetStringAsync("/")).Should()
            .MatchRegex($@"Check out the</span>\s*<span[^>]*>\s*{expected}\s*</span>");
    }

    /// <summary>Before the script runs, and without it, the lineup shows its first roll and lights that row only.</summary>
    [Test]
    public async Task HomepageLineupStartsOnItsFirstRollWithOnePhotoPerRow()
    {
        using var factory = new StoreFactory();
        await factory.SeedProductAsync("Maple pecan", 500, schedule: false);
        await factory.SeedProductAsync("Orange cardamom", 500, schedule: false);

        string html = await factory.CreateBrowser().GetStringAsync("/");

        Regex.Count(html, "class=\"beans__row ").Should().Be(2);
        Regex.Count(html, "class=\"beans__shot ").Should().Be(2);
        html.IndexOf("beans__row is-active", StringComparison.Ordinal).Should()
            .Be(html.IndexOf("beans__row ", StringComparison.Ordinal)).And.BePositive();
        html.IndexOf("beans__shot is-open", StringComparison.Ordinal).Should()
            .Be(html.IndexOf("beans__shot ", StringComparison.Ordinal)).And.BePositive();
        Regex.Count(html, "is-active\"|is-open\"").Should().Be(2);
    }

    // Guards the CSS build (the NUglify bundle and the scoped Razor CSS): if either is not generated or not
    // served, every page renders unstyled.
    [Test]
    public async Task SiteAndScopedStylesheetsAreServed()
    {
        using var factory = new StoreFactory();
        HttpClient client = factory.CreateBrowser();
        string html = await client.GetStringAsync("/");

        Match siteLink = SiteStylesheetLink().Match(html);
        Match scopedLink = ScopedStylesheetLink().Match(html);

        siteLink.Success.Should().BeTrue("the layout links the site stylesheet");
        scopedLink.Success.Should().BeTrue("the layout links the scoped Razor stylesheet");
        foreach (Match link in new[] { siteLink, scopedLink, })
        {
            using HttpResponseMessage response = await client.GetAsync(WebUtility.HtmlDecode(link.Groups["href"].Value));
            response.StatusCode.Should().Be(HttpStatusCode.OK, link.Groups["href"].Value);
            (await response.Content.ReadAsStringAsync()).Length.Should().BeGreaterThan(500);
        }
    }

    [GeneratedRegex("href=\"(?<href>/css/site\\.min(?:\\.[^/\"]+)?\\.css[^\"]*)\"")]
    private static partial Regex SiteStylesheetLink();

    [GeneratedRegex("href=\"(?<href>[^\"]*AirbaseBakery\\.UI[^\"]*\\.styles\\.css[^\"]*)\"")]
    private static partial Regex ScopedStylesheetLink();
}
