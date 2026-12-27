using AirbaseBakery.Core.Email;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Options;
using AirbaseBakery.Core.Services;
using AirbaseBakery.Tests.TestSupport;
using Microsoft.Extensions.Logging.Abstractions;
using MsOptions = Microsoft.Extensions.Options.Options;

namespace AirbaseBakery.Tests;

/// <summary>The owner is emailed about paid orders at least once, and failures stay visible and retryable.</summary>
[Category("Integration")]
[Category("Email")]
public class OrderNotificationTests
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

    private OrderNotifications Notifications(string? owner = "owner@example.com") =>
        new(
            store.Db,
            email,
            MsOptions.Create(new EmailOptions { Owner = owner, }),
            clock,
            new OrderConfirmationService(store.Db),
            new EmailBrand(store.Db, MsOptions.Create(new StripeOptions())),
            TestPlaces.For(store.Db), FakePhones.Off(store.Db),
            NullLogger<OrderNotifications>.Instance);

    private async Task<Order> AddOrderAsync(string paymentStatus = PaymentStatuses.Paid)
    {
        var order = new Order
        {
            CustomerId = "customer", IsCustomOrder = true, PaymentStatus = paymentStatus, PickupDate = new DateOnly(2030, 4, 4),
            Items = [new OrderItem { ProductName = "Roll", UnitPriceCents = 425, Quantity = 2, },],
        };
        store.Db.Orders.Add(order);
        await store.Db.SaveChangesAsync();
        return order;
    }

    [Test]
    public async Task PaidOrderEmailsTheOwnerItsItemsAndTotal()
    {
        Order order = await AddOrderAsync();

        await Notifications().SendAsync(order.Id);

        EmailMessage message = email.Sent.Should().ContainSingle().Subject;
        message.To.Should().Be("owner@example.com");
        message.Subject.Should().StartWith($"Request paid: order #{order.Id}");
        message.PlainText.Should().Contain("2 x Roll").And.Contain("$8.50").And.Contain("April 4, 2030");
        order.NotificationSentAt.Should().NotBeNull();
        order.NotificationError.Should().BeNull();
    }

    [Test]
    public async Task OrderIsNeverEmailedTwice()
    {
        Order order = await AddOrderAsync();
        OrderNotifications notifications = Notifications();

        await notifications.SendAsync(order.Id);
        await notifications.SendAsync(order.Id);

        email.Sent.Should().ContainSingle();
        order.NotificationAttempts.Should().Be(1);
    }

    [Test]
    public async Task UnpaidOrderIsNeverEmailed()
    {
        Order order = await AddOrderAsync(PaymentStatuses.Pending);

        await Notifications().SendAsync(order.Id);

        email.Sent.Should().BeEmpty();
        order.NotificationAttempts.Should().Be(0);
    }

    [Test]
    public async Task FailedDeliveryIsRecordedOnTheOrderAndCanBeRetried()
    {
        Order order = await AddOrderAsync();
        OrderNotifications notifications = Notifications();
        email.Fail = true;

        await notifications.SendAsync(order.Id);

        order.NotificationError.Should().NotBeNull();
        order.NotificationSentAt.Should().BeNull();
        order.NotificationAttempts.Should().Be(1);

        email.Fail = false;
        await notifications.SendAsync(order.Id);

        order.NotificationSentAt.Should().NotBeNull();
        order.NotificationError.Should().BeNull();
        order.NotificationAttempts.Should().Be(2);
        email.Sent.Should().ContainSingle();
    }

    [Test]
    public async Task MissingOwnerAddressIsRecordedAsAFailureInsteadOfThrowing()
    {
        Order order = await AddOrderAsync();

        await Notifications(owner: null).SendAsync(order.Id);

        email.Sent.Should().BeEmpty();
        order.NotificationError.Should().NotBeNull();
    }
}
