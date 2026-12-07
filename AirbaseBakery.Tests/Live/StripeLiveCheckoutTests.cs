using System.Net;
using System.Text.RegularExpressions;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Options;
using AirbaseBakery.Core.Services;
using AirbaseBakery.Tests.TestSupport;
using AirbaseBakery.UI.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.EntityFrameworkCore;
using Stripe;
using MsOptions = Microsoft.Extensions.Options.Options;
using Order = AirbaseBakery.Core.Models.Order;

namespace AirbaseBakery.Tests;

/// <summary>
/// Opt-in checks against Stripe's test mode API. Set AIRBASE_STRIPE_TEST_SECRET_KEY to an sk_test_ key to run them;
/// Alternatively set AIRBASE_KEY_VAULT_TEST_URI to a vault holding Stripe--SecretKey (and optionally Stripe--PublishableKey).
/// Without either they are reported as ignored. No money moves; created PaymentIntents are cancelled afterwards.
/// The same flow is covered offline, against a fake Stripe, by <see cref="StripePaymentFlowTests"/>.
/// </summary>
[Category("Live")]
[Category("Stripe")]
public partial class StripeLiveCheckoutTests
{
    private const string KeyVariable = "AIRBASE_STRIPE_TEST_SECRET_KEY";
    private const string VaultVariable = "AIRBASE_KEY_VAULT_TEST_URI";
    private const string PublishableKeyVariable = "AIRBASE_STRIPE_TEST_PUBLISHABLE_KEY";

    private readonly List<string> createdIntents = [];
    private string? secretKey;
    private string? publishableKey;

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
                // Already cancelled or in a state that cannot be cancelled; tidying the test dashboard is best-effort.
            }
        }

        createdIntents.Clear();
    }

    private string LiveKey()
    {
        string? key = Environment.GetEnvironmentVariable(KeyVariable);
        if (string.IsNullOrWhiteSpace(key) &&
            Environment.GetEnvironmentVariable(VaultVariable) is { Length: > 0, } vaultUri)
        {
            WebApplicationBuilder builder = WebApplication.CreateBuilder();
            builder.Configuration.Sources.Clear();
            builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["KeyVault:Uri"] = vaultUri, });
            builder.AddAzureKeyVault();
            key = builder.Configuration["Stripe:SecretKey"];
            publishableKey = builder.Configuration["Stripe:PublishableKey"];
            if (string.IsNullOrWhiteSpace(key))
            {
                Assert.Fail($"Key Vault {vaultUri} has no Stripe--SecretKey secret.");
            }
        }
        if (string.IsNullOrWhiteSpace(key))
        {
            Assert.Ignore(
                $"Set {KeyVariable} to a Stripe test key (sk_test_...), or {VaultVariable} to a vault holding one, to opt into the live Stripe checks.");
        }

        key = key!.Trim();
        key.Should().StartWith("sk_test_", "live tests must never run against a live Stripe key");
        secretKey = key;
        return key;
    }

    private string PublishableKey() =>
        Environment.GetEnvironmentVariable(PublishableKeyVariable) is { Length: > 0, } key
            ? key
            : publishableKey is { Length: > 0, } vaultKey
                ? vaultKey
                : "pk_test_placeholder";

    [Test]
    public async Task PaymentIntentIsCreatedAtStripeAndIsIdempotent()
    {
        string key = LiveKey();
        var options = new StripeOptions
        {
            SecretKey = key, PublishableKey = PublishableKey(), WebhookSecret = FakeStripe.WebhookSecret,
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
        Dictionary<string, string?> settings = FakeStripe.Settings();
        settings["Stripe:SecretKey"] = key;
        settings["Stripe:PublishableKey"] = PublishableKey();
        using var factory = new StoreFactory(settings);
        int productId = await factory.SeedProductAsync();
        HttpClient client = factory.CreateBrowser();
        await client.RegisterAsync($"live-{Guid.NewGuid():N}@example.com");
        await client.AddToCartAsync(productId, 2);

        using HttpResponseMessage checkout = await client.CheckoutAsync();
        Order order = await factory.QueryDbAsync(db => db.Orders.SingleAsync());
        if (order.StripePaymentIntentId is { } intentId)
        {
            createdIntents.Add(intentId);
        }

        checkout.StatusCode.Should().Be(HttpStatusCode.Redirect, "a Stripe PaymentIntent should have been created");
        checkout.Location().Should().Be($"/Checkout?orderId={order.Id}");
        order.StripePaymentIntentId.Should().StartWith("pi_");

        string html = WebUtility.HtmlDecode(await client.GetStringAsync(checkout.Location()));
        html.Should().NotContain("temporarily unavailable").And.NotContain("could not be loaded");
        html.Should().MatchRegex(ClientSecretPattern().ToString());
        html.Should().Contain(order.StripePaymentIntentId + "_secret_");
    }

    [GeneratedRegex("pi_[A-Za-z0-9]+_secret_[A-Za-z0-9]+")]
    private static partial Regex ClientSecretPattern();
}
