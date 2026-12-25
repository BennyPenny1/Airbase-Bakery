using AirbaseBakery.Core.Cart;
using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Email;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Options;
using AirbaseBakery.Core.Services;
using AirbaseBakery.Tests.TestSupport;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace AirbaseBakery.Tests;

[Category("Unit")]
public class StorefrontFeaturesTests
{
    private static (SqliteConnection Connection, StoreDbContext Db) CreateDb()
    {
        var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        DbContextOptions<StoreDbContext> options = new DbContextOptionsBuilder<StoreDbContext>()
            .UseSqlite(connection)
            .Options;
        var db = new StoreDbContext(options);
        db.Database.EnsureCreated();
        return (connection, db);
    }

    [Test]
    public async Task DailyOrderLimitClosesDateOncePaidOrdersReachMax()
    {
        (SqliteConnection connection, StoreDbContext db) = CreateDb();
        await using var _ = connection;
        await using var __ = db;

        var calendar = new StoreCalendar(db, TimeProvider.System);
        DateOnly targetDate = calendar.Today.AddDays(5);

        await calendar.SetMaxOrdersPerDayAsync(2);
        (await calendar.IsAvailableAsync(targetDate)).Should().BeTrue();

        db.Orders.AddRange(
            new Order { CustomerId = "c1", PickupDate = targetDate, PaymentStatus = PaymentStatuses.Paid, CreatedAt = DateTimeOffset.UtcNow },
            new Order { CustomerId = "c2", PickupDate = targetDate, PaymentStatus = PaymentStatuses.Pending, CreatedAt = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync();

        // 1 paid + 1 pending is still under the limit of 2 paid orders.
        (await calendar.IsAvailableAsync(targetDate)).Should().BeTrue();

        db.Orders.Add(new Order { CustomerId = "c3", PickupDate = targetDate, PaymentStatus = PaymentStatuses.Paid, CreatedAt = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync();

        (await calendar.IsAvailableAsync(targetDate)).Should().BeFalse();
        (await calendar.UpcomingFullDatesAsync()).Should().ContainSingle().Which.Should().Be(targetDate);
    }

    [Test]
    public async Task PausedOrdersRejectsCheckoutWithCustomMessage()
    {
        (SqliteConnection connection, StoreDbContext db) = CreateDb();
        await using var _ = connection;
        await using var __ = db;

        var calendar = new StoreCalendar(db, TimeProvider.System);
        var pricing = new CartPricing(db, calendar);
        var orders = new PickupOrders(db, calendar, pricing, TimeProvider.System);

        var product = new Product { Name = "Classic Roll", PriceCents = 450, IsAvailable = true, MinimumQuantity = 1 };
        db.Products.Add(product);
        await db.SaveChangesAsync();

        await calendar.SetOrderPauseAsync(true, "Away on vacation until Monday!");

        Func<Task> act = () => orders.CreateAsync(
            "customer-1",
            calendar.Today.AddDays(5),
            new Dictionary<int, int> { [product.Id] = 2 });

        await act.Should().ThrowAsync<ArgumentException>()
            .WithMessage("Away on vacation until Monday!");
    }

    [Test]
    public async Task PromoCodeAndCustomerNotesApplyToPickupOrder()
    {
        (SqliteConnection connection, StoreDbContext db) = CreateDb();
        await using var _ = connection;
        await using var __ = db;

        var calendar = new StoreCalendar(db, TimeProvider.System);
        var pricing = new CartPricing(db, calendar);
        var orders = new PickupOrders(db, calendar, pricing, TimeProvider.System);

        var product = new Product { Name = "Classic Roll", PriceCents = 500, IsAvailable = true, MinimumQuantity = 1 };
        db.PickupDays.Add(new PickupDay
        {
            Date = calendar.Today.AddDays(5),
            IsPublished = true,
            Items = [new PickupDayItem { Product = product, }],
        });
        db.PromoCodes.Add(new PromoCode
        {
            Code = "MILITARY20",
            PercentOff = 20,
            MaxUses = 1,
            IsActive = true,
            CreatedAt = DateTimeOffset.UtcNow
        });
        await db.SaveChangesAsync();

        Order order = await orders.CreateAsync(
            "customer-1",
            calendar.Today.AddDays(5),
            new Dictionary<int, int> { [product.Id] = 2 },
            customerNotes: "  Extra frosting on the side please  ",
            promoCode: "military20");

        order.SubtotalCents.Should().Be(1000);
        order.DiscountCents.Should().Be(200);
        order.TotalCents.Should().Be(800);
        order.PromoCode.Should().Be("MILITARY20");
        order.CustomerNotes.Should().Be("Extra frosting on the side please");

        // While someone is paying with the last use, nobody else can use it too.
        Func<Task> second = () => orders.CreateAsync(
            "customer-2",
            calendar.Today.AddDays(5),
            new Dictionary<int, int> { [product.Id] = 1 },
            customerNotes: null,
            promoCode: "MILITARY20");
        await second.Should().ThrowAsync<ArgumentException>().WithMessage("*usage limit*");

        // An abandoned checkout gives the use back.
        order.PaymentStatus = PaymentStatuses.Expired;
        await db.SaveChangesAsync();
        Order retry = await orders.CreateAsync(
            "customer-2",
            calendar.Today.AddDays(5),
            new Dictionary<int, int> { [product.Id] = 1 },
            customerNotes: null,
            promoCode: "MILITARY20");
        retry.PromoCode.Should().Be("MILITARY20");
        retry.PaymentStatus = PaymentStatuses.Expired;
        order.PaymentStatus = PaymentStatuses.Pending;
        await db.SaveChangesAsync();

        // Once the first order is confirmed paid via StripeWebhook, TimesUsed increments and blocks further use.
        await orders.AttachPaymentIntentAsync(order, "pi_promo_1");
        var confirmations = new OrderConfirmationService(db);
        var webhook = new StripeWebhook(
            db,
            Options.Create(new StripeOptions { WebhookSecret = FakeStripe.WebhookSecret }),
            TimeProvider.System,
            new OrderNotifications(
                db,
                new RecordingEmailDelivery([]),
                Options.Create(new EmailOptions { Owner = "owner@example.com" }),
                TimeProvider.System,
                confirmations,
                new EmailBrand(db, Options.Create(new StripeOptions())),
                TestPlaces.For(db),
                NullLogger<OrderNotifications>.Instance),
            confirmations);
        await webhook.HandleAsync(StripePayloads.Parse(
            StripePayloads.PaymentIntentEvent("evt_promo_1", "payment_intent.succeeded", "pi_promo_1", 800)));

        // Reload tracked promo code after ExecuteUpdateAsync.
        db.ChangeTracker.Clear();

        Func<Task> afterPaid = () => orders.CreateAsync(
            "customer-3",
            calendar.Today.AddDays(5),
            new Dictionary<int, int> { [product.Id] = 1 },
            customerNotes: null,
            promoCode: "MILITARY20");
        await afterPaid.Should().ThrowAsync<ArgumentException>()
            .WithMessage("*usage limit*");
    }

    [Test]
    public async Task ReadyForPickupSendsEmailWithPickupInstructions()
    {
        (SqliteConnection connection, StoreDbContext db) = CreateDb();
        await using var _ = connection;
        await using var __ = db;

        db.Users.Add(new IdentityUser { Id = "cust-1", UserName = "jane@example.com", Email = "jane@example.com" });
        db.PickupDays.Add(new PickupDay { Date = new DateOnly(2026, 12, 20), Location = "Elm Road", Instructions = "Porch pickup at 123 Main St." });
        var order = new Order
        {
            CustomerId = "cust-1",
            PickupDate = new DateOnly(2026, 12, 20),
            PaymentStatus = PaymentStatuses.Paid,
            CreatedAt = DateTimeOffset.UtcNow,
            Items = [new OrderItem { ProductName = "Classic Roll", Quantity = 6, UnitPriceCents = 500 }]
        };
        db.Orders.Add(order);
        await db.SaveChangesAsync();

        var sent = new List<EmailMessage>();
        var delivery = new RecordingEmailDelivery(sent);
        var notifications = new OrderNotifications(
            db,
            delivery,
            Options.Create(new EmailOptions { Owner = "owner@example.com" }),
            TimeProvider.System,
            new OrderConfirmationService(db),
            new EmailBrand(db, Options.Create(new StripeOptions())),
            TestPlaces.For(db),
            NullLogger<OrderNotifications>.Instance);

        bool result = await notifications.SendReadyForPickupAsync(order.Id);

        result.Should().BeTrue();
        sent.Should().ContainSingle();
        sent[0].To.Should().Be("jane@example.com");
        sent[0].Subject.Should().Contain($"#{order.Id}");
        sent[0].PlainText.Should().Contain("Porch pickup at 123 Main St.");
        sent[0].PlainText.Should().Contain("6 x Classic Roll");
    }

    private sealed class RecordingEmailDelivery(List<EmailMessage> sent) : IEmailDelivery
    {
        public Task SendAsync(EmailMessage message, CancellationToken cancellationToken = default)
        {
            sent.Add(message);
            return Task.CompletedTask;
        }
    }
}
