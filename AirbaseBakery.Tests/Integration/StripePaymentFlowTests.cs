using System.Net;
using System.Text;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Services;
using AirbaseBakery.Tests.TestSupport;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AirbaseBakery.Tests;

/// <summary>
/// The payment flow through the real app and the real Stripe.net client, with only api.stripe.com faked
/// (<see cref="FakeStripe"/>). The opt-in checks against Stripe itself are in <see cref="StripeLiveCheckoutTests"/>.
/// </summary>
[Category("Integration")]
[Category("Checkout")]
public class StripePaymentFlowTests
{
    private const string WebhookPath = "/api/stripe/webhook";

    private static async Task<(HttpClient Client, int OrderId)> PlaceOrderAsync(
        StoreFactory factory,
        int productId,
        int quantity = 2)
    {
        HttpClient client = factory.CreateBrowser();
        await client.RegisterAsync($"customer-{Guid.NewGuid():N}@example.com");
        await client.AddToCartAsync(productId, quantity);
        using HttpResponseMessage checkout = await client.CheckoutAsync();
        checkout.StatusCode.Should().Be(HttpStatusCode.Redirect, "a PaymentIntent should have been created");
        checkout.Location().Should().StartWith("/Checkout?orderId=");
        return (client, int.Parse(checkout.Location()!["/Checkout?orderId=".Length..]));
    }


    [Test]
    public async Task StartingCheckoutAgainReplacesTheEarlierUnpaidOrder()
    {
        var stripe = FakeStripe.Accepting();
        using var factory = new StoreFactory(FakeStripe.Settings(), stripeHandler: stripe);
        int rollId = await factory.SeedProductAsync();
        await factory.WithDbAsync(async db =>
        {
            (await db.PickupDays.SingleAsync()).MaxTotalRolls = 2;
            await db.SaveChangesAsync();
        });
        (HttpClient client, int firstId) = await PlaceOrderAsync(factory, rollId);

        using HttpResponseMessage again = await client.CheckoutAsync();

        again.Location().Should().StartWith("/Checkout?orderId=", "the customer's own held rolls are still theirs");
        stripe.Intents["pi_fake_" + firstId].Status.Should().Be("canceled");
        List<Order> orders = await factory.QueryDbAsync(db => db.Orders.OrderBy(o => o.Id).ToListAsync());
        orders.Select(o => o.PaymentStatus).Should().Equal(PaymentStatuses.Expired, PaymentStatuses.Pending);
    }

    [Test]
    public async Task AbandonedCheckoutsReleaseTheirRollsUnlessTheyWereJustPaid()
    {
        var stripe = FakeStripe.Accepting();
        using var factory = new StoreFactory(FakeStripe.Settings(), stripeHandler: stripe);
        int rollId = await factory.SeedProductAsync();
        (HttpClient leaver, int abandoned) = await PlaceOrderAsync(factory, rollId);
        (await leaver.GetStringAsync("/Cart")).Should().NotContain("Your checkout timed out");
        (_, int paidAtStripe) = await PlaceOrderAsync(factory, rollId);
        (_, int recent) = await PlaceOrderAsync(factory, rollId);
        stripe.Intents["pi_fake_" + paidAtStripe].Status = "succeeded";
        await factory.WithDbAsync(async db =>
        {
            foreach (Order order in await db.Orders.Where(o => o.Id != recent).ToListAsync())
            {
                order.CreatedAt = DateTimeOffset.UtcNow.AddHours(-1);
            }

            await db.SaveChangesAsync();
        });

        using (IServiceScope scope = factory.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<CheckoutHolds>().ReleaseAbandonedAsync();
        }

        Dictionary<int, string> statuses = await factory.QueryDbAsync(db => db.Orders.ToDictionaryAsync(o => o.Id, o => o.PaymentStatus));
        statuses[abandoned].Should().Be(PaymentStatuses.Expired);
        statuses[paidAtStripe].Should().Be(PaymentStatuses.Pending, "letting go of rolls never decides that something is paid");
        statuses[recent].Should().Be(PaymentStatuses.Pending);
        (await leaver.GetStringAsync("/Cart")).Should().Contain("Your checkout timed out", "it says so where they'd start again");
    }

    private static async Task<HttpResponseMessage> PostWebhookAsync(
        HttpClient client,
        string payload,
        string? signature)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, WebhookPath)
        {
            Content = new StringContent(payload, Encoding.UTF8, "application/json"),
        };
        if (signature is not null)
        {
            request.Headers.Add("Stripe-Signature", signature);
        }

        return await client.SendAsync(request);
    }

    private static async Task SeedPendingOrderAsync(StoreFactory factory, string intentId)
    {
        await factory.WithDbAsync(async db =>
        {
            db.Orders.Add(
                new Order
                {
                    CustomerId = "customer", StripePaymentIntentId = intentId,
                    Items = [new OrderItem { ProductName = "Roll", UnitPriceCents = 425, Quantity = 2, },],
                });
            await db.SaveChangesAsync();
        });
    }

    [Test]
    public async Task CheckoutCreatesAPaymentIntentForTheServerPricedOrder()
    {
        var stripe = FakeStripe.Accepting();
        using var factory = new StoreFactory(FakeStripe.Settings(), stripeHandler: stripe);
        int productId = await factory.SeedProductAsync(priceCents: 425);

        (_, int orderId) = await PlaceOrderAsync(factory, productId, quantity: 2);

        FakeStripe.Call create = stripe.Calls.Should().ContainSingle(c => c.Method == HttpMethod.Post).Subject;
        create.Path.Should().Be("/v1/payment_intents");
        create.Form["amount"].Should().Be("850", "the amount is priced from the catalog, in cents");
        create.Form["currency"].Should().Be("usd");
        create.Form["metadata[order_id]"].Should().Be(orderId.ToString());
        Order order = await factory.QueryDbAsync(db => db.Orders.SingleAsync());
        create.IdempotencyKey.Should().Be($"pickup-order-{orderId}-{order.CreatedAt.UtcTicks}", "retries must not create a second intent");
        order.StripePaymentIntentId.Should().Be($"pi_fake_{orderId}");
        order.PaymentStatus.Should().Be(PaymentStatuses.Pending, "only the verified webhook marks an order paid");
    }

    [Test]
    public async Task CheckoutPageRendersTheClientSecretForTheCustomersOrder()
    {
        using var factory = new StoreFactory(FakeStripe.Settings(), stripeHandler: FakeStripe.Accepting());
        int productId = await factory.SeedProductAsync();
        (HttpClient client, int orderId) = await PlaceOrderAsync(factory, productId);

        string html = WebUtility.HtmlDecode(await client.GetStringAsync($"/Checkout?orderId={orderId}"));

        html.Should()
            .Contain($"pi_fake_{orderId}_secret_fake")
            .And.Contain(FakeStripe.PublishableKey)
            .And.NotContain("temporarily unavailable");
    }

    [Test]
    public async Task RejectedStripeKeyShowsFriendlyErrorAndStoresNoPaymentIntent()
    {
        using var factory = new StoreFactory(FakeStripe.Settings(), stripeHandler: FakeStripe.RejectingKey());
        int productId = await factory.SeedProductAsync();
        HttpClient client = factory.CreateBrowser();
        await client.RegisterAsync("customer@example.com");
        await client.AddToCartAsync(productId, 1);

        using HttpResponseMessage response = await client.CheckoutAsync();

        response.StatusCode.Should().Be(HttpStatusCode.OK, "the cart is shown again with an explanation");
        (await response.Content.ReadAsStringAsync()).Should().Contain("Checkout is temporarily unavailable");

        // Nothing was started, so nothing may be waiting for payment or holding rolls.
        (await factory.QueryDbAsync(db => db.Orders.CountAsync(o => o.PaymentStatus == PaymentStatuses.Pending))).Should().Be(0);
        Order order = await factory.QueryDbAsync(db => db.Orders.SingleAsync());
        order.StripePaymentIntentId.Should().BeNull();
    }

    [Test]
    public async Task CancelledPaymentIntentIsNotOfferedForPayment()
    {
        var stripe = FakeStripe.Accepting();
        using var factory = new StoreFactory(FakeStripe.Settings(), stripeHandler: stripe);
        int productId = await factory.SeedProductAsync();
        (HttpClient client, int orderId) = await PlaceOrderAsync(factory, productId);
        stripe.Intents.Values.Single().Status = "canceled";

        string html = await client.GetStringAsync($"/Checkout?orderId={orderId}");

        html.Should().Contain("no longer available").And.NotContain("_secret_");
    }

    [Test]
    public async Task AlreadyPaidPaymentIntentSendsTheCustomerToTheResultPage()
    {
        var stripe = FakeStripe.Accepting();
        using var factory = new StoreFactory(FakeStripe.Settings(), stripeHandler: stripe);
        int productId = await factory.SeedProductAsync();
        (HttpClient client, int orderId) = await PlaceOrderAsync(factory, productId);
        stripe.Intents.Values.Single().Status = "succeeded";

        using HttpResponseMessage response = await client.GetAsync($"/Checkout?orderId={orderId}");

        response.StatusCode.Should().Be(HttpStatusCode.Redirect);
        response.Location().Should().StartWith("/CheckoutResult");
    }

    [Test]
    public async Task CustomersCannotOpenAnotherCustomersCheckout()
    {
        using var factory = new StoreFactory(FakeStripe.Settings(), stripeHandler: FakeStripe.Accepting());
        int productId = await factory.SeedProductAsync();
        (_, int orderId) = await PlaceOrderAsync(factory, productId);
        HttpClient other = factory.CreateBrowser();
        await other.RegisterAsync("someone-else@example.com");

        using HttpResponseMessage response = await other.GetAsync($"/Checkout?orderId={orderId}");

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Test]
    public async Task SignedPaymentSucceededWebhookMarksTheOrderPaid()
    {
        using var factory = new StoreFactory(FakeStripe.Settings());
        await SeedPendingOrderAsync(factory, "pi_hook");
        string payload = StripePayloads.PaymentIntentEvent("evt_paid", "payment_intent.succeeded", "pi_hook", 850);

        using HttpResponseMessage response =
            await PostWebhookAsync(factory.CreateBrowser(), payload, FakeStripe.Sign(payload));

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await factory.QueryDbAsync(db => db.Orders.SingleAsync())).PaymentStatus.Should().Be(PaymentStatuses.Paid);
    }

    [TestCase(null, TestName = "WebhookWithoutSignatureIsRejected")]
    [TestCase("t=1,v1=00", TestName = "WebhookWithForgedSignatureIsRejected")]
    public async Task UnverifiedWebhookIsRejectedAndChangesNothing(string? signature)
    {
        using var factory = new StoreFactory(FakeStripe.Settings());
        await SeedPendingOrderAsync(factory, "pi_hook");
        string payload = StripePayloads.PaymentIntentEvent("evt_forged", "payment_intent.succeeded", "pi_hook", 850);

        using HttpResponseMessage response = await PostWebhookAsync(factory.CreateBrowser(), payload, signature);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await factory.QueryDbAsync(db => db.Orders.SingleAsync())).PaymentStatus.Should()
            .Be(PaymentStatuses.Pending);
    }

    [Test]
    public async Task SignedWebhookForTheWrongAmountIsRejectedAndLeavesTheOrderPending()
    {
        using var factory = new StoreFactory(FakeStripe.Settings());
        await SeedPendingOrderAsync(factory, "pi_hook");
        string payload = StripePayloads.PaymentIntentEvent("evt_short", "payment_intent.succeeded", "pi_hook", 1);

        using HttpResponseMessage response =
            await PostWebhookAsync(factory.CreateBrowser(), payload, FakeStripe.Sign(payload));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await factory.QueryDbAsync(db => db.Orders.SingleAsync())).PaymentStatus.Should()
            .Be(PaymentStatuses.Pending);
    }
}
