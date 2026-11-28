using System.Net;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Tests.TestSupport;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.Tests;

public class CartTests
{
    private static async Task<(int RollId, int HiddenId)> SeedAsync(StoreFactory factory)
    {
        int rollId = 0, hiddenId = 0;
        await factory.WithDbAsync(async db =>
        {
            var roll = new Product { Name = "Classic roll", PriceCents = 425, IsAvailable = true };
            var hidden = new Product { Name = "Secret roll", PriceCents = 500, IsAvailable = false };
            db.Products.AddRange(roll, hidden);
            await db.SaveChangesAsync();
            (rollId, hiddenId) = (roll.Id, hidden.Id);
        });
        return (rollId, hiddenId);
    }

    private static Task<HttpResponseMessage> AddAsync(HttpClient client, int productId, int quantity) =>
        client.PostFormAsync("/Catalog", new() { ["productId"] = productId.ToString(), ["quantity"] = quantity.ToString(), ["returnUrl"] = "/Catalog" }, "/Cart?handler=Add");

    [Test]
    public async Task GuestsCanAddUpdateAndRemoveItems()
    {
        using var factory = new StoreFactory();
        var (rollId, _) = await SeedAsync(factory);
        var client = factory.CreateBrowser();
        (await client.GetStringAsync("/Cart")).Should().Contain("Your cart is empty");

        (await AddAsync(client, rollId, 2)).Location().Should().Be("/Catalog");
        await AddAsync(client, rollId, 1);
        var cart = await client.GetStringAsync("/Cart");
        cart.Should().Contain("Classic roll").And.Contain("$12.75").And.Contain("value=\"3\"").And.Contain("Sign in to check out");

        await client.PostFormAsync("/Cart", new() { ["productId"] = rollId.ToString(), ["quantity"] = "5" }, "/Cart?handler=Update");
        (await client.GetStringAsync("/Cart")).Should().Contain("$21.25");

        await client.PostFormAsync("/Cart", new() { ["productId"] = rollId.ToString() }, "/Cart?handler=Remove");
        (await client.GetStringAsync("/Cart")).Should().Contain("Your cart is empty");
    }

    [Test]
    public async Task HiddenProductsCannotBeAddedAndTamperedCookiesAreIgnored()
    {
        using var factory = new StoreFactory();
        var (_, hiddenId) = await SeedAsync(factory);
        var client = factory.CreateBrowser();
        await AddAsync(client, hiddenId, 1);
        (await client.GetStringAsync("/Cart")).Should().Contain("Your cart is empty");

        client.DefaultRequestHeaders.Add("Cookie", "abk_cart=not-a-valid-protected-value");
        (await client.GetAsync("/Cart")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Test]
    public async Task CheckoutRequiresSignInAndKeepsTheCart()
    {
        using var factory = new StoreFactory();
        var (rollId, _) = await SeedAsync(factory);
        var client = factory.CreateBrowser();
        await AddAsync(client, rollId, 1);
        var response = await client.PostFormAsync("/Cart", new() { ["PickupDate"] = "2099-01-01" }, "/Cart?handler=Checkout");
        response.Location().Should().Contain("/Identity/Account/Login");
        await client.RegisterAsync("customer@example.com");
        (await client.GetStringAsync("/Cart")).Should().Contain("Classic roll").And.Contain("Checkout securely");
    }

    [Test]
    public async Task CheckoutRejectsDatesInsideTheNoticePeriodWithoutCreatingAnOrder()
    {
        using var factory = new StoreFactory();
        var (rollId, _) = await SeedAsync(factory);
        var client = factory.CreateBrowser();
        await client.RegisterAsync("customer@example.com");
        await AddAsync(client, rollId, 1);
        var response = await client.PostFormAsync("/Cart", new() { ["PickupDate"] = "2000-01-01" }, "/Cart?handler=Checkout");
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync()).Should().Contain("minimum notice").And.Contain("facebook.com/p/Airbase-Bakery");
        (await factory.QueryDbAsync(db => db.Orders.CountAsync())).Should().Be(0);
    }

    [Test]
    public async Task CheckoutWithoutStripeConfiguredFailsGracefully()
    {
        using var factory = new StoreFactory();
        var (rollId, _) = await SeedAsync(factory);
        var client = factory.CreateBrowser();
        await client.RegisterAsync("customer@example.com");
        await AddAsync(client, rollId, 2);
        var response = await client.PostFormAsync("/Cart", new() { ["PickupDate"] = "2099-01-01" }, "/Cart?handler=Checkout");
        (await response.Content.ReadAsStringAsync()).Should().Contain("Checkout is temporarily unavailable");
        var order = await factory.QueryDbAsync(db => db.Orders.Include(o => o.Items).SingleAsync());
        order.PaymentStatus.Should().Be(PaymentStatuses.Pending);
        order.Items.Should().ContainSingle().Which.Quantity.Should().Be(2);
    }
}
