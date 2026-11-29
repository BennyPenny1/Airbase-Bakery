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
                new Product { Name = "Visible roll", IsAvailable = true, PriceCents = 425 },
                new Product { Name = "Hidden roll", IsAvailable = false, PriceCents = 400 },
                new Product { Name = "Unpriced roll", IsAvailable = true, PriceCents = 0 });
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

    [Category("Configuration")]
    [Test]
    public async Task BrandingConfigurationChangesLogoColorsAndFavicon()
    {
        using (var plain = new StoreFactory())
        {
            HttpClient client = plain.CreateBrowser();
            string html = await client.GetStringAsync("/");
            Match iconLink = System.Text.RegularExpressions.Regex.Match(html, """rel="icon" href="([^"]+)""");
            iconLink.Success.Should().BeTrue();
            using HttpResponseMessage icon = await client.GetAsync(WebUtility.HtmlDecode(iconLink.Groups[1].Value));
            icon.StatusCode.Should().Be(HttpStatusCode.OK);
            icon.Content.Headers.ContentType?.MediaType.Should().Be("image/svg+xml");
            html.Should()
                .Contain("var(--ab-blue-700", "the built-in emblem is used")
                .And.Contain("--ab-blue-700:#24477e", "appsettings defines the default palette");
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
        using var factory = new StoreFactory(new Dictionary<string, string?> { ["Branding:Colors:Text"] = color });

        Action start = () => factory.CreateBrowser();
        start.Should().Throw<OptionsValidationException>().WithMessage("*Branding:Colors:Text*");
    }

    [Category("Storefront")]
    [Test]
    public async Task PrivacyNoticeUsesConfiguredDetails()
    {
        using var factory = new StoreFactory(
            new Dictionary<string, string?>
                { ["Privacy:OwnerName"] = "Jane Baker", ["Contact:Channels:1:Url"] = "jane@example.com" });
        string privacy = await factory.CreateBrowser().GetStringAsync("/Privacy");
        privacy.Should()
            .Contain("Airbase Bakery (Jane Baker)")
            .And.Contain("mailto:jane@example.com")
            .And.Contain("UK GDPR")
            .And.Contain("ico.org.uk");
    }

    [Category("Storefront")]
    [Test]
    public async Task ContactChannelsComeFromConfiguration()
    {
        using var factory = new StoreFactory(
            new Dictionary<string, string?>
            {
                ["Contact:Channels:1:Url"] = "baker@example.com",
                ["Contact:Channels:2:Name"] = "Instagram",
                ["Contact:Channels:2:Url"] = "https://instagram.com/airbasebakery",
                ["Contact:Channels:3:Name"] = "Sketchy",
                ["Contact:Channels:3:Url"] = "javascript:alert(1)"
            });
        string catalog = await factory.CreateBrowser().GetStringAsync("/Catalog");
        catalog.Should()
            .Contain("facebook.com/p/Airbase-Bakery")
            .And.Contain("mailto:baker@example.com")
            .And.Contain("Email me")
            .And.Contain("https://instagram.com/airbasebakery")
            .And.NotContain("javascript:")
            .And.NotContain("Sketchy");
    }

    [Category("Storefront")]
    [Test]
    public async Task HomepageShowsFeaturedBakes()
    {
        using var factory = new StoreFactory();
        await factory.WithDbAsync(async db =>
        {
            db.Products.Add(new Product { Name = "Maple pecan", IsAvailable = true, PriceCents = 500 });
            await db.SaveChangesAsync();
        });
        string home = await factory.CreateBrowser().GetStringAsync("/");
        home.Should().Contain("Maple pecan");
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
                { ["Input.Name"] = "Guest", ["Input.Email"] = "invalid", ["Input.Description"] = "Cake" });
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
        foreach (string page in new[] { "/Identity/Account/Login", "/Identity/Account/Register" })
        {
            string html = await client.GetStringAsync(page);
            html.Should()
                .Contain("site-footer", page)
                .And.NotContain("external authentication", page)
                .And.NotContain("AirbaseBakery.UI", page);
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