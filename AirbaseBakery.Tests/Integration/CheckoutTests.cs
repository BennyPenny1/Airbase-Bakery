using System.Security.Cryptography;
using System.Text;
using AirbaseBakery.Core.Cart;
using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Email;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Options;
using AirbaseBakery.Core.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using MsOptions = Microsoft.Extensions.Options.Options;

namespace AirbaseBakery.Tests;

[Category("Integration")]
[Category("Checkout")]
public class CheckoutTests
{
    private sealed class Clock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2030, 3, 30, 23, 30, 0, TimeSpan.Zero);
    }

    private sealed class FakeEmail(bool fail = false) : IEmailDelivery
    {
        public List<EmailMessage> Sent { get; } = [];
        public bool Fail { get; set; } = fail;

        public Task SendAsync(EmailMessage message, CancellationToken cancellationToken = default)
        {
            if (Fail)
            {
                throw new InvalidOperationException("SMTP down");
            }

            Sent.Add(message);
            return Task.CompletedTask;
        }
    }

    private SqliteConnection connection = null!;
    private StoreDbContext db = null!;
    private readonly Clock clock = new();

    [SetUp]
    public async Task SetUp()
    {
        connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        db = new StoreDbContext(new DbContextOptionsBuilder<StoreDbContext>().UseSqlite(connection).Options);
        await db.Database.MigrateAsync();
    }

    [TearDown]
    public async Task TearDown()
    {
        await db.DisposeAsync();
        await connection.DisposeAsync();
    }

    private OrderNotifications Notifications(IEmailDelivery email, string? owner = "owner@example.com") =>
        new(
            db,
            email,
            MsOptions.Create(new EmailOptions { Owner = owner, }),
            clock,
            NullLogger<OrderNotifications>.Instance);

    private static Stripe.Event Event(string json) => Stripe.EventUtility.ParseEvent(json, false);

    private StripeWebhook Webhook(OrderNotifications notifications, string? secret = "secret") =>
        new(db, MsOptions.Create(new StripeOptions { WebhookSecret = secret, }), clock, notifications);

    [Test]
    public async Task PickupValidatesLondonDatesQuantitiesAndSnapshotsPricesAndCosts()
    {
        db.Products.AddRange(
            new Product { Name = "Roll", PriceCents = 425, UnitCostCents = 125, IsAvailable = true, },
            new Product { Name = "Hidden", IsAvailable = false, });
        db.BlockedDates.Add(new BlockedDate { Date = new DateOnly(2030, 4, 3), });
        await db.SaveChangesAsync();
        var service = new PickupOrders(db, new StoreCalendar(db, clock), new CartPricing(db), clock);
        // 23:30 UTC on 30 March 2030 is still 30 March in London (clocks go forward at 01:00 UTC on the 31st),
        // so three days' notice means 2 April at the earliest.
        await FluentActions
            .Awaiting(() => service.CreateAsync(
                "customer",
                new DateOnly(2030, 4, 1),
                new Dictionary<int, int> { [1] = 1, }))
            .Should()
            .ThrowAsync<ArgumentException>();
        await FluentActions
            .Awaiting(() => service.CreateAsync(
                "customer",
                new DateOnly(2030, 4, 3),
                new Dictionary<int, int> { [1] = 1, }))
            .Should()
            .ThrowAsync<ArgumentException>("3 April is blocked");
        await FluentActions
            .Awaiting(() => service.CreateAsync(
                "customer",
                new DateOnly(2030, 4, 4),
                new Dictionary<int, int> { [2] = 1, }))
            .Should()
            .ThrowAsync<ArgumentException>("hidden products can't be ordered");
        await FluentActions
            .Awaiting(() => service.CreateAsync(
                "customer",
                new DateOnly(2030, 4, 4),
                new Dictionary<int, int> { [1] = 101, }))
            .Should()
            .ThrowAsync<ArgumentException>();
        Order order = await service.CreateAsync(
            "customer",
            new DateOnly(2030, 4, 4),
            new Dictionary<int, int> { [1] = 2, });
        order.PaymentStatus.Should().Be(PaymentStatuses.Pending);
        order.Items.Should().ContainSingle().Which.UnitPriceCents.Should().Be(425);
        order.TotalCents.Should().Be(850);
        (await db.Products.FindAsync(1))!.UnitCostCents = 150;
        await db.SaveChangesAsync();
        (await db.OrderItems.AsNoTracking().SingleAsync()).UnitCostCents.Should().Be(125);
    }

    [Test]
    public async Task CartPricingUsesDatabasePricesAndFlagsUnavailableItems()
    {
        db.Products.AddRange(
            new Product { Name = "Roll", PriceCents = 425, IsAvailable = true, },
            new Product { Name = "Hidden", PriceCents = 100, IsAvailable = false, });
        await db.SaveChangesAsync();
        CartSummary summary =
            await new CartPricing(db).PriceAsync(new Dictionary<int, int> { [1] = 500, [2] = 1, [99] = 1, [-4] = 2, });
        summary.Lines.Should().ContainSingle().Which.Quantity.Should().Be(CartLimits.MaxQuantityPerProduct);
        summary.UnavailableProductIds.Should().BeEquivalentTo([2, 99,]);
        summary.TotalCents.Should().Be(42_500);
    }

    [Test]
    public async Task SignedEventsAreIdempotentAndNotificationFailureIsRetryable()
    {
        var order = new Order
        {
            CustomerId = "customer", StripeSessionId = "cs_test",
            Items = [new OrderItem { ProductName = "Roll", UnitPriceCents = 425, Quantity = 2, },]
        };
        db.Orders.Add(order);
        await db.SaveChangesAsync();
        var email = new FakeEmail(true);
        OrderNotifications notifications = Notifications(email);
        StripeWebhook webhook = Webhook(notifications);
        string payload =
            "{\"id\":\"evt_1\",\"type\":\"checkout.session.completed\",\"object\":\"event\",\"data\":{\"object\":{\"object\":\"checkout.session\",\"id\":\"cs_test\",\"payment_status\":\"paid\",\"currency\":\"usd\",\"amount_total\":850}}}";
        long timestamp = clock.GetUtcNow().ToUnixTimeSeconds();
        string signature = Convert.ToHexStringLower(
            HMACSHA256.HashData("secret"u8.ToArray(), Encoding.UTF8.GetBytes(timestamp + "." + payload)));
        webhook.Parse(payload, $"t={timestamp},v1={signature}").Should().NotBeNull();
        webhook.Parse(payload + " ", $"t={timestamp},v1={signature}").Should().BeNull();
        webhook.Parse(payload, $"t={timestamp - 3600},v1={signature}").Should().BeNull("stale signatures are rejected");

        await webhook.HandleAsync(Event(payload));
        await webhook.HandleAsync(Event(payload));
        order.PaymentStatus.Should().Be(PaymentStatuses.Paid);
        order.NotificationAttempts.Should().Be(1, "the duplicate event is ignored");
        order.NotificationError.Should().NotBeNull();

        email.Fail = false;
        await notifications.SendAsync(order.Id);
        order.NotificationAttempts.Should().Be(2);
        order.NotificationSentAt.Should().NotBeNull();
        email.Sent.Should().ContainSingle().Which.PlainText.Should().Contain("2 x Roll").And.Contain("$8.50");

        await webhook.HandleAsync(
            Event(
                "{\"id\":\"evt_2\",\"type\":\"checkout.session.expired\",\"object\":\"event\",\"data\":{\"object\":{\"object\":\"checkout.session\",\"id\":\"cs_test\"}}}"));
        order.PaymentStatus.Should().Be(PaymentStatuses.Paid, "a later expiry never un-pays an order");
        (await db.StripeEvents.CountAsync()).Should().Be(2);
    }

    [Test]
    public async Task AmountMismatchIsRejected()
    {
        db.Orders.Add(
            new Order
            {
                CustomerId = "customer", StripeSessionId = "cs_x",
                Items = [new OrderItem { ProductName = "Roll", UnitPriceCents = 425, Quantity = 1, },]
            });
        await db.SaveChangesAsync();
        StripeWebhook webhook = Webhook(Notifications(new FakeEmail()));
        await FluentActions.Awaiting(() => webhook.HandleAsync(
                Event(
                    "{\"id\":\"evt_m\",\"type\":\"checkout.session.completed\",\"object\":\"event\",\"data\":{\"object\":{\"object\":\"checkout.session\",\"id\":\"cs_x\",\"payment_status\":\"paid\",\"currency\":\"usd\",\"amount_total\":1}}}")))
            .Should()
            .ThrowAsync<InvalidDataException>();
    }

    [Test]
    public async Task PaymentIntentSuccessMarksTheMatchingOrderPaid()
    {
        var order = new Order
        {
            CustomerId = "customer", StripePaymentIntentId = "pi_test",
            Items = [new OrderItem { ProductName = "Roll", UnitPriceCents = 425, Quantity = 2, },]
        };
        db.Orders.Add(order);
        await db.SaveChangesAsync();
        StripeWebhook webhook = Webhook(Notifications(new FakeEmail()));
        string payload =
            "{\"id\":\"evt_pi\",\"type\":\"payment_intent.succeeded\",\"object\":\"event\",\"data\":{\"object\":{\"object\":\"payment_intent\",\"id\":\"pi_test\",\"amount\":850,\"amount_received\":850,\"currency\":\"usd\"}}}";

        await webhook.HandleAsync(Event(payload));
        await webhook.HandleAsync(Event(payload));

        order.PaymentStatus.Should().Be(PaymentStatuses.Paid);
        order.NotificationAttempts.Should().Be(1, "duplicate delivery must not process the same event twice");
    }

    [Test]
    public async Task PaymentIntentAmountMismatchIsRejected()
    {
        db.Orders.Add(
            new Order
            {
                CustomerId = "customer", StripePaymentIntentId = "pi_mismatch",
                Items = [new OrderItem { ProductName = "Roll", UnitPriceCents = 425, Quantity = 1, },]
            });
        await db.SaveChangesAsync();
        StripeWebhook webhook = Webhook(Notifications(new FakeEmail()));

        await FluentActions.Awaiting(() => webhook.HandleAsync(
                Event(
                    "{\"id\":\"evt_pi_mismatch\",\"type\":\"payment_intent.succeeded\",\"object\":\"event\",\"data\":{\"object\":{\"object\":\"payment_intent\",\"id\":\"pi_mismatch\",\"amount\":1,\"amount_received\":1,\"currency\":\"usd\"}}}")))
            .Should()
            .ThrowAsync<InvalidDataException>();
    }

    [Test]
    public async Task PaymentIntentFailureCanBeRetriedAndCancellationExpiresOrder()
    {
        var order = new Order
        {
            CustomerId = "customer", StripePaymentIntentId = "pi_cancel",
            Items = [new OrderItem { ProductName = "Roll", UnitPriceCents = 425, Quantity = 1, },]
        };
        db.Orders.Add(order);
        await db.SaveChangesAsync();
        StripeWebhook webhook = Webhook(Notifications(new FakeEmail()));

        await webhook.HandleAsync(
            Event(
                "{\"id\":\"evt_pi_failed\",\"type\":\"payment_intent.payment_failed\",\"object\":\"event\",\"data\":{\"object\":{\"object\":\"payment_intent\",\"id\":\"pi_cancel\"}}}"));
        order.PaymentStatus.Should().Be(PaymentStatuses.Pending, "the customer may retry this PaymentIntent");

        await webhook.HandleAsync(
            Event(
                "{\"id\":\"evt_pi_canceled\",\"type\":\"payment_intent.canceled\",\"object\":\"event\",\"data\":{\"object\":{\"object\":\"payment_intent\",\"id\":\"pi_cancel\"}}}"));
        order.PaymentStatus.Should().Be(PaymentStatuses.Expired);
    }

    [Test]
    public async Task UnpaidCancellationAndFailuresNeverMarkOrderPaid()
    {
        var order = new Order
        {
            CustomerId = "customer", StripeSessionId = "cs_cancel",
            Items = [new OrderItem { ProductName = "Roll", UnitPriceCents = 425, Quantity = 1, },]
        };
        db.Orders.Add(order);
        await db.SaveChangesAsync();
        StripeWebhook webhook = Webhook(Notifications(new FakeEmail()), null);
        await webhook.HandleAsync(
            Event(
                "{\"id\":\"evt_unpaid\",\"type\":\"checkout.session.completed\",\"object\":\"event\",\"data\":{\"object\":{\"object\":\"checkout.session\",\"id\":\"cs_cancel\",\"payment_status\":\"unpaid\"}}}"));
        order.PaymentStatus.Should().Be(PaymentStatuses.Pending);
        await webhook.HandleAsync(
            Event(
                "{\"id\":\"evt_expired\",\"type\":\"checkout.session.expired\",\"object\":\"event\",\"data\":{\"object\":{\"object\":\"checkout.session\",\"id\":\"cs_cancel\"}}}"));
        order.PaymentStatus.Should().Be(PaymentStatuses.Expired);
        order.NotificationAttempts.Should().Be(0);
        var failed = new Order { CustomerId = "customer", StripeSessionId = "cs_failed", };
        db.Orders.Add(failed);
        await db.SaveChangesAsync();
        await webhook.HandleAsync(
            Event(
                "{\"id\":\"evt_failed\",\"type\":\"checkout.session.async_payment_failed\",\"object\":\"event\",\"data\":{\"object\":{\"object\":\"checkout.session\",\"id\":\"cs_failed\"}}}"));
        failed.PaymentStatus.Should().Be(PaymentStatuses.Failed);
        webhook.Parse("{}", "t=1,v1=00").Should().BeNull("no secret configured means nothing verifies");
    }
}