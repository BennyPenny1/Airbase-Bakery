using System.Net;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Tests.TestSupport;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.Tests;

public class OwnerToolsTests
{
    private static readonly string[] OwnerPages = ["/Owner", "/Owner/Orders", "/Owner/Products", "/Owner/ProductEdit", "/Owner/Calendar", "/Owner/Requests", "/Owner/Gallery"];

    [Test]
    public async Task OwnerPagesRequireTheOwnerRole()
    {
        using var factory = new StoreFactory();
        var client = factory.CreateBrowser();
        foreach (var page in OwnerPages)
        {
            (await client.GetAsync(page)).Location().Should().Contain("/Identity/Account/Login", page);
            (await client.PostAsync(page, new FormUrlEncodedContent([]))).StatusCode.Should().BeOneOf(HttpStatusCode.Redirect, HttpStatusCode.BadRequest);
        }
        await client.RegisterAsync("customer@example.com");
        foreach (var page in OwnerPages)
            (await client.GetAsync(page)).Location().Should().Contain("AccessDenied", page);
        var deniedPost = await client.PostFormAsync("/Catalog", new() { ["NoticeDays"] = "0" }, "/Owner/Calendar?handler=Notice");
        deniedPost.Location().Should().Contain("AccessDenied");
    }

    [Test]
    public async Task SeededOwnerCanSignInAndSeeEveryTool()
    {
        using var factory = new StoreFactory();
        var client = factory.CreateBrowser();
        await client.SignInAsOwnerAsync();
        foreach (var page in OwnerPages)
            (await client.GetAsync(page)).StatusCode.Should().Be(HttpStatusCode.OK, page);
        (await client.GetStringAsync("/Owner")).Should().Contain("Getting started");
    }

    [Test]
    public async Task OwnerAddsEditsHidesAndDeletesBakesWithDollarPrices()
    {
        using var factory = new StoreFactory();
        var client = factory.CreateBrowser();
        await client.SignInAsOwnerAsync();

        var added = await client.PostMultipartAsync("/Owner/ProductEdit",
            new() { ["Input.Name"] = "Fresh roll", ["Input.Description"] = "Tasty", ["Input.Price"] = "5.50", ["Input.IsAvailable"] = "true" },
            ("Input.Image", await TestImages.PngAsync(), "roll.png"));
        added.Location().Should().Be("/Owner/Products");
        var product = await factory.QueryDbAsync(db => db.Products.SingleAsync());
        product.PriceCents.Should().Be(550);
        product.ImagePath.Should().NotBeNull();
        (await client.GetStringAsync("/Catalog")).Should().Contain("Fresh roll").And.Contain("$5.50");

        var invalid = await client.PostMultipartAsync($"/Owner/ProductEdit/{product.Id}", new() { ["Input.Id"] = product.Id.ToString(), ["Input.Name"] = "Fresh roll", ["Input.Price"] = "0" }, null);
        invalid.StatusCode.Should().Be(HttpStatusCode.OK);
        (await invalid.Content.ReadAsStringAsync()).Should().Contain("Enter a price between");

        await client.PostFormAsync("/Owner/Products", new(), $"/Owner/Products?handler=Toggle&id={product.Id}");
        (await client.GetStringAsync("/Owner/Products")).Should().Contain("is now hidden from the shop");
        (await client.GetStringAsync("/Catalog")).Should().NotContain("Fresh roll");

        await client.PostFormAsync("/Owner/Products", new(), $"/Owner/Products?handler=Delete&id={product.Id}");
        (await factory.QueryDbAsync(db => db.Products.CountAsync())).Should().Be(0);
        Directory.GetFiles(factory.ImageDirectory).Should().BeEmpty("the deleted bake's photo is removed too");
    }

    [Test]
    public async Task OwnerSetsNoticeAndBlocksAndReopensDateRanges()
    {
        using var factory = new StoreFactory();
        var client = factory.CreateBrowser();
        await client.SignInAsOwnerAsync();
        (await client.PostFormAsync("/Owner/Calendar", new() { ["NoticeDays"] = "7" }, "/Owner/Calendar?handler=Notice")).StatusCode.Should().Be(HttpStatusCode.Redirect);
        (await client.GetStringAsync("/Catalog")).Should().Contain("at least 7 days");

        await client.PostFormAsync("/Owner/Calendar", new() { ["From"] = "2099-01-02", ["To"] = "2099-01-04" }, "/Owner/Calendar?handler=Block");
        await client.PostFormAsync("/Owner/Calendar", new() { ["From"] = "2099-01-03" }, "/Owner/Calendar?handler=Block");
        var blocked = await factory.QueryDbAsync(db => db.BlockedDates.OrderBy(d => d.Date).ToListAsync());
        blocked.Select(d => d.Date).Should().Equal(new DateOnly(2099, 1, 2), new DateOnly(2099, 1, 3), new DateOnly(2099, 1, 4));

        await client.PostFormAsync("/Owner/Calendar", new(), $"/Owner/Calendar?handler=Reopen&id={blocked[0].Id}");
        (await factory.QueryDbAsync(db => db.BlockedDates.CountAsync())).Should().Be(2);

        var invalid = await client.PostFormAsync("/Owner/Calendar", new() { ["NoticeDays"] = "-1" }, "/Owner/Calendar?handler=Notice");
        invalid.StatusCode.Should().Be(HttpStatusCode.OK);
        (await factory.QueryDbAsync(db => db.StoreSettings.SingleAsync())).MinimumNoticeDays.Should().Be(7);
    }

    [Test]
    public async Task OwnerMovesPaidOrdersThroughFulfillment()
    {
        using var factory = new StoreFactory();
        var orderId = 0;
        await factory.WithDbAsync(async db =>
        {
            var order = new Order { CustomerId = "x", PaymentStatus = PaymentStatuses.Paid, PickupDate = new DateOnly(2099, 1, 1), Items = [new OrderItem { ProductName = "Roll", Quantity = 2, UnitPriceCents = 425 }] };
            db.Orders.Add(order);
            await db.SaveChangesAsync();
            orderId = order.Id;
        });
        var client = factory.CreateBrowser();
        await client.SignInAsOwnerAsync();
        (await client.GetStringAsync("/Owner/Orders")).Should().Contain($"Order #{orderId}").And.Contain("$8.50").And.Contain("Mark ready for pickup");

        await client.PostFormAsync("/Owner/Orders", new(), $"/Owner/Orders?handler=Status&id={orderId}&status=Ready");
        (await factory.QueryDbAsync(db => db.Orders.SingleAsync())).FulfillmentStatus.Should().Be(FulfillmentStatuses.Ready);
        await client.PostFormAsync("/Owner/Orders", new(), $"/Owner/Orders?handler=Status&id={orderId}&status=Collected");
        (await client.GetStringAsync("/Owner/Orders")).Should().Contain("Nothing to prepare");
        (await client.PostFormAsync("/Owner/Orders", new(), $"/Owner/Orders?handler=Status&id={orderId}&status=Bogus")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Test]
    public async Task OwnerReviewsAndHandlesCustomRequests()
    {
        using var factory = new StoreFactory();
        await factory.WithDbAsync(async db => { db.CustomRequests.Add(new CustomRequest { Name = "Guest", Email = "guest@example.com", Description = "<cake>" }); await db.SaveChangesAsync(); });
        var client = factory.CreateBrowser();
        await client.SignInAsOwnerAsync();
        (await client.GetStringAsync("/Owner/Requests")).Should().Contain("guest@example.com").And.Contain("&lt;cake&gt;");
        var id = await factory.QueryDbAsync(db => db.CustomRequests.Select(r => r.Id).SingleAsync());
        await client.PostFormAsync("/Owner/Requests", new(), $"/Owner/Requests?handler=Handle&id={id}&handled=true");
        (await client.GetStringAsync("/Owner/Requests")).Should().Contain("all caught up");
        (await client.GetStringAsync("/Owner/Requests?tab=handled")).Should().Contain("guest@example.com");
    }

    [Test]
    public async Task OwnerManagesTheHomepageSlideshow()
    {
        using var factory = new StoreFactory();
        var client = factory.CreateBrowser();
        await client.SignInAsOwnerAsync();
        var png = await TestImages.PngAsync();

        var missingAlt = await client.PostMultipartAsync("/Owner/Gallery", new() { ["Input.AltText"] = "" }, ("Input.Image", png, "a.png"), "/Owner/Gallery?handler=Upload");
        missingAlt.StatusCode.Should().Be(HttpStatusCode.OK);
        foreach (var alt in new[] { "First tray", "Second tray" })
            (await client.PostMultipartAsync("/Owner/Gallery", new() { ["Input.AltText"] = alt, ["Input.Caption"] = alt + " caption" }, ("Input.Image", png, "a.png"), "/Owner/Gallery?handler=Upload"))
                .Location().Should().Be("/Owner/Gallery");

        var home = await factory.CreateBrowser().GetStringAsync("/");
        home.Should().Contain("Fresh bakes gallery").And.Contain("alt=\"First tray\"").And.Contain("Pause slideshow");
        home.IndexOf("First tray", StringComparison.Ordinal).Should().BeLessThan(home.IndexOf("Second tray", StringComparison.Ordinal));

        var second = await factory.QueryDbAsync(db => db.GalleryImages.SingleAsync(g => g.AltText == "Second tray"));
        await client.PostFormAsync("/Owner/Gallery", new(), $"/Owner/Gallery?handler=Move&id={second.Id}&direction=-1");
        var reordered = await factory.CreateBrowser().GetStringAsync("/");
        reordered.IndexOf("alt=\"Second tray\"", StringComparison.Ordinal).Should().BeLessThan(reordered.IndexOf("alt=\"First tray\"", StringComparison.Ordinal));

        (await factory.CreateBrowser().GetAsync("/media/" + second.ImagePath)).StatusCode.Should().Be(HttpStatusCode.OK);
        await client.PostFormAsync("/Owner/Gallery", new(), $"/Owner/Gallery?handler=Delete&id={second.Id}");
        (await factory.QueryDbAsync(db => db.GalleryImages.CountAsync())).Should().Be(1);
        (await factory.CreateBrowser().GetAsync("/media/" + second.ImagePath)).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }
}
