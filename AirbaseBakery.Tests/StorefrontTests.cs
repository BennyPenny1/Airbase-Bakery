using System.Net;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Tests.TestSupport;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.Tests;

public class StorefrontTests
{
    [Test]
    public async Task CatalogShowsOnlyVisiblePricedBakesAndTheCustomOrderCard()
    {
        using var factory = new StoreFactory();
        await factory.WithDbAsync(async db =>
        {
            db.Products.AddRange(new Product { Name = "Visible roll", IsAvailable = true, PriceCents = 425 }, new Product { Name = "Hidden roll", IsAvailable = false, PriceCents = 400 });
            await db.SaveChangesAsync();
        });
        var catalog = await factory.CreateBrowser().GetStringAsync("/Catalog");
        catalog.Should().Contain("Visible roll").And.Contain("$4.25").And.NotContain("Hidden roll");
        catalog.Should().Contain("Custom orders").And.Contain("facebook.com/p/Airbase-Bakery").And.Contain("at least 3 days");
    }

    [Test]
    public async Task BrandingConfigurationChangesLogoColorsAndFavicon()
    {
        using (var plain = new StoreFactory())
        {
            var html = await plain.CreateBrowser().GetStringAsync("/");
            html.Should().Contain("var(--ab-olive-700)", "the built-in emblem is used").And.NotContain("<style>:root");
        }
        using var factory = new StoreFactory(new()
        {
            ["Branding:LogoUrl"] = "/img/logo.png",
            ["Branding:FaviconUrl"] = "javascript:alert(1)",
            ["Branding:Colors:Primary"] = "#336699",
            ["Branding:Colors:Text"] = "red;}body{display:none"
        });
        var page = await factory.CreateBrowser().GetStringAsync("/");
        page.Should().Contain("src=\"/img/logo.png\"").And.Contain("--ab-olive-700:#336699").And.Contain("--bs-primary-rgb:51, 102, 153")
            .And.Contain("href=\"/favicon.ico\"", "unsafe favicon URLs fall back to the default")
            .And.NotContain("display:none", "colors that aren't #hex are ignored");
    }

    [Test]
    public async Task PrivacyNoticeUsesConfiguredDetails()
    {
        using var factory = new StoreFactory(new() { ["Privacy:OwnerName"] = "Jane Baker", ["Contact:Channels:1:Url"] = "jane@example.com" });
        var privacy = await factory.CreateBrowser().GetStringAsync("/Privacy");
        privacy.Should().Contain("Airbase Bakery (Jane Baker)").And.Contain("mailto:jane@example.com").And.Contain("UK GDPR").And.Contain("ico.org.uk");
    }

    [Test]
    public async Task ContactChannelsComeFromConfiguration()
    {
        using var factory = new StoreFactory(new()
        {
            ["Contact:Channels:1:Url"] = "baker@example.com",
            ["Contact:Channels:2:Name"] = "Instagram",
            ["Contact:Channels:2:Url"] = "https://instagram.com/airbasebakery",
            ["Contact:Channels:3:Name"] = "Sketchy",
            ["Contact:Channels:3:Url"] = "javascript:alert(1)"
        });
        var catalog = await factory.CreateBrowser().GetStringAsync("/Catalog");
        catalog.Should().Contain("facebook.com/p/Airbase-Bakery").And.Contain("mailto:baker@example.com").And.Contain("Email me")
            .And.Contain("https://instagram.com/airbasebakery").And.NotContain("javascript:").And.NotContain("Sketchy");
    }

    [Test]
    public async Task HomepageShowsFeaturedBakesAndHidesAnEmptyGallery()
    {
        using var factory = new StoreFactory();
        await factory.WithDbAsync(async db => { db.Products.Add(new Product { Name = "Maple pecan", IsAvailable = true, PriceCents = 500 }); await db.SaveChangesAsync(); });
        var home = await factory.CreateBrowser().GetStringAsync("/");
        home.Should().Contain("Maple pecan").And.NotContain("Fresh bakes gallery");
    }

    [Test]
    public async Task CustomRequestsWorkForGuestsAndCustomersWithoutTrustingPostedIds()
    {
        using var factory = new StoreFactory();
        var client = factory.CreateBrowser();
        var invalid = await client.PostFormAsync("/CustomRequest", new() { ["Input.Name"] = "Guest", ["Input.Email"] = "invalid", ["Input.Description"] = "Cake" });
        invalid.StatusCode.Should().Be(HttpStatusCode.OK);
        (await factory.QueryDbAsync(db => db.CustomRequests.CountAsync())).Should().Be(0);

        (await client.PostFormAsync("/CustomRequest", new() { ["Input.Name"] = "Guest", ["Input.Email"] = "guest@example.com", ["Input.Description"] = "<cake>", ["Input.ApproximateDate"] = "2030-01-02", ["Input.CustomerId"] = "forged" }))
            .Location().Should().Be("/CustomRequestSent");
        await client.RegisterAsync("customer@example.com");
        await client.PostFormAsync("/CustomRequest", new() { ["Input.Name"] = "Customer", ["Input.Email"] = "customer@example.com", ["Input.Description"] = "Rolls" });

        var requests = await factory.QueryDbAsync(db => db.CustomRequests.OrderBy(x => x.Id).ToListAsync());
        requests.Should().HaveCount(2);
        requests[0].CustomerId.Should().BeNull();
        requests[0].ApproximateDate.Should().Be(new DateOnly(2030, 1, 2));
        requests[1].CustomerId.Should().Be(await factory.QueryDbAsync(db => db.Users.Where(u => u.Email == "customer@example.com").Select(u => u.Id).SingleAsync()));
    }

    [Test]
    public async Task AccountPagesUseTheSiteLayout()
    {
        using var factory = new StoreFactory();
        var client = factory.CreateBrowser();
        foreach (var page in new[] { "/Identity/Account/Login", "/Identity/Account/Register" })
        {
            var html = await client.GetStringAsync(page);
            html.Should().Contain("site-footer", page).And.NotContain("external authentication", page).And.NotContain("AirbaseBakery.UI", page);
        }
        await client.SignInAsOwnerAsync();
        (await client.GetStringAsync("/Identity/Account/Manage/ChangePassword")).Should().Contain("Account settings").And.Contain("Owner tools");
    }

    [Test]
    public async Task RegistrationCannotGrantOwnerRole()
    {
        using var factory = new StoreFactory();
        var client = factory.CreateBrowser();
        await client.PostFormAsync("/Identity/Account/Register", new()
        {
            ["Input.Email"] = "customer@example.com", ["Input.Password"] = StoreFactory.CustomerPassword,
            ["Input.ConfirmPassword"] = StoreFactory.CustomerPassword, ["Input.Role"] = "Owner"
        });
        (await client.GetAsync("/Owner")).Location().Should().Contain("AccessDenied");
    }
}
