using System.Net;
using System.Text.RegularExpressions;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Tests.TestSupport;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AirbaseBakery.Tests;

[Category("Integration")]
public class StorefrontTests
{
    [Category("Storefront")]
    [Test]
    public async Task CatalogShowsOnlyVisiblePricedBakesAndTheCustomOrderCard()
    {
        using var factory = new StoreFactory();
        await factory.WithDbAsync(async db =>
        {
            db.Products.AddRange(
                new Product { Name = "Visible roll", IsAvailable = true, PriceCents = 425, },
                new Product { Name = "Hidden roll", IsAvailable = false, PriceCents = 400, },
                new Product { Name = "Unpriced roll", IsAvailable = true, PriceCents = 0, });
            await db.SaveChangesAsync();
        });
        string catalog = await factory.CreateBrowser().GetStringAsync("/Catalog");
        catalog.Should()
            .Contain("Visible roll")
            .And.Contain("$4.25")
            .And.NotContain("Hidden roll")
            .And.NotContain("Unpriced roll")
            .And.Contain("Custom orders")
            .And.Contain("facebook.com/p/Airbase-Bakery")
            .And.Contain("at least 3 days");
    }

    [Test]
    public async Task StorefrontShowsSaleOnlyDuringScheduledDates()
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
            .And.NotContain("$4.00");
    }

    [Category("Configuration")]
    [Test]
    public async Task BrandingConfigurationChangesLogoColorsAndFavicon()
    {
        using (var plain = new StoreFactory())
        {
            HttpClient client = plain.CreateBrowser();
            string html = await client.GetStringAsync("/");
            Match iconLink = Regex.Match(html, """rel="icon" href="([^"]+)""");
            iconLink.Success.Should().BeTrue();
            using HttpResponseMessage icon = await client.GetAsync(WebUtility.HtmlDecode(iconLink.Groups[1].Value));
            icon.StatusCode.Should().Be(HttpStatusCode.OK);
            icon.Content.Headers.ContentType?.MediaType.Should().Be("image/svg+xml");
            Match siteStylesheetLink = Regex.Match(
                html,
                "href=\"(?<href>/css/site\\.min(?:\\.[^/\"]+)?\\.css[^\"]*)\"");
            siteStylesheetLink.Success.Should().BeTrue();
            using HttpResponseMessage siteStylesheet =
                await client.GetAsync(WebUtility.HtmlDecode(siteStylesheetLink.Groups["href"].Value));
            siteStylesheet.StatusCode.Should().Be(HttpStatusCode.OK);
            string siteCss = await siteStylesheet.Content.ReadAsStringAsync();
            siteCss.Should().Contain(".brand-mark-disc");
            Regex.IsMatch(siteCss, @"fill:\s*var\(--ab-blue-700\)").Should().BeTrue();
            html.Should().Contain("--ab-blue-700:#24477e", "appsettings defines the default palette");
        }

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
            .And.Contain("rel=\"icon\" href=\"/img/logo.png\"", "the tab uses the configured logo")
            .And.Contain("--ab-ink:#234");
    }

    [Category("Configuration")]
    [TestCase("")]
    [TestCase("red;}body{display:none")]
    [TestCase("#123456\n")]
    public void InvalidThemeColorPreventsStartup(string color)
    {
        using var factory = new StoreFactory(new Dictionary<string, string?> { ["Branding:Colors:Text"] = color, });

        Action start = () => factory.CreateBrowser();
        start.Should().Throw<OptionsValidationException>().WithMessage("*Branding:Colors:Text*");
    }

    [Category("Storefront")]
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


    [Category("Storefront")]
    [Test]
    public async Task HomepageShowsFeaturedBakes()
    {
        using var factory = new StoreFactory();
        await factory.WithDbAsync(async db =>
        {
            db.Products.Add(new Product { Name = "Maple pecan", IsAvailable = true, PriceCents = 500, });
            await db.SaveChangesAsync();
        });
        string home = await factory.CreateBrowser().GetStringAsync("/");
        home.Should().Contain("Maple pecan");
    }

    [Category("Storefront")]
    [Test]
    public async Task ScopedStylesheetIsServedAndMatchesPageMarkup()
    {
        using var factory = new StoreFactory();
        HttpClient client = factory.CreateBrowser();
        string html = await client.GetStringAsync("/");
        Match stylesheetLink = Regex.Match(
            html,
            "<link rel=\"stylesheet\" href=\"(?<href>[^\"]*AirbaseBakery\\.UI[^\"]*\\.styles\\.css(?:\\?[^\"]*)?)\"");
        stylesheetLink.Success.Should().BeTrue();

        using HttpResponseMessage response =
            await client.GetAsync(WebUtility.HtmlDecode(stylesheetLink.Groups["href"].Value));
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        string css = await response.Content.ReadAsStringAsync();
        Match scopedRule = Regex.Match(css, @"\.home-about-eyebrow(?<scope>\[b-[a-z0-9]+\])");
        scopedRule.Success.Should().BeTrue();
        html.Should().Contain(scopedRule.Groups["scope"].Value.Trim('[', ']'));
    }

    [Test]
    public async Task SharedPhotoAndVerseStylesAreServedGlobally()
    {
        using var factory = new StoreFactory();
        HttpClient client = factory.CreateBrowser();
        string html = await client.GetStringAsync("/About");
        Match link = Regex.Match(html, "href=\"(?<href>/css/site\\.min(?:\\.[^/\"]+)?\\.css[^\"]*)\"");
        link.Success.Should().BeTrue();
        string css = await client.GetStringAsync(WebUtility.HtmlDecode(link.Groups["href"].Value));
        css.Should().Contain(".photo-sorter{").And.Contain(".photo-tile img{").And.Contain(".verse{");
    }

    [Test]
    public async Task CalendarStylesTargetDynamicallyGeneratedChildren()
    {
        using var factory = new StoreFactory();
        HttpClient client = factory.CreateBrowser();
        await client.SignInAsOwnerAsync();
        string html = await client.GetStringAsync("/Owner/Calendar");
        Match link = Regex.Match(html, "href=\"(?<href>[^\"]*AirbaseBakery\\.UI[^\"]*\\.styles\\.css[^\"]*)\"");
        link.Success.Should().BeTrue();
        string css = await client.GetStringAsync(WebUtility.HtmlDecode(link.Groups["href"].Value));
        Match rule = Regex.Match(css, @"\.owner-calendar(?<scope>\[b-[a-z0-9]+\])\s+\.fc-toolbar-title\s*\{");
        rule.Success.Should().BeTrue();
        string scope = Regex.Escape(rule.Groups["scope"].Value.Trim('[', ']'));
        Regex.IsMatch(html, "<div\\b(?=[^>]*class=\"[^\"]*\\bowner-calendar\\b)(?=[^>]*" + scope + ")[^>]*>")
            .Should()
            .BeTrue();
        Regex.IsMatch(css, @"\.owner-calendar\[b-[a-z0-9]+\]\s+\.fc-bg-event\.closed-day\s*\{").Should().BeTrue();
    }

    [Category("Storefront")]
    [Test]
    public async Task CustomRequestsWorkForGuestsAndCustomersWithoutTrustingPostedIds()
    {
        using var factory = new StoreFactory();
        HttpClient client = factory.CreateBrowser();
        HttpResponseMessage invalid = await client.PostFormAsync(
            "/CustomRequest",
            new Dictionary<string, string>
                { ["Input.Name"] = "Guest", ["Input.Email"] = "invalid", ["Input.Description"] = "Cake", });
        invalid.StatusCode.Should().Be(HttpStatusCode.OK);
        (await factory.QueryDbAsync(db => db.CustomRequests.CountAsync())).Should().Be(0);

        (await client.PostFormAsync(
                "/CustomRequest",
                new Dictionary<string, string>
                {
                    ["Input.Name"] = "Guest", ["Input.Email"] = "guest@example.com", ["Input.Description"] = "<cake>",
                    ["Input.ApproximateDate"] = "2030-01-02", ["Input.CustomerId"] = "forged"
                })).Location()
            .Should()
            .Be("/CustomRequestSent");
        await client.RegisterAsync("customer@example.com");
        await client.PostFormAsync(
            "/CustomRequest",
            new Dictionary<string, string>
            {
                ["Input.Name"] = "Customer", ["Input.Email"] = "customer@example.com", ["Input.Description"] = "Rolls"
            });

        List<CustomRequest> requests =
            await factory.QueryDbAsync(db => db.CustomRequests.OrderBy(x => x.Id).ToListAsync());
        requests.Should().HaveCount(2);
        requests[0].CustomerId.Should().BeNull();
        requests[0].ApproximateDate.Should().Be(new DateOnly(2030, 1, 2));
        requests[1]
            .CustomerId.Should()
            .Be(
                await factory.QueryDbAsync(db =>
                    db.Users.Where(u => u.Email == "customer@example.com").Select(u => u.Id).SingleAsync()));
    }

    [Category("Identity")]
    [Test]
    public async Task AccountPagesUseTheSiteLayout()
    {
        using var factory = new StoreFactory();
        HttpClient client = factory.CreateBrowser();
        foreach (string page in new[] { "/Identity/Account/Login", "/Identity/Account/Register", })
        {
            string html = await client.GetStringAsync(page);
            html.Should()
                .Contain("site-footer", page)
                .And.NotContain("external authentication", page)
                .And.Contain("AirbaseBakery.UI.", page)
                .And.Contain(".styles.css", page);
        }

        await client.SignInAsOwnerAsync();
        (await client.GetStringAsync("/Identity/Account/Manage/ChangePassword")).Should()
            .Contain("Account settings")
            .And.Contain("Owner tools");
    }

    [Category("Identity")]
    [Test]
    public async Task RegistrationCannotGrantOwnerRole()
    {
        using var factory = new StoreFactory();
        HttpClient client = factory.CreateBrowser();
        await client.PostFormAsync(
            "/Identity/Account/Register",
            new Dictionary<string, string>
            {
                ["Input.Email"] = "customer@example.com", ["Input.Password"] = StoreFactory.CustomerPassword,
                ["Input.ConfirmPassword"] = StoreFactory.CustomerPassword, ["Input.Role"] = "Owner"
            });
        (await client.GetAsync("/Owner")).Location().Should().Contain("AccessDenied");
    }
}