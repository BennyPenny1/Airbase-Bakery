using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Options;
using AirbaseBakery.Core.Services;
using AirbaseBakery.Tests.TestSupport;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using MsOptions = Microsoft.Extensions.Options.Options;

namespace AirbaseBakery.Tests;

/// <summary>
/// How verified Stripe events change orders, against a real migrated SQLite database. The HTTP endpoint around this
/// service is covered by <see cref="StripePaymentFlowTests"/>.
/// </summary>
[Category("Integration")]
[Category("Checkout")]
public class StripeWebhookTests
{
    private InMemoryStore store = null!;
    private TestClock clock = null!;
    private FakeEmail email = null!;

    [SetUp]
    public async Task SetUp()
    {
        store = await InMemoryStore.CreateAsync();
        clock = new TestClock(new DateTimeOffset(2030, 3, 30, 23, 30, 0, TimeSpan.Zero));
        email = new FakeEmail();
    }

    [TearDown]
    public async Task TearDown() => await store.DisposeAsync();

    private StripeWebhook Webhook(string? secret = FakeStripe.WebhookSecret)
    {
        var confirmations = new OrderConfirmationService(store.Db);
        return new(
            store.Db,
            MsOptions.Create(new StripeOptions { WebhookSecret = secret, }),
            clock,
            new OrderNotifications(
                store.Db,
                email,
                MsOptions.Create(new EmailOptions { Owner = "owner@example.com", }),
                clock,
                confirmations,
                new EmailBrand(store.Db, MsOptions.Create(new StripeOptions())),
                TestPlaces.For(store.Db), FakePhones.Off(store.Db),
                NullLogger<OrderNotifications>.Instance),
            confirmations,
            FakeStripe.Payments(),
            NullLogger<StripeWebhook>.Instance);
    }

    private async Task<Order> AddOrderAsync(string? intentId = null, int quantity = 2, bool isCustomOrder = false)
    {
        var order = new Order
        {
            CustomerId = "customer", StripePaymentIntentId = intentId, IsCustomOrder = isCustomOrder,
            Items = [new OrderItem { ProductName = "Roll", UnitPriceCents = 425, Quantity = quantity, },],
        };
        store.Db.Orders.Add(order);
        await store.Db.SaveChangesAsync();
        return order;
    }

    private Task HandleAsync(string payload) => Webhook().HandleAsync(StripePayloads.Parse(payload));

    [Test]
    public void SignatureForTheExactPayloadIsAccepted()
    {
        string payload = StripePayloads.PaymentIntentEvent("evt_1", "payment_intent.succeeded", "pi_1", 850);
        string signature = FakeStripe.Sign(payload, timestamp: clock.Now.ToUnixTimeSeconds());

        Webhook().Parse(payload, signature).Should().NotBeNull();
    }

    [Test]
    public void TamperedPayloadIsRejected()
    {
        string payload = StripePayloads.PaymentIntentEvent("evt_1", "payment_intent.succeeded", "pi_1", 850);
        string signature = FakeStripe.Sign(payload, timestamp: clock.Now.ToUnixTimeSeconds());

        Webhook().Parse(payload + " ", signature).Should().BeNull();
    }

    [Test]
    public void StaleSignatureIsRejected()
    {
        string payload = StripePayloads.PaymentIntentEvent("evt_1", "payment_intent.succeeded", "pi_1", 850);
        string signature = FakeStripe.Sign(payload, timestamp: clock.Now.ToUnixTimeSeconds() - 3600);

        Webhook().Parse(payload, signature).Should().BeNull("a captured request must not be replayable later");
    }

    [Test]
    public void NothingVerifiesWhenNoWebhookSecretIsConfigured()
    {
        string payload = StripePayloads.PaymentIntentEvent("evt_1", "payment_intent.succeeded", "pi_1", 850);
        string signature = FakeStripe.Sign(payload, timestamp: clock.Now.ToUnixTimeSeconds());

        Webhook(secret: null).Parse(payload, signature).Should().BeNull();
    }

    [Test]
    public async Task SuccessfulPaymentIntentMarksRegularOrderPaidWithoutSpammingOwnerAndNotifiesForCustomOrders()
    {
        Order regular = await AddOrderAsync(intentId: "pi_reg", isCustomOrder: false);
        await HandleAsync(StripePayloads.PaymentIntentEvent("evt_reg", "payment_intent.succeeded", "pi_reg", 850));

        regular.PaymentStatus.Should().Be(PaymentStatuses.Paid);
        email.Sent.Should().BeEmpty("regular pickup orders should not email the owner individually");

        Order custom = await AddOrderAsync(intentId: "pi_custom", isCustomOrder: true);
        await HandleAsync(StripePayloads.PaymentIntentEvent("evt_custom", "payment_intent.succeeded", "pi_custom", 850));

        custom.PaymentStatus.Should().Be(PaymentStatuses.Paid);
        email.Sent.Should().ContainSingle().Which.Subject.Should().Contain("Request paid: order");
    }

    [Test]
    public async Task RedeliveredEventIsProcessedOnce()
    {
        Order order = await AddOrderAsync(intentId: "pi_1", isCustomOrder: true);
        string payload = StripePayloads.PaymentIntentEvent("evt_1", "payment_intent.succeeded", "pi_1", 850);

        await HandleAsync(payload);
        await HandleAsync(payload);

        order.NotificationAttempts.Should().Be(1);
        email.Sent.Should().ContainSingle();
        (await store.Db.StripeEvents.CountAsync()).Should().Be(1);
    }

    [Test]
    public async Task IntentIsMatchedByOrderIdWhenItWasNotAttachedYet()
    {
        Order order = await AddOrderAsync();

        await HandleAsync(
            StripePayloads.PaymentIntentEvent(
                "evt_1",
                "payment_intent.succeeded",
                "pi_late",
                850,
                orderIdMetadata: order.Id));

        order.PaymentStatus.Should().Be(PaymentStatuses.Paid);
        order.StripePaymentIntentId.Should().Be("pi_late");
    }

    [TestCase(1, "usd", TestName = "PaymentOfTheWrongAmountIsRejected")]
    [TestCase(850, "eur", TestName = "PaymentInTheWrongCurrencyIsRejected")]
    public async Task MismatchedPaymentIsRejectedAndLeavesTheOrderPending(int amount, string currency)
    {
        Order order = await AddOrderAsync(intentId: "pi_1");

        await FluentActions
            .Awaiting(() => HandleAsync(
                StripePayloads.PaymentIntentEvent("evt_1", "payment_intent.succeeded", "pi_1", amount, currency)))
            .Should()
            .ThrowAsync<InvalidDataException>();

        order.PaymentStatus.Should().Be(PaymentStatuses.Pending);
        email.Sent.Should().BeEmpty();
    }

    [Test]
    public async Task FailedPaymentAttemptLeavesTheOrderPendingSoTheCustomerCanRetry()
    {
        Order order = await AddOrderAsync(intentId: "pi_1");

        await HandleAsync(StripePayloads.PaymentIntentEvent("evt_1", "payment_intent.payment_failed", "pi_1"));

        order.PaymentStatus.Should().Be(PaymentStatuses.Pending);
    }

    [Test]
    public async Task CancelledPaymentIntentExpiresAPendingOrder()
    {
        Order order = await AddOrderAsync(intentId: "pi_1");

        await HandleAsync(StripePayloads.PaymentIntentEvent("evt_1", "payment_intent.canceled", "pi_1"));

        order.PaymentStatus.Should().Be(PaymentStatuses.Expired);
    }

    [Test]
    public async Task CancellationNeverUnpaysAPaidOrder()
    {
        Order order = await AddOrderAsync(intentId: "pi_1");
        await HandleAsync(StripePayloads.PaymentIntentEvent("evt_1", "payment_intent.succeeded", "pi_1", 850));

        await HandleAsync(StripePayloads.PaymentIntentEvent("evt_2", "payment_intent.canceled", "pi_1"));

        order.PaymentStatus.Should().Be(PaymentStatuses.Paid);
    }

}
