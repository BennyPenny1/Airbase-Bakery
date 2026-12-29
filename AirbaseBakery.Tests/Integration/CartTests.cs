using System.Net;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Services;
using AirbaseBakery.Tests.TestSupport;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AirbaseBakery.Tests;

[Category("Integration")]
[Category("Cart")]
public class CartTests
{
    private static Task<HttpResponseMessage> PostCartAsync(HttpClient client, string handler, int productId, int? quantity = null)
    {
        var fields = new Dictionary<string, string> { ["pickupDate"] = "2099-01-01", ["productId"] = productId.ToString(), };
        if (quantity is { } q)
        {
            fields["quantity"] = q.ToString();
        }

        return client.PostFormAsync("/Cart", fields, $"/Cart?handler={handler}");
    }

    [Test]
    public async Task EmptyCartSaysSo()
    {
        using var factory = new StoreFactory();

        (await factory.CreateBrowser().GetStringAsync("/Cart")).Should().Contain("Your cart is empty");
    }

    [Test]
    public async Task GuestCanAddItemsAndSeesTheRunningTotal()
    {
        using var factory = new StoreFactory();
        int rollId = await factory.SeedProductAsync();
        HttpClient client = factory.CreateBrowser();

        (await client.AddToCartAsync(rollId, 2)).Location().Should().Be("/Catalog");
        await client.AddToCartAsync(rollId, 1);

        (await client.GetStringAsync("/Cart")).Should()
            .Contain("Classic roll")
            .And.Contain("$12.75")
            .And.Contain("value=\"3\"")
            .And.Contain("No account needed.");
    }

    [Test]
    public async Task UpdatingAQuantityChangesTheTotal()
    {
        using var factory = new StoreFactory();
        int rollId = await factory.SeedProductAsync();
        HttpClient client = factory.CreateBrowser();
        await client.AddToCartAsync(rollId, 3);

        await PostCartAsync(client, "Update", rollId, 5);

        (await client.GetStringAsync("/Cart")).Should().Contain("$21.25");
    }

    [Test]
    public async Task RemovingTheLastItemEmptiesTheCart()
    {
        using var factory = new StoreFactory();
        int rollId = await factory.SeedProductAsync();
        HttpClient client = factory.CreateBrowser();
        await client.AddToCartAsync(rollId, 1);

        await PostCartAsync(client, "Remove", rollId);

        (await client.GetStringAsync("/Cart")).Should().Contain("Your cart is empty");
    }

    [Test]
    public async Task QuantitiesAreRaisedToTheBakesMinimumOrder()
    {
        using var factory = new StoreFactory();
        int dozenId = await factory.SeedProductAsync("Party roll", 300, minimumQuantity: 6);
        HttpClient client = factory.CreateBrowser();
        (await client.GetStringAsync("/Catalog")).Should().Contain("Minimum 6");

        await client.AddToCartAsync(dozenId, 1);

        (await client.GetStringAsync("/Cart")).Should().Contain("value=\"6\"").And.Contain("$18.00").And.Contain("minimum 6");
    }

    [Test]
    public async Task ABakeSoldInSetsOnlyGoesInTheCartInFullSets()
    {
        using var factory = new StoreFactory();
        int pairs = await factory.SeedProductAsync("Twin roll", 300, minimumQuantity: 2, quantityStep: 2);
        await factory.WithDbAsync(db => db.PickupDays.SelectMany(d => d.Items).ExecuteUpdateAsync(s => s.SetProperty(i => i.MaxPerOrder, 7)));
        HttpClient client = factory.CreateBrowser();
        (await client.GetStringAsync("/Catalog")).Should().Contain("Sets of 2").And.Contain("Limit 6 per customer").And.MatchRegex("max=\"6\"\\s+step=\"2\"");
        (await client.GetStringAsync("/")).Should().Contain("Sets of 2").And.NotContain("minimum 2");

        await client.AddToCartAsync(pairs, 3);
        (await client.GetStringAsync("/Cart")).Should().Contain("value=\"4\"").And.Contain("$12.00").And.Contain("sets of 2").And.NotContain("minimum 2");

        await PostCartAsync(client, "Update", pairs, 5);
        (await client.GetStringAsync("/Cart")).Should().Contain("value=\"6\"");

        await PostCartAsync(client, "Update", pairs, 99);
        (await client.GetStringAsync("/Cart")).Should().Contain("value=\"6\"", "7 is the limit, and it isn't a full set");
    }

    [Test]
    public async Task CheckoutRefusesAnAmountThatIsNotAFullSet()
    {
        using var factory = new StoreFactory();
        int pairs = await factory.SeedProductAsync("Twin roll", 300, minimumQuantity: 2, quantityStep: 2);
        _ = factory.Services;
        using IServiceScope scope = factory.Services.CreateScope();
        var schedule = scope.ServiceProvider.GetRequiredService<PickupScheduleService>();

        (await schedule.ValidateOrderForPickupDayAsync(StoreFactory.OpenPickupDate, new Dictionary<int, int> { [pairs] = 3 })).Should().Be("Twin roll is sold in sets of 2, so 3 doesn't work.");
        (await schedule.ValidateOrderForPickupDayAsync(StoreFactory.OpenPickupDate, new Dictionary<int, int> { [pairs] = 4 })).Should().BeNull();
    }

    [Test]
    public async Task UpdatingBelowTheMinimumKeepsTheMinimum()
    {
        using var factory = new StoreFactory();
        int dozenId = await factory.SeedProductAsync("Party roll", 300, minimumQuantity: 6);
        HttpClient client = factory.CreateBrowser();
        await client.AddToCartAsync(dozenId, 6);

        await PostCartAsync(client, "Update", dozenId, 2);

        (await client.GetStringAsync("/Cart")).Should().Contain("value=\"6\"");
    }

    [Test]
    public async Task HiddenProductsCannotBeAddedToTheCart()
    {
        using var factory = new StoreFactory();
        await factory.SeedProductAsync(); // the catalog only renders its add-to-cart form when something is on sale
        int hiddenId = await factory.SeedProductAsync("Secret roll", 500, hasPhotos: false, schedule: false);
        HttpClient client = factory.CreateBrowser();

        await client.AddToCartAsync(hiddenId, 1);

        (await client.GetStringAsync("/Cart")).Should().Contain("Your cart is empty");
    }

    [Test]
    public async Task TamperedCartCookieIsIgnored()
    {
        using var factory = new StoreFactory();
        int rollId = await factory.SeedProductAsync();
        HttpClient client = factory.CreateBrowser();
        using HttpResponseMessage added = await client.AddToCartAsync(rollId, 1);
        (await client.GetStringAsync("/Cart")).Should().Contain("Classic roll", "the untampered cookie works");
        string cookie = added.Headers.GetValues("Set-Cookie").Single(value => value.StartsWith("abk_cart="));
        int valueStart = cookie.IndexOf('=') + 1;
        char invalidCharacter = cookie[valueStart] == 'A' ? 'B' : 'A';
        string tampered = cookie[..valueStart] + invalidCharacter + cookie[(valueStart + 1)..cookie.IndexOf(';')];

        using HttpClient tamperedBrowser = factory.CreateBrowser();
        tamperedBrowser.DefaultRequestHeaders.Add("Cookie", tampered);

        (await tamperedBrowser.GetStringAsync("/Cart")).Should().Contain("Your cart is empty");
    }

    [Test]
    public async Task CheckoutWithoutANameOrEmailAsksForThemAndKeepsTheCart()
    {
        using var factory = new StoreFactory();
        int rollId = await factory.SeedProductAsync();
        HttpClient client = factory.CreateBrowser();
        await client.AddToCartAsync(rollId, 1);

        using HttpResponseMessage response = await client.CheckoutAsync();

        (await response.Content.ReadAsStringAsync()).Should().Contain("Enter your name.").And.Contain("Enter a full email address");
        (await factory.QueryDbAsync(db => db.Orders.CountAsync())).Should().Be(0);
        await client.RegisterAsync("customer@example.com");
        (await client.GetStringAsync("/Cart")).Should().Contain("Classic roll").And.Contain("Continue to checkout");
    }

    [Test]
    public async Task CheckoutPageIsNotForStrangers()
    {
        using var factory = new StoreFactory();

        using HttpResponseMessage response = await factory.CreateBrowser().GetAsync("/Checkout?orderId=1");

        response.Location().Should().Contain("/Identity/Account/Login");
    }

    [Test]
    public async Task CheckoutRejectsDatesThatAreNotOpenWithoutCreatingAnOrder()
    {
        using var factory = new StoreFactory();
        int rollId = await factory.SeedProductAsync();
        HttpClient client = factory.CreateBrowser();
        await client.RegisterAsync("customer@example.com");
        await client.AddToCartAsync(rollId, 1);

        using HttpResponseMessage response = await client.CheckoutAsync("2000-01-01");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync()).Should()
            .Contain("not currently open for orders")
            .And.Contain("facebook.com/p/Airbase-Bakery");
        (await factory.QueryDbAsync(db => db.Orders.CountAsync())).Should().Be(0);
    }

    [Test]
    public async Task CheckoutWithoutStripeConfiguredKeepsTheCartAndHoldsNoRolls()
    {
        using var factory = new StoreFactory();
        int rollId = await factory.SeedProductAsync();
        HttpClient client = factory.CreateBrowser();
        await client.RegisterAsync("customer@example.com");
        await client.AddToCartAsync(rollId, 2);

        using HttpResponseMessage response = await client.CheckoutAsync();

        (await response.Content.ReadAsStringAsync()).Should().Contain("Checkout is temporarily unavailable");
        Order order = await factory.QueryDbAsync(db => db.Orders.Include(o => o.Items).SingleAsync());
        order.PaymentStatus.Should().Be(PaymentStatuses.Expired);
        (await client.GetStringAsync("/Cart")).Should().Contain("Classic roll");
    }
}
