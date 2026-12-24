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
        await factory.SeedProductAsync("Hidden roll", 400, isAvailable: false);
        await factory.SeedProductAsync("Unpriced roll", 0);

        string catalog = await factory.CreateBrowser().GetStringAsync("/Catalog");

        catalog.Should()
            .Contain("Visible roll")
            .And.Contain("$4.25")
            .And.NotContain("Hidden roll")
            .And.NotContain("Unpriced roll")
            .And.Contain("Request for next order")
            .And.Contain("facebook.com/p/Airbase-Bakery");
    }

    [Test]
    public async Task CatalogShowsTheSalePriceOnlyDuringTheScheduledDates()
    {
        using var factory = new StoreFactory();
        var today = DateOnly.FromDateTime(
            TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, TimeZoneInfo.FindSystemTimeZoneById("Europe/London"))
                .DateTime);
        await factory.WithDbAsync(async db =>
        {
            db.Products.AddRange(
                new Product
                {
                    Name = "Sale roll", IsAvailable = true, PriceCents = 500, SalePriceCents = 350,
                    SaleStartDate = today, SaleEndDate = today
                },
                new Product
                {
                    Name = "Future roll", IsAvailable = true, PriceCents = 600, SalePriceCents = 400,
                    SaleStartDate = today.AddDays(1), SaleEndDate = today.AddDays(2)
                });
            await db.SaveChangesAsync();
        });

        string catalog = await factory.CreateBrowser().GetStringAsync("/Catalog");

        catalog.Should()
            .Contain("Sale roll")
            .And.Contain("Sale price")
            .And.Contain("$3.50")
            .And.Contain("$5.00")
            .And.Contain("Future roll")
            .And.Contain("$6.00")
            .And.NotContain("$4.00", "a future sale price must not be shown yet");
    }

    [Test]
    public async Task HomepageShowsAvailableBakesBeforeAnyFavoritesAreChosen()
    {
        using var factory = new StoreFactory();
        await factory.SeedProductAsync("Maple pecan", 500);

        (await factory.CreateBrowser().GetStringAsync("/")).Should()
            .Contain("Maple pecan")
            .And.Contain("Request for next order")
            .And.NotContain("Add to cart", "nothing can be ordered until a pickup date is open");
    }

    [Test]
    public async Task OwnerSeesEditInsteadOfAddToCart()
    {
        using var factory = new StoreFactory();
        await factory.SeedProductAsync("Roll", 400);
        HttpClient client = factory.CreateBrowser();
        (await client.GetStringAsync("/Catalog")).Should().Contain("Request this flavor").And.NotContain("Add to cart").And.NotContain("Add a new bake");

        await client.SignInAsOwnerAsync();

        string html = await client.GetStringAsync("/Catalog");
        html.Should().MatchRegex(@"Edit\s+this bake").And.NotContain("Add to cart").And.NotContain("Add a new bake");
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

        string catalog = await factory.CreateBrowser().GetStringAsync("/Catalog");

        catalog.Should()
            .Contain("facebook.com/p/Airbase-Bakery")
            .And.Contain("mailto:baker@example.com")
            .And.Contain("Email me")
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
    public async Task ConfiguredBrandingReachesThePage()
    {
        using var factory = new StoreFactory(
            new Dictionary<string, string?>
            {
                ["Branding:LogoUrl"] = "/img/logo.png",
                ["Branding:Colors:Primary"] = "#336699",
                ["Branding:Colors:Background"] = "#faf1e2",
                ["Branding:Colors:MutedText"] = "#354050",
                ["Branding:Colors:Text"] = "#234"
            });

        string page = await factory.CreateBrowser().GetStringAsync("/");

        page.Should()
            .Contain("src=\"/img/logo.png\"")
            .And.Contain("--ab-blue-700:#336699")
            .And.Contain("--bs-primary-rgb:51, 102, 153")
            .And.Contain("--ab-cream:#faf1e2")
            .And.Contain("--ab-muted:#354050")
            .And.Contain("--ab-ink:#234")
            .And.Contain("rel=\"icon\" href=\"/img/logo.png\"", "the tab uses the configured logo");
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
