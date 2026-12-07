using System.Net;
using System.Text.RegularExpressions;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Options;
using AirbaseBakery.Core.Services;
using AirbaseBakery.Tests.TestSupport;
using Microsoft.EntityFrameworkCore;
using Stripe;
using MsOptions = Microsoft.Extensions.Options.Options;
using Order = AirbaseBakery.Core.Models.Order;
using Product = AirbaseBakery.Core.Models.Product;

namespace AirbaseBakery.Tests;

/// <summary>
/// Opt-in checks against Stripe's test mode API. Set AIRBASE_STRIPE_TEST_SECRET_KEY to an sk_test_ key to run them.
/// No money moves; created PaymentIntents are cancelled afterwards.
/// </summary>
[Category("Live")]
[Category("Stripe")]
public partial class StripeLiveCheckoutTests
{
    private const string KeyVariable = "AIRBASE_STRIPE_TEST_SECRET_KEY";
    private const string PublishableKeyVariable = "AIRBASE_STRIPE_TEST_PUBLISHABLE_KEY";
    private const string WebhookSecret = "whsec_live_test_placeholder";

    private readonly List<string> createdIntents = [];
    private string? secretKey;

    private sealed class PlainHttpClientFactory : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new();
    }

    [TearDown]
    public async Task TearDown()
    {
        if (secretKey is null)
        {
            return;
        }

        var service = new PaymentIntentService(new StripeClient(secretKey));
        foreach (string id in createdIntents)
        {
            try
            {
                await service.CancelAsync(id);
            }
            catch (StripeException)
            {
                // Already cancelled or in a state that cannot be cancelled; the test dashboard is only tidied best-effort.
            }
        }

        createdIntents.Clear();
    }

    private string LiveKey()
    {
        string? key = Environment.GetEnvironmentVariable(KeyVariable);
        if (string.IsNullOrWhiteSpace(key))
        {
            Assert.Ignore($"Set {KeyVariable} to a Stripe test key (sk_test_...) to opt into the live Stripe checks.");
        }

        key = key!.Trim();
        key.Should().StartWith("sk_test_", "live tests must never run against a live Stripe key");
        secretKey = key;
        return key;
    }

    private static string PublishableKey() =>
        Environment.GetEnvironmentVariable(PublishableKeyVariable) is { Length: > 0, } key
            ? key
            : "pk_test_placeholder";

    private static Dictionary<string, string?> StripeSettings(string key, string publishableKey) =>
        new()
        {
            ["Stripe:SecretKey"] = key,
            ["Stripe:PublishableKey"] = publishableKey,
            ["Stripe:WebhookSecret"] = WebhookSecret,
            ["Stripe:PublicOrigin"] = "https://localhost",
        };

    private static async Task<int> SeedProductAsync(StoreFactory factory)
    {
        int id = 0;
        await factory.WithDbAsync(async db =>
        {
            var roll = new Product { Name = "Classic roll", PriceCents = 425, IsAvailable = true, };
            db.Products.Add(roll);
            await db.SaveChangesAsync();
            id = roll.Id;
        });
        return id;
    }

    private static async Task<HttpResponseMessage> CheckoutFromCartAsync(HttpClient client, int productId)
    {
        await client.RegisterAsync($"live-{Guid.NewGuid():N}@example.com");
        await client.PostFormAsync(
            "/Catalog",
            new Dictionary<string, string>
            {
                ["productId"] = productId.ToString(), ["quantity"] = "2", ["returnUrl"] = "/Catalog",
            },
            "/Cart?handler=Add");
        return await client.PostFormAsync(
            "/Cart",
            new Dictionary<string, string> { ["PickupDate"] = "2099-01-01", },
            "/Cart?handler=Checkout");
    }

    [Test]
    public async Task PaymentIntentIsCreatedAtStripeAndIsIdempotent()
    {
        string key = LiveKey();
        var options = new StripeOptions
        {
            SecretKey = key, PublishableKey = PublishableKey(), WebhookSecret = WebhookSecret,
            PublicOrigin = "https://localhost",
        };
        var service = new StripePaymentIntents(
            new StripeClients(new PlainHttpClientFactory(), MsOptions.Create(options)),
            MsOptions.Create(options));
        // Idempotency keys live for 24 hours, so every run needs its own order id.
        int orderId = Random.Shared.Next(1_000_000, int.MaxValue);
        var order = new Order
        {
            Id = orderId,
            Items = [new OrderItem { ProductName = "Roll", UnitPriceCents = 425, Quantity = 2, },],
        };

        PaymentIntent first = await service.CreateAsync(order);
        createdIntents.Add(first.Id);

        first.Id.Should().StartWith("pi_");
        first.Amount.Should().Be(850);
        first.Currency.Should().Be("usd");
        first.Metadata.Should().ContainKey("order_id").WhoseValue.Should().Be(orderId.ToString());
        first.ClientSecret.Should().NotBeNullOrWhiteSpace();

        PaymentIntent second = await service.CreateAsync(order);
        second.Id.Should().Be(first.Id, "the idempotency key makes a repeat call return the same intent");

        PaymentIntent fetched = await service.GetAsync(first.Id);
        fetched.Id.Should().Be(first.Id);
    }

    [Test]
    public async Task CheckoutPageRendersRealClientSecretForCartOrder()
    {
        string key = LiveKey();
        using var factory = new StoreFactory(StripeSettings(key, PublishableKey()));
        int productId = await SeedProductAsync(factory);
        HttpClient client = factory.CreateBrowser();

        using HttpResponseMessage checkout = await CheckoutFromCartAsync(client, productId);
        Order order = await factory.QueryDbAsync(db => db.Orders.Include(o => o.Items).SingleAsync());
        if (order.StripePaymentIntentId is { } intentId)
        {
            createdIntents.Add(intentId);
        }

        checkout.StatusCode.Should().Be(HttpStatusCode.Redirect, "a Stripe PaymentIntent should have been created");
        checkout.Location().Should().Be($"/Checkout?orderId={order.Id}");
        order.StripePaymentIntentId.Should().StartWith("pi_");

        using HttpResponseMessage page = await client.GetAsync(checkout.Location());
        page.StatusCode.Should().Be(HttpStatusCode.OK);
        string html = await page.Content.ReadAsStringAsync();
        html.Should().NotContain("temporarily unavailable").And.NotContain("could not be loaded");
        WebUtility.HtmlDecode(html).Should().MatchRegex(ClientSecretPattern().ToString());
        WebUtility.HtmlDecode(html).Should().Contain(order.StripePaymentIntentId + "_secret_");
    }

    [Test]
    public async Task CheckoutShowsFriendlyErrorWhenStripeRejectsTheKey()
    {
        // Needs no real key, but does make a network call that Stripe rejects with 401.
        using var factory = new StoreFactory(StripeSettings("sk_test_invalid_key", "pk_test_placeholder"));
        int productId = await SeedProductAsync(factory);
        HttpClient client = factory.CreateBrowser();

        using HttpResponseMessage response = await CheckoutFromCartAsync(client, productId);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync()).Should().Contain("Checkout is temporarily unavailable");
        Order order = await factory.QueryDbAsync(db => db.Orders.SingleAsync());
        order.StripePaymentIntentId.Should().BeNull();
    }

    [GeneratedRegex("pi_[A-Za-z0-9]+_secret_[A-Za-z0-9]+")]
    private static partial Regex ClientSecretPattern();
}
