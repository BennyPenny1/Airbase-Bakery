using System.Net;
using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Email;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Options;
using AirbaseBakery.Core.Services;
using AirbaseBakery.Tests.TestSupport;
using AirbaseBakery.UI.Infrastructure;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.DependencyInjection;
using Serilog;
using Serilog.Core;
using Serilog.Events;

namespace AirbaseBakery.Tests;

/// <summary>Problems found by reading every money, date, email and account path before launch.</summary>
[Category("Integration")]
public class LaunchAuditTests
{
    private static readonly DateOnly Day = StoreFactory.OpenPickupDate;

    private static async Task RunAsync<T>(StoreFactory factory, Func<T, Task> action) where T : notnull
    {
        _ = factory.Services;
        using IServiceScope scope = factory.Services.CreateScope();
        await action(scope.ServiceProvider.GetRequiredService<T>());
    }

    private static Task RunTimerAsync(StoreFactory factory) =>
        new StoreTimer(
            factory.Services.GetRequiredService<IServiceScopeFactory>(),
            factory.Services.GetRequiredService<Microsoft.Extensions.Logging.ILogger<StoreTimer>>()).CheckClosedWindowsAsync();

    private static Order NewOrder(string status = PaymentStatuses.Paid, string? intent = null, DateOnly? day = null, params OrderItem[] items) => new()
    {
        CustomerId = "customer", PickupDate = day ?? Day, PaymentStatus = status, StripePaymentIntentId = intent, CreatedAt = DateTimeOffset.UtcNow,
        Items = items.Length > 0 ? [.. items] : [new OrderItem { ProductName = "Roll", Quantity = 2, UnitPriceCents = 500, UnitCostCents = 100 }]
    };

    private static async Task<int> AddAsync(StoreFactory factory, Order order)
    {
        await factory.WithDbAsync(async db =>
        {
            db.Orders.Add(order);
            await db.SaveChangesAsync();
        });
        return order.Id;
    }

    private static Task<Order> OrderAsync(StoreFactory factory, int id) => factory.QueryDbAsync(db => db.Orders.Include(o => o.Items).SingleAsync(o => o.Id == id));

    private static (StoreFactory Factory, FakeStripe Stripe, FakeEmail Email) Shop()
    {
        var stripe = FakeStripe.Accepting();
        var email = new FakeEmail();
        Dictionary<string, string?> settings = FakeStripe.Settings();
        settings["Email:Owner"] = "baker@example.com";
        return (new StoreFactory(settings, stripeHandler: stripe, emailDelivery: email), stripe, email);
    }

    private static void AddIntent(FakeStripe stripe, string id, int amount, string status = "succeeded") =>
        stripe.Intents[id] = new FakeStripe.Intent { Id = id, Amount = amount, OrderId = "0", Status = status };

    private static string Refunded(string eventId, string intent, int amount) => StripePayloads.RefundEvent(eventId, intent, amount);

    /// <summary>The money goes back, Stripe's answer is lost, and Stripe's own message comes first. Everyone still hears about it, once.</summary>
    [TestCase(true)]
    [TestCase(false)]
    public async Task RefundWithALostAnswerIsSettledOnceAndTellsBothSides(bool webhookComes)
    {
        (StoreFactory factory, FakeStripe stripe, FakeEmail email) = Shop();
        using StoreFactory running = factory;
        AddIntent(stripe, "pi_1", 1000);
        await factory.CreateBrowser().RegisterAsync("sam@example.com");
        Order order = NewOrder(intent: "pi_1");
        order.CustomerId = await factory.QueryDbAsync(db => db.Users.Where(u => u.Email == "sam@example.com").Select(u => u.Id).SingleAsync());
        int id = await AddAsync(factory, order);
        await factory.SeedProductAsync();
        await factory.WithDbAsync(db => db.PickupDays.ExecuteUpdateAsync(s => s.SetProperty(d => d.FreeRefundDeadlineDate, Day.AddDays(-3))));
        stripe.LoseRefundAnswers = true;

        await RunAsync<StripeRefunds>(factory, async refunds =>
        {
            RefundResult result = await refunds.RefundOrderAsync(id, StripeRefunds.ByCustomer, requestingCustomerId: order.CustomerId);
            result.Succeeded.Should().BeFalse();
            result.Message.Should().NotContain("nothing was refunded");
        });
        if (webhookComes)
        {
            await RunAsync<StripeWebhook>(factory, w => w.HandleAsync(StripePayloads.Parse(Refunded("evt_1", "pi_1", 1000))));
        }

        email.Sent.Clear();
        await factory.WithDbAsync(db => db.Orders.ExecuteUpdateAsync(s => s.SetProperty(o => o.RefundStartedAt, DateTimeOffset.UtcNow.AddHours(-1))));
        await RunTimerAsync(factory);
        await RunTimerAsync(factory);

        (await OrderAsync(factory, id)).PaymentStatus.Should().Be(PaymentStatuses.Refunded);
        stripe.Refunded["pi_1"].Should().Be(1000);
        email.Sent.Should().ContainSingle(m => m.To == "sam@example.com").Which.PlainText.Should().Contain("$10.00");
        email.Sent.Should().ContainSingle(m => m.To == "baker@example.com").Which.PlainText.Should().Contain("Don't bake");
    }

    [Test]
    public async Task DisputeWarningIsRetriedWhenEmailIsDown()
    {
        (StoreFactory factory, _, FakeEmail email) = Shop();
        using StoreFactory running = factory;
        await AddAsync(factory, NewOrder(intent: "pi_1"));
        const string dispute = """{"id":"evt_d","type":"charge.dispute.created","object":"event","data":{"object":{"object":"dispute","id":"dp_1","payment_intent":"pi_1","amount":1000}}}""";
        Task Deliver() => RunAsync<StripeWebhook>(factory, w => w.HandleAsync(StripePayloads.Parse(dispute)));

        email.Fail = true;
        await FluentActions.Awaiting(Deliver).Should().ThrowAsync<InvalidOperationException>("an error makes Stripe send it again");
        email.Fail = false;
        await Deliver();
        await Deliver();

        email.Sent.Should().ContainSingle(m => m.Subject.Contains("disputed"));
    }

    [TestCase("won", 1000, 0, 100, "You won")]
    [TestCase("warning_closed", 1000, 0, 100, "closed its question")]
    [TestCase("lost", 1000, 1000, 0, "You lost")]
    [TestCase("lost", 400, 400, 60, "You lost")]
    public async Task ADisputeOnlyTakesTheSaleAndPointsWhenTheBankTakesTheMoney(string status, int amount, int gone, int points, string subject)
    {
        (StoreFactory factory, _, FakeEmail email) = Shop();
        using StoreFactory running = factory;
        await factory.CreateBrowser().RegisterAsync("sam@example.com");
        Order order = NewOrder(intent: "pi_1");
        order.CustomerId = await factory.QueryDbAsync(db => db.Users.Where(u => u.Email == "sam@example.com").Select(u => u.Id).SingleAsync());
        order.PaidAt = DateTimeOffset.UtcNow;
        int id = await AddAsync(factory, order);
        await factory.WithDbAsync(async db =>
        {
            db.LoyaltyEntries.Add(new LoyaltyEntry { UserId = order.CustomerId, OrderId = id, Key = $"order:{id}", Points = 100, Rate = 10, Note = "Order", At = DateTimeOffset.UtcNow, SpendableOn = Day });
            await db.SaveChangesAsync();
        });
        Task<int> PointsAsync() => factory.QueryDbAsync(db => db.LoyaltyEntries.Where(e => e.OrderId == id).Select(e => e.Points).SingleAsync());
        Task Deliver(string eventId, string type, string state) =>
            RunAsync<StripeWebhook>(factory, w => w.HandleAsync(StripePayloads.Parse(StripePayloads.DisputeEvent(eventId, type, "pi_1", amount, state))));

        await Deliver("evt_open", "charge.dispute.created", "needs_response");
        (await PointsAsync()).Should().Be(100, "nobody has decided yet");
        (await OrderAsync(factory, id)).KeptCents.Should().Be(1000);

        email.Fail = true;
        await FluentActions.Awaiting(() => Deliver("evt_end", "charge.dispute.closed", status)).Should().ThrowAsync<InvalidOperationException>();
        email.Fail = false;
        await Deliver("evt_end", "charge.dispute.closed", status);
        await Deliver("evt_end", "charge.dispute.closed", status);

        Order after = await OrderAsync(factory, id);
        after.PaymentStatus.Should().Be(PaymentStatuses.Paid);
        after.RefundedCents.Should().Be(gone, "Stripe repeating itself must not take it twice");
        (await PointsAsync()).Should().Be(points);
        email.Sent.Should().ContainSingle(m => m.Subject.Contains(subject));
    }

    /// <summary>The owner calls off an order whose money the bank already took. Stripe has nothing left to send.</summary>
    [Test]
    public async Task AnOrderLostToADisputeCanStillBeCancelledWithoutPayingTwice()
    {
        (StoreFactory factory, FakeStripe stripe, FakeEmail email) = Shop();
        using StoreFactory running = factory;
        AddIntent(stripe, "pi_1", 1000);
        await factory.CreateBrowser().RegisterAsync("sam@example.com");
        Order order = NewOrder(intent: "pi_1");
        order.CustomerId = await factory.QueryDbAsync(db => db.Users.Where(u => u.Email == "sam@example.com").Select(u => u.Id).SingleAsync());
        int id = await AddAsync(factory, order);
        await RunAsync<StripeWebhook>(factory, w => w.HandleAsync(StripePayloads.Parse(StripePayloads.DisputeEvent("evt_1", "charge.dispute.closed", "pi_1", 1000, "lost"))));
        (await (await factory.CreateOwnerBrowserAsync()).GetStringAsync("/Owner/Orders?q=" + id)).Should().Contain("taken back by their bank");

        await RunAsync<StripeRefunds>(factory, async refunds =>
        {
            (await refunds.RefundOrderAsync(id, StripeRefunds.ByCustomer, requestingCustomerId: order.CustomerId)).Succeeded.Should().BeFalse();
            RefundResult result = await refunds.RefundOrderAsync(id, StripeRefunds.ByOwner);
            result.Succeeded.Should().BeTrue();
            result.Message.Should().Contain("already has their money back");
        });

        (await OrderAsync(factory, id)).PaymentStatus.Should().Be(PaymentStatuses.Refunded);
        stripe.Refunded.Should().BeEmpty();
        email.Sent.Should().ContainSingle(m => m.To == "sam@example.com").Which.PlainText.Should().Contain("Your bank already gave you the money back");
    }

    [TestCase("requires_payment_method", true)]
    [TestCase("succeeded", false)]
    public async Task DeletingAnAccountClosesItsOpenCheckoutFirst(string payment, bool deleted)
    {
        (StoreFactory factory, FakeStripe stripe, _) = Shop();
        using StoreFactory running = factory;
        AddIntent(stripe, "pi_1", 1000, payment);
        await factory.CreateBrowser().RegisterAsync("sam@example.com");
        Order order = NewOrder(PaymentStatuses.Pending, "pi_1");
        order.CustomerId = await factory.QueryDbAsync(db => db.Users.Where(u => u.Email == "sam@example.com").Select(u => u.Id).SingleAsync());
        int id = await AddAsync(factory, order);

        await RunAsync<IServiceProvider>(factory, async services =>
        {
            IdentityUser user = (await services.GetRequiredService<UserManager<IdentityUser>>().FindByEmailAsync("sam@example.com"))!;
            (await services.GetRequiredService<AccountData>().DeleteAsync(user)).Succeeded.Should().Be(deleted);
        });

        (await OrderAsync(factory, id)).PaymentStatus.Should().Be(deleted ? PaymentStatuses.Expired : PaymentStatuses.Pending);
        (await factory.QueryDbAsync(db => db.Users.AnyAsync(u => u.Email == "sam@example.com"))).Should().Be(!deleted);
    }

    [Test]
    public async Task ChangingToAnAddressAlreadyOnTheListStopsTheOldOne()
    {
        using var factory = new StoreFactory();
        await factory.CreateBrowser().RegisterAsync("old@example.com");
        await RunAsync<IServiceProvider>(factory, async services =>
        {
            await services.GetRequiredService<PickupBroadcastService>().SubscribeAsync("new@example.com");
            UserManager<IdentityUser> users = services.GetRequiredService<UserManager<IdentityUser>>();
            IdentityUser user = (await users.FindByEmailAsync("old@example.com"))!;
            string token = await users.GenerateChangeEmailTokenAsync(user, "new@example.com");
            (await services.GetRequiredService<AccountData>().ChangeEmailAsync(user, "new@example.com", token)).Succeeded.Should().BeTrue();
        });

        (await factory.QueryDbAsync(db => db.PickupSubscribers.Select(s => s.Email).ToListAsync())).Should().Equal("new@example.com");
    }

    [Test]
    public async Task PromoEmailThatRanOutCanGoToTheRest()
    {
        var email = new LimitedEmail(130);
        using var factory = new StoreFactory(emailDelivery: email);
        await factory.SeedProductAsync(); // an offer waits until something can be ordered
        await factory.WithDbAsync(async db =>
        {
            db.PickupSubscribers.AddRange(Enumerable.Range(1, 250).Select(i => new PickupSubscriber { Email = $"p{i}@example.com", UnsubscribeToken = $"t{i}" }));
            await db.SaveChangesAsync();
        });
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        await owner.PostFormAsync("/Owner/Promos", new Dictionary<string, string>
        {
            ["Input.Code"] = "ROLLS10", ["Input.DiscountType"] = "percent", ["Input.Value"] = "10", ["Input.SendEmail"] = "true"
        }, "/Owner/Promos?handler=Create");
        email.Sent.Should().HaveCount(130);
        (await owner.GetStringAsync("/Owner/Promos")).Should().Contain("Send to the rest");
        int id = await factory.QueryDbAsync(db => db.PromoCodes.Select(p => p.Id).SingleAsync());

        email.Limit = 1000;
        await owner.PostEmptyFormAsync("/Owner/Promos", $"/Owner/Promos?handler=SendRest&id={id}");
        await owner.PostEmptyFormAsync("/Owner/Promos", $"/Owner/Promos?handler=SendRest&id={id}");

        email.Sent.Should().OnlyHaveUniqueItems().And.HaveCount(250, "the owner has an account, but didn't sign up for emails");
    }

    [Test]
    public async Task CustomOnlyDayCountsItsOrdersAndLetsHerWriteToThem()
    {
        using var factory = new StoreFactory();
        await factory.SeedProductAsync();
        Order order = NewOrder(items: [new OrderItem { ProductName = "Party tray", Quantity = 24, UnitPriceCents = 500 }, new OrderItem { ProductName = "Fee", Quantity = 1, UnitPriceCents = 500, IsFee = true }]);
        order.IsCustomOrder = true;
        await AddAsync(factory, order);
        HttpClient owner = await factory.CreateOwnerBrowserAsync();

        (await owner.GetStringAsync("/Owner/PickupDates")).Should().Contain(">1 order</strong>").And.Contain("plus 24 in requests").And.Contain("Email people who ordered");
        (await owner.GetStringAsync("/Owner")).Should().Contain("1 order (1 custom)");
    }

    [Test]
    public async Task BakeWithAnOrderStillToBakeIsNotDeleted()
    {
        using var factory = new StoreFactory();
        int id = await factory.SeedProductAsync();
        await AddAsync(factory, NewOrder(items: [new OrderItem { ProductId = id, ProductName = "Classic roll", Quantity = 2, UnitPriceCents = 425 }]));
        HttpClient owner = await factory.CreateOwnerBrowserAsync();

        await owner.PostEmptyFormAsync("/Owner/Products", $"/Owner/Products?handler=Delete&id={id}");
        (await factory.QueryDbAsync(db => db.Products.AnyAsync(p => p.Id == id))).Should().BeTrue();

        await factory.WithDbAsync(db => db.Orders.ExecuteUpdateAsync(s => s.SetProperty(o => o.FulfillmentStatus, FulfillmentStatuses.Collected)));
        await owner.PostEmptyFormAsync("/Owner/Products", $"/Owner/Products?handler=Delete&id={id}");
        (await factory.QueryDbAsync(db => db.Products.AnyAsync(p => p.Id == id))).Should().BeFalse("it has been handed over");
    }

    [Test]
    public async Task SubscribersAreNotSentToAHiddenDate()
    {
        var email = new FakeEmail();
        using var factory = new StoreFactory(emailDelivery: email);
        await factory.SeedProductAsync();
        await factory.WithDbAsync(async db =>
        {
            db.PickupSubscribers.Add(new PickupSubscriber { Email = "sam@example.com", UnsubscribeToken = "t" });
            await db.SaveChangesAsync();
            await db.PickupDays.ExecuteUpdateAsync(s => s.SetProperty(d => d.IsPublished, false));
        });
        int dayId = await factory.QueryDbAsync(db => db.PickupDays.Select(d => d.Id).SingleAsync());
        HttpClient owner = await factory.CreateOwnerBrowserAsync();

        using HttpResponseMessage response = await owner.PostFormAsync("/Owner/Emails", new Dictionary<string, string>
        {
            ["Compose.Subject"] = "Open!", ["Compose.Headline"] = "Open!", ["Compose.MessageBody"] = "Orders are now open.",
            ["Compose.Audience"] = CampaignAudiences.Subscribers, ["Compose.PickupDayId"] = dayId.ToString()
        }, "/Owner/Emails?handler=SendCampaign");

        (await response.Content.ReadAsStringAsync()).Should().Contain("nobody can order for");
        email.Sent.Should().BeEmpty();
    }

    [Test]
    public async Task EveryCostTypedForAnOrderIsSaved()
    {
        using var factory = new StoreFactory();
        int id = await AddAsync(factory, NewOrder(items:
        [
            new OrderItem { ProductName = "A", Quantity = 1, UnitPriceCents = 500 }, new OrderItem { ProductName = "B", Quantity = 1, UnitPriceCents = 500, UnitCostCents = 90 },
            new OrderItem { ProductName = "Fee", Quantity = 1, UnitPriceCents = 500, IsFee = true }
        ]));
        List<OrderItem> items = (await OrderAsync(factory, id)).Items.OrderBy(i => i.Id).ToList();
        HttpClient owner = await factory.CreateOwnerBrowserAsync();

        await owner.PostFormAsync("/Owner/Orders", new Dictionary<string, string>
        {
            [$"costs[{items[0].Id}]"] = "2.22", [$"costs[{items[1].Id}]"] = "", [$"costs[{items[2].Id}]"] = "5"
        }, $"/Owner/Orders?handler=OrderCost&id={id}");

        (await OrderAsync(factory, id)).Items.OrderBy(i => i.Id).Select(i => i.UnitCostCents).Should().Equal(222, null, null);
    }

    [TestCase("25.42", "cups", "25 ½")]
    [TestCase("25", "cups", "25")]
    [TestCase("0.1", "tsp", "¼")]
    [TestCase("3.99", "tbsp", "4")]
    [TestCase("25.42", "oz", "25.42")]
    public void ShoppingListAmountsCanBeMeasured(string amount, string unit, string shown) =>
        AirbaseBakery.UI.Pages.Owner.PlannerModel.FormatToBuy(decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture), unit).Should().Be(shown);

    [Test]
    public async Task RefusedPromoCodeIsExplainedAtItsBoxAndOrdersNothing()
    {
        (StoreFactory factory, _, _) = Shop();
        using StoreFactory running = factory;
        int id = await factory.SeedProductAsync();
        HttpClient customer = factory.CreateBrowser();
        await customer.RegisterAsync("sam@example.com");
        await customer.AddToCartAsync(id, 2);

        using HttpResponseMessage response = await customer.PostFormAsync("/Cart",
            new Dictionary<string, string> { ["PickupDate"] = "2099-01-01", ["PromoCode"] = "NOPE" }, "/Cart?handler=Checkout");

        (await response.Content.ReadAsStringAsync()).Should().Contain("data-refused=\"true\"").And.Contain("That promo code is not valid.");
        (await factory.QueryDbAsync(db => db.Orders.AnyAsync())).Should().BeFalse();
    }

    /// <summary>They were told the refund is on its way, so the site has to keep trying or say that it failed.</summary>
    [TestCase(true)]
    [TestCase(false)]
    public async Task CustomerCancellationThatNeverReachedStripeIsRetried(bool stripeAgrees)
    {
        (StoreFactory factory, FakeStripe stripe, FakeEmail email) = Shop();
        using StoreFactory running = factory;
        AddIntent(stripe, "pi_1", 1000);
        stripe.RefuseRefunds = !stripeAgrees;
        await factory.CreateBrowser().RegisterAsync("sam@example.com");
        Order order = NewOrder(PaymentStatuses.Refunding, "pi_1");
        order.CustomerId = await factory.QueryDbAsync(db => db.Users.Where(u => u.Email == "sam@example.com").Select(u => u.Id).SingleAsync());
        order.RefundedBy = StripeRefunds.ByCustomer;
        order.CustomerConfirmationSentAt = order.NotificationSentAt = DateTimeOffset.UtcNow.AddDays(-1);
        order.RefundStartedAt = DateTimeOffset.UtcNow.AddHours(-1);
        order.RefundedAt = DateTimeOffset.UtcNow.AddHours(-1); // Stripe said it went back, and then it failed there
        int id = await AddAsync(factory, order);
        email.Sent.Clear();

        await RunTimerAsync(factory);
        await RunTimerAsync(factory);

        (await OrderAsync(factory, id)).PaymentStatus.Should().Be(stripeAgrees ? PaymentStatuses.Refunded : PaymentStatuses.Paid);
        email.Sent.Should().ContainSingle(m => m.To == "sam@example.com").Which.Subject.Should().Contain(stripeAgrees ? "Refund confirmation" : "didn't go through");
        email.Sent.Should().ContainSingle(m => m.To == "baker@example.com").Which.Subject.Should().Contain(stripeAgrees ? "was cancelled" : "the refund failed");
    }

    [Test]
    public async Task UnsettledRefundKeepsItsPlaceAndHoldsBackTheFinalCount()
    {
        (StoreFactory factory, _, FakeEmail email) = Shop();
        using StoreFactory running = factory;
        await factory.SeedProductAsync();
        int id = await AddAsync(factory, NewOrder(PaymentStatuses.Refunding, "pi_1"));
        int dayId = await factory.QueryDbAsync(db => db.PickupDays.Where(d => d.Date == Day).Select(d => d.Id).SingleAsync());
        await factory.WithDbAsync(db => db.PickupDays.ExecuteUpdateAsync(s => s.SetProperty(d => d.MaxTotalRolls, 1)));

        await RunAsync<PickupScheduleService>(factory, async schedule =>
            (await schedule.GetUpcomingPickupDaysAsync()).Single(d => d.PickupDay.Id == dayId).IsSoldOut.Should().BeTrue());
        await RunAsync<OrderNotifications>(factory, async n => (await n.SendPickupCutoffSummaryAsync(dayId, null)).Should().BeFalse());
        await factory.WithDbAsync(db => db.Orders.ExecuteUpdateAsync(s => s.SetProperty(o => o.PaymentStatus, PaymentStatuses.Paid)));
        await RunAsync<OrderNotifications>(factory, async n => (await n.SendPickupCutoffSummaryAsync(dayId, null)).Should().BeTrue());
        email.Sent.Should().ContainSingle(m => m.To == "baker@example.com");
        id.Should().BePositive();
    }

    [Test]
    public async Task PromoEmailToChosenCustomersSkipsPeopleWhoUnsubscribed()
    {
        var email = new FakeEmail();
        using var factory = new StoreFactory(emailDelivery: email);
        await factory.SeedProductAsync(); // an offer waits until something can be ordered
        await factory.CreateBrowser().RegisterAsync("sam@example.com");
        await factory.CreateBrowser().RegisterAsync("kim@example.com");
        await factory.WithDbAsync(async db =>
        {
            db.PickupSubscribers.RemoveRange(db.PickupSubscribers);
            db.PickupSubscribers.Add(new PickupSubscriber { Email = "sam@example.com", UnsubscribeToken = "t1", UnsubscribedAt = DateTimeOffset.UtcNow });
            db.PickupSubscribers.Add(new PickupSubscriber { Email = "kim@example.com", UnsubscribeToken = "t2" });
            await db.SaveChangesAsync();
        });
        List<string> ids = await factory.QueryDbAsync(db => db.Users.Where(u => u.Email == "sam@example.com" || u.Email == "kim@example.com").Select(u => u.Id).ToListAsync());
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        email.Sent.Clear();

        await owner.PostFormAsync("/Owner/Promos", new Dictionary<string, string>
        {
            ["Input.Code"] = "THANKS10", ["Input.DiscountType"] = "percent", ["Input.Value"] = "10", ["Input.SendEmail"] = "true",
            ["Input.RecipientUserIds[0]"] = ids[0], ["Input.RecipientUserIds[1]"] = ids[1]
        }, "/Owner/Promos?handler=Create");

        email.Sent.Should().ContainSingle().Which.To.Should().Be("kim@example.com");
        email.Sent[0].PlainText.Should().Contain("t2", "an offer needs a way to unsubscribe");
        (await owner.GetStringAsync("/Owner/Promos")).Should().Contain("they unsubscribed: sam@example.com");
    }

    [Test]
    public async Task UnfinishedAnnouncementIsNotSentOnAfterTheDateCloses()
    {
        var email = new LimitedEmail(1);
        using var factory = new StoreFactory(emailDelivery: email);
        await factory.SeedProductAsync();
        await factory.WithDbAsync(async db =>
        {
            db.PickupSubscribers.AddRange(Enumerable.Range(1, 3).Select(i => new PickupSubscriber { Email = $"p{i}@example.com", UnsubscribeToken = $"t{i}" }));
            await db.SaveChangesAsync();
        });
        int dayId = await factory.QueryDbAsync(db => db.PickupDays.Select(d => d.Id).FirstAsync());
        await RunAsync<PickupBroadcastService>(factory, b => b.SendCampaignAsync(new EmailDraft("Open!", "Open!", "Order now.", dayId, null, null, true, true), "https://x"));
        int id = await factory.QueryDbAsync(db => db.EmailCampaigns.Select(c => c.Id).SingleAsync());
        await factory.WithDbAsync(db => db.PickupDays.ExecuteUpdateAsync(s => s.SetProperty(d => d.OrdersClosedManually, true)));
        email.Limit = 1000;

        await RunAsync<PickupBroadcastService>(factory, async b => (await b.SendRestAsync(id, "https://x")).Should().BeNull());

        email.Sent.Should().HaveCount(1);
    }

    [Test]
    public async Task MovedRollsTellThePageSoTheTypedNoteFollows()
    {
        using var factory = new StoreFactory();
        int id = await factory.SeedProductAsync();
        await factory.WithDbAsync(async db =>
        {
            db.PickupDays.Add(new PickupDay { Date = Day.AddDays(7), IsPublished = true, PickupWindow = "9:00 AM - 11:00 AM", Items = [new PickupDayItem { ProductId = id }] });
            await db.SaveChangesAsync();
        });
        HttpClient customer = factory.CreateBrowser();
        await customer.AddToCartAsync(id, 2);
        await factory.WithDbAsync(db => db.PickupDays.Where(d => d.Date == Day).ExecuteUpdateAsync(s => s.SetProperty(d => d.OrdersClosedManually, true)));

        (await customer.GetStringAsync("/Cart")).Should().Contain("data-moved=\"2099-01-01 2099-01-08\"");
        (await customer.GetStringAsync("/Cart")).Should().NotContain("data-moved");
    }

    [Test]
    public async Task AppliedPromoStaysThroughEveryOtherChange()
    {
        using var factory = new StoreFactory();
        int id = await factory.SeedProductAsync();
        await factory.WithDbAsync(async db =>
        {
            db.PromoCodes.Add(new PromoCode { Code = "ROLLS10", PercentOff = 10, IsActive = true });
            await db.SaveChangesAsync();
        });
        HttpClient customer = factory.CreateBrowser();
        await customer.AddToCartAsync(id, 2);
        Task<HttpResponseMessage> Promo(string code) => customer.PostFormAsync("/Cart",
            new Dictionary<string, string> { ["PickupDate"] = "2099-01-01", ["PromoCode"] = code }, "/Cart?handler=Promo");
        const string discount = "Promo (ROLLS10)</span>";
        async Task<string> Cart() => System.Text.RegularExpressions.Regex.Replace(await customer.GetStringAsync("/Cart"), " b-[a-z0-9]+", "");

        (await Promo("rolls10")).Dispose();
        (await Cart()).Should().Contain(discount).And.Contain("value=\"ROLLS10\"");
        await customer.PostFormAsync("/Cart", new Dictionary<string, string> { ["pickupDate"] = "2099-01-01", ["productId"] = id.ToString(), ["quantity"] = "3" }, "/Cart?handler=Update");
        (await Cart()).Should().Contain(discount);

        await factory.WithDbAsync(db => db.PromoCodes.ExecuteUpdateAsync(s => s.SetProperty(p => p.IsActive, false)));
        (await Cart()).Should().NotContain(discount).And.Contain("That promo code is not valid.");
        (await Cart()).Should().NotContain("That promo code is not valid.", "it is said once");
    }

    [TestCase("9:00 AM – 11:00 AM", "DTSTART:20990101T090000", "DTEND:20990101T110000")]
    [TestCase("after lunch", "DTSTART;VALUE=DATE:20990101", "pickup\\, after lunch")]
    public void CalendarEntryHasTheHoursAndThePlace(string hours, string start, string other)
    {
        Order order = NewOrder();
        string ics = CalendarFeed.BuildPickup(order, new PickupPlace(hours, "12 Elm Road, base housing", "Park by the steps."), "https://a.example/o/1", DateTimeOffset.UtcNow);
        ics.Should().Contain(start).And.Contain(other).And.Contain("LOCATION:12 Elm Road\\, base housing");
        ics = ics.Replace("\r\n ", string.Empty);
        ics.Should().Contain("Park by the steps.").And.Contain("https://a.example/o/1");
        ics.Split("12 Elm Road").Should().HaveCount(2, "the address is said once");
        Uri.UnescapeDataString(CalendarFeed.GooglePickupUrl(order, new PickupPlace(hours, "12 Elm Road", "Park by the steps."), "https://a.example/o/1", null))
            .Should().Contain("Park by the steps.").And.Contain("https://a.example/o/1").And.Contain("location=12 Elm Road");
    }

    [Test]
    public async Task SomeoneElsesOrderLooksLikeNoOrder()
    {
        using var factory = new StoreFactory();
        int id = await AddAsync(factory, NewOrder());
        HttpClient customer = factory.CreateBrowser();
        await customer.RegisterAsync("sam@example.com");
        using HttpResponseMessage response = await customer.GetAsync($"/Orders/Confirmation/{id}");
        response.StatusCode.Should().Be(System.Net.HttpStatusCode.NotFound);
    }

    [Test]
    public async Task PromoMailingCutShortByARestartCanBeFinishedOnce()
    {
        var email = new FakeEmail();
        using var factory = new StoreFactory(emailDelivery: email);
        await factory.SeedProductAsync(); // a code only goes out while something can be ordered
        await factory.WithDbAsync(async db =>
        {
            db.PickupSubscribers.AddRange(Enumerable.Range(1, 5).Select(i => new PickupSubscriber { Email = $"p{i}@example.com", UnsubscribeToken = $"t{i}" }));
            db.PromoCodes.Add(new PromoCode
            {
                Code = "ROLLS10", PercentOff = 10, EmailSubject = "Hi", EmailBody = "Ten off", EmailsUnsent = 4, EmailSendingAt = DateTimeOffset.UtcNow,
                EmailDeliveries = [new PromoEmailDelivery { Email = "p1@example.com" }]
            });
            await db.SaveChangesAsync();
        });
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        int id = await factory.QueryDbAsync(db => db.PromoCodes.Select(p => p.Id).SingleAsync());
        Task Rest() => owner.PostEmptyFormAsync("/Owner/Promos", $"/Owner/Promos?handler=SendRest&id={id}");

        await Rest();
        email.Sent.Should().BeEmpty("it may still be going out");
        await factory.WithDbAsync(db => db.PromoCodes.ExecuteUpdateAsync(s => s.SetProperty(p => p.EmailSendingAt, DateTimeOffset.UtcNow.AddHours(-1))));
        await Rest();
        await Rest();

        email.Sent.Select(m => m.To).Where(t => t.StartsWith('p')).Should().BeEquivalentTo("p2@example.com", "p3@example.com", "p4@example.com", "p5@example.com");
    }

    [Test]
    public async Task OldRequestsAndDeletedAccountsLeaveNoMessagesOrAddressesBehind()
    {
        using var factory = new StoreFactory();
        await factory.CreateBrowser().RegisterAsync("sam@example.com");
        await factory.WithDbAsync(async db =>
        {
            db.Conversations.Add(new Conversation
            {
                Token = "t", Name = "Guest", Email = "guest@example.com", Topic = "Cake",
                CustomRequest = new CustomRequest { Name = "Guest", Email = "guest@example.com", Description = "Cake", CreatedAt = DateTimeOffset.UtcNow.AddMonths(-13) }
            });
            db.PromoCodes.Add(new PromoCode { Code = "A", PercentOff = 10, EmailDeliveries = [new PromoEmailDelivery { Email = "Sam@example.com" }] });
            await db.SaveChangesAsync();
        });

        await RunAsync<IServiceProvider>(factory, async services =>
        {
            AccountData data = services.GetRequiredService<AccountData>();
            await data.RemoveOldRequestsAsync();
            IdentityUser user = (await services.GetRequiredService<UserManager<IdentityUser>>().FindByEmailAsync("sam@example.com"))!;
            (await data.DeleteAsync(user)).Succeeded.Should().BeTrue();
        });

        (await factory.QueryDbAsync(db => db.CustomRequests.AnyAsync())).Should().BeFalse();
        (await factory.QueryDbAsync(db => db.Conversations.AnyAsync())).Should().BeFalse();
        (await factory.QueryDbAsync(db => db.Set<PromoEmailDelivery>().AnyAsync())).Should().BeFalse();
    }

    [TestCase(true, PaymentStatuses.Refunded)]
    [TestCase(false, PaymentStatuses.Paid)]
    public async Task InterruptedRefundIsSettledByAskingStripe(bool moneyWentBack, string expected)
    {
        (StoreFactory factory, FakeStripe stripe, _) = Shop();
        using StoreFactory running = factory;
        AddIntent(stripe, "pi_1", 1000);
        if (moneyWentBack)
        {
            stripe.Refunded["pi_1"] = 1000;
        }

        Order order = NewOrder(PaymentStatuses.Refunding, "pi_1");
        order.RefundStartedAt = DateTimeOffset.UtcNow.AddHours(-1);
        int id = await AddAsync(factory, order);

        await RunTimerAsync(factory);

        (await OrderAsync(factory, id)).PaymentStatus.Should().Be(expected);
    }

    [Test]
    public async Task PaidOrderIsConfirmedEvenWhenTheWebhookNeverComes()
    {
        (StoreFactory factory, FakeStripe stripe, _) = Shop();
        using StoreFactory running = factory;
        AddIntent(stripe, "pi_1", 1000);
        Order order = NewOrder(PaymentStatuses.Pending, "pi_1");
        order.CreatedAt = DateTimeOffset.UtcNow.AddHours(-1);
        int id = await AddAsync(factory, order);

        await RunTimerAsync(factory);
        await RunTimerAsync(factory);

        Order saved = await OrderAsync(factory, id);
        saved.PaymentStatus.Should().Be(PaymentStatuses.Paid);
        saved.PaidAt.Should().NotBeNull();
        saved.ConfirmationCode.Should().NotBeNullOrEmpty();
    }

    [Test]
    public async Task PaymentFromSomewhereElseIsAcknowledged()
    {
        (StoreFactory factory, _, _) = Shop();
        using StoreFactory running = factory;
        await RunAsync<StripeWebhook>(factory, webhook =>
            webhook.HandleAsync(StripePayloads.Parse(StripePayloads.PaymentIntentEvent("evt_1", "payment_intent.succeeded", "pi_link", 2000))));
    }

    [Test]
    public async Task PartRefundInStripeLowersSalesAndTheRestCanStillGoBack()
    {
        (StoreFactory factory, FakeStripe stripe, _) = Shop();
        using StoreFactory running = factory;
        AddIntent(stripe, "pi_1", 1000);
        stripe.Refunded["pi_1"] = 300;
        int id = await AddAsync(factory, NewOrder(intent: "pi_1"));

        await RunAsync<StripeWebhook>(factory, webhook => webhook.HandleAsync(StripePayloads.Parse(
            StripePayloads.RefundEvent("evt_1", "pi_1", 300).Replace("\"refunded\":true", "\"refunded\":false"))));

        Order order = await OrderAsync(factory, id);
        order.PaymentStatus.Should().Be(PaymentStatuses.Paid);
        order.KeptCents.Should().Be(700);
        await RunAsync<StripeRefunds>(factory, async refunds => (await refunds.RefundOrderAsync(id, StripeRefunds.ByOwner)).Message.Should().Contain("$7.00"));
        stripe.Refunded["pi_1"].Should().Be(1000);
    }

    [Test]
    public async Task FeeIsIncomeButNotARollOrAMissingCostAndDiscountsAreSharedOut()
    {
        using var factory = new StoreFactory();
        Order order = NewOrder(items:
        [
            new OrderItem { ProductName = "Party roll", Quantity = 12, UnitPriceCents = 500, UnitCostCents = 100 },
            new OrderItem { ProductName = "Service fee", Quantity = 1, UnitPriceCents = 2000, IsFee = true }
        ]);
        order.DiscountCents = 800;
        await AddAsync(factory, order);
        HttpClient owner = await factory.CreateOwnerBrowserAsync();

        string page = await owner.GetStringAsync("/Owner/Financials");

        page.Should().NotContain("missing what they cost to make").And.Contain("$72.00").And.Contain("$54.00", "the rolls carry their share of the discount");
    }

    [Test]
    public async Task FinalCountWaitsForPeopleStillPayingAndComesAgainAfterReopening()
    {
        (StoreFactory factory, _, FakeEmail email) = Shop();
        using StoreFactory running = factory;
        await factory.SeedProductAsync();
        int paying = await AddAsync(factory, NewOrder(PaymentStatuses.Pending));
        int dayId = await factory.QueryDbAsync(db => db.PickupDays.Select(d => d.Id).SingleAsync());
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        int Counts() => email.Sent.Count(m => m.Subject.StartsWith("Orders closed"));
        Task Press(bool closed) => owner.PostEmptyFormAsync("/Owner/PickupDates", $"/Owner/PickupDates?handler=ToggleOrdersClosed&id={dayId}&closed={closed}");

        await Press(true);
        await Press(true);
        Counts().Should().Be(0);
        (await owner.GetStringAsync("/Owner/PickupDates")).Should().Contain("still paying");
        await factory.WithDbAsync(db => db.Orders.Where(o => o.Id == paying).ExecuteUpdateAsync(s => s.SetProperty(o => o.PaymentStatus, PaymentStatuses.Paid)));

        // The timer only looks at days that are close, and this one is far away on purpose, so ask for it directly.
        await RunAsync<OrderNotifications>(factory, n => n.SendPickupCutoffSummaryAsync(dayId));
        Counts().Should().Be(1);
        await Press(false);
        await Press(true);
        Counts().Should().Be(2);
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task DateIsNotDeletedWhileSomeoneCanStillPay(bool custom)
    {
        using var factory = new StoreFactory();
        await factory.SeedProductAsync();
        Order order = NewOrder(PaymentStatuses.Pending);
        order.IsCustomOrder = custom;
        await AddAsync(factory, order);
        int dayId = await factory.QueryDbAsync(db => db.PickupDays.Select(d => d.Id).SingleAsync());
        HttpClient owner = await factory.CreateOwnerBrowserAsync();

        await owner.PostEmptyFormAsync("/Owner/PickupDates", $"/Owner/PickupDates?handler=Delete&id={dayId}");

        (await factory.QueryDbAsync(db => db.PickupDays.CountAsync())).Should().Be(1);
    }

    [Test]
    public async Task DayOffIsNotOfferedToCustomers()
    {
        using var factory = new StoreFactory();
        await factory.SeedProductAsync("Day off roll");
        await factory.WithDbAsync(async db =>
        {
            db.BlockedDates.Add(new BlockedDate { Date = Day });
            await db.SaveChangesAsync();
        });

        await RunAsync<PickupScheduleService>(factory, async schedule =>
        {
            (await schedule.GetUpcomingPickupDaysAsync()).Should().BeEmpty();
            (await schedule.GetUpcomingPickupDaysAsync(includeUnpublished: true)).Should().ContainSingle("the owner still sees it");
        });
    }

    [Test]
    public async Task LeftoversBelowTheSmallestOrderAreSoldOut()
    {
        using var factory = new StoreFactory();
        int id = await factory.SeedProductAsync(minimumQuantity: 4);
        await factory.WithDbAsync(db => db.PickupDayItems.ExecuteUpdateAsync(s => s.SetProperty(i => i.StockLimit, 6)));
        await AddAsync(factory, NewOrder(items: [new OrderItem { ProductId = id, ProductName = "Classic roll", Quantity = 4, UnitPriceCents = 425 }]));

        await RunAsync<PickupScheduleService>(factory, async schedule =>
            (await schedule.GetPickupDayAsync(Day))!.Items.Single().IsSoldOut.Should().BeTrue("2 are left and nobody can buy fewer than 4"));
    }

    [Test]
    public async Task BakeInACustomRequestIsNotDeletedAndSaysWhy()
    {
        using var factory = new StoreFactory();
        int id = await factory.SeedProductAsync();
        await factory.WithDbAsync(async db =>
        {
            db.CustomRequests.Add(new CustomRequest { Name = "Sam", Email = "sam@example.com", RequestedItems = [new CustomRequestItem { ProductId = id, Quantity = 1 }] });
            await db.SaveChangesAsync();
        });
        HttpClient owner = await factory.CreateOwnerBrowserAsync();

        using HttpResponseMessage response = await owner.PostEmptyFormAsync("/Owner/Products", $"/Owner/Products?handler=Delete&id={id}");

        response.StatusCode.Should().Be(HttpStatusCode.Redirect);
        (await owner.GetStringAsync("/Owner/Products")).Should().Contain("Archive it instead");
    }

    [Test]
    public async Task MessageSentAgainAfterAFailedEmailReallyGoesOut()
    {
        (StoreFactory factory, _, FakeEmail email) = Shop();
        using StoreFactory running = factory;
        await RunAsync<IServiceProvider>(factory, async services =>
        {
            StoreDbContext db = services.GetRequiredService<StoreDbContext>();
            Conversations conversations = services.GetRequiredService<Conversations>();
            var talk = new Conversation { Name = "Sam", Email = "sam@example.com", Topic = "Question", Token = "t" };
            db.Conversations.Add(talk);
            await db.SaveChangesAsync();

            email.Fail = true;
            (await conversations.FromBakeryAsync(talk, "Yes, I can!", "https://x")).Should().BeFalse();
            email.Fail = false;
            (await conversations.FromBakeryAsync(talk, "Yes, I can!", "https://x")).Should().BeTrue();
            (await conversations.FromBakeryAsync(talk, "Yes, I can!", "https://x")).Should().BeTrue();

            email.Sent.Should().ContainSingle(m => m.To == "sam@example.com");
            (await db.ConversationMessages.CountAsync()).Should().Be(1);
        });
    }

    private sealed class LimitedEmail(int limit) : IEmailDelivery
    {
        public int Limit { get; set; } = limit;
        public List<string> Sent { get; } = [];

        public Task SendAsync(EmailMessage message, CancellationToken cancellationToken = default)
        {
            if (Sent.Count >= Limit)
            {
                throw new EmailDeliveryException("Today's limit is used up.");
            }

            Sent.Add(message.To);
            return Task.CompletedTask;
        }
    }

    [Test]
    public async Task MailingThatRanOutOfEmailsCanBeFinishedAndIsNeverSentTwice()
    {
        var email = new LimitedEmail(120);
        using var factory = new StoreFactory(emailDelivery: email);
        await factory.WithDbAsync(async db =>
        {
            db.PickupSubscribers.AddRange(Enumerable.Range(1, 250).Select(i => new PickupSubscriber { Email = $"p{i}@example.com", UnsubscribeToken = $"t{i}" }));
            await db.SaveChangesAsync();
        });
        var draft = new EmailDraft("Rolls!", "Rolls!", "Come and get them.", null, null, null, true, true, CampaignAudiences.Subscribers);

        int id = 0;
        await RunAsync<PickupBroadcastService>(factory, async broadcast =>
        {
            CampaignSendResult first = await broadcast.SendCampaignAsync(draft, "https://x");
            id = first.Campaign.Id;
            first.Campaign.SentCount.Should().Be(120);
            (await broadcast.SendCampaignAsync(draft, "https://x")).AlreadySent.Should().BeTrue("it was pressed twice");
        });
        email.Limit = 200;
        await RunAsync<PickupBroadcastService>(factory, b => b.SendRestAsync(id, "https://x"));
        (await factory.QueryDbAsync(db => db.EmailCampaigns.Select(c => c.Status).SingleAsync())).Should().Be(CampaignStatuses.PartialFailure);
        email.Limit = 1000;
        await RunAsync<PickupBroadcastService>(factory, async broadcast =>
        {
            CampaignSendResult? rest = await broadcast.SendRestAsync(id, "https://x");
            rest!.Campaign.Status.Should().Be(CampaignStatuses.Sent);
            (await broadcast.SendRestAsync(id, "https://x")).Should().BeNull();
        });

        email.Sent.Should().HaveCount(250).And.OnlyHaveUniqueItems();
    }

    [Test]
    public async Task OffersGoOnlyToPeopleWhoSignedUpForEmails()
    {
        var email = new FakeEmail();
        using var factory = new StoreFactory(emailDelivery: email);
        await factory.SeedProductAsync(); // an offer waits until something can be ordered
        await factory.CreateBrowser().RegisterAsync("stays@example.com");
        await factory.CreateBrowser().RegisterAsync("gone@example.com");
        await factory.CreateBrowser().RegisterAsync("quiet@example.com");
        await factory.WithDbAsync(db => db.PickupSubscribers.Where(s => s.Email != "stays@example.com").ExecuteDeleteAsync());
        await RunAsync<PickupBroadcastService>(factory, b => b.SubscribeAsync("gone@example.com"));
        int id = await factory.QueryDbAsync(db => db.PickupSubscribers.Where(s => s.Email == "gone@example.com").Select(s => s.Id).SingleAsync());
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        await owner.PostEmptyFormAsync("/Owner/Emails", $"/Owner/Emails?handler=RemoveSubscriber&id={id}");
        email.Sent.Clear();

        await owner.PostFormAsync("/Owner/Promos", new Dictionary<string, string>
        {
            ["Input.Code"] = "ROLLS10", ["Input.DiscountType"] = "percent", ["Input.Value"] = "10", ["Input.SendEmail"] = "true"
        }, "/Owner/Promos?handler=Create");

        email.Sent.Should().NotContain(m => m.To == "gone@example.com");
        email.Sent.Should().NotContain(m => m.To == "quiet@example.com", "an account doesn't sign anyone up");
        email.Sent.Should().ContainSingle(m => m.To == "stays@example.com").Which.PlainText.Should().Contain("/Unsubscribe?token=");
        (await factory.QueryDbAsync(db => db.PickupSubscribers.CountAsync(s => s.IsSubscribed))).Should().Be(1, "an offer doesn't sign anyone up");
    }

    [Test]
    public async Task APromoForChosenCustomersReachesThemWithoutSigningUp()
    {
        var email = new FakeEmail();
        using var factory = new StoreFactory(emailDelivery: email);
        await factory.SeedProductAsync(); // an offer waits until something can be ordered
        foreach (string who in new[] { "said-no", "turned-off", "unsubscribed", "not-picked" })
        {
            await factory.CreateBrowser().PostFormAsync("/Identity/Account/Register", new Dictionary<string, string>
            {
                ["Input.FullName"] = "Lee", ["Input.Email"] = $"{who}@example.com", ["Input.Password"] = "Password123!", ["Input.ConfirmPassword"] = "Password123!",
                ["Input.NotifyNewPickupDates"] = who is "said-no" or "not-picked" ? "false" : "true"
            });
        }

        Dictionary<string, string> ids = await factory.QueryDbAsync(db => db.Users.ToDictionaryAsync(u => u.Email!, u => u.Id));
        string token = await factory.QueryDbAsync(db => db.PickupSubscribers.Where(s => s.Email == "unsubscribed@example.com").Select(s => s.UnsubscribeToken).SingleAsync());
        await RunAsync<PickupBroadcastService>(factory, async broadcast =>
        {
            await broadcast.SetUserSubscriptionAsync(ids["turned-off@example.com"], "turned-off@example.com", false);
            await broadcast.UnsubscribeByTokenAsync(token);
            (await broadcast.SubscribeAsync("turned-off@example.com")).IsSubscribed.Should().BeFalse("anyone could have typed it");
        });
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        email.Sent.Clear();

        await owner.PostFormAsync("/Owner/Promos", new Dictionary<string, string>
        {
            ["Input.Code"] = "THANKS10", ["Input.DiscountType"] = "percent", ["Input.Value"] = "10", ["Input.SendEmail"] = "true",
            ["Input.RecipientUserIds[0]"] = ids["said-no@example.com"], ["Input.RecipientUserIds[1]"] = ids["turned-off@example.com"], ["Input.RecipientUserIds[2]"] = ids["unsubscribed@example.com"]
        }, "/Owner/Promos?handler=Create");

        email.Sent.Select(m => m.To).Should().BeEquivalentTo("said-no@example.com", "turned-off@example.com");
        email.Sent.Should().OnlyContain(m => m.PlainText.Contains("I picked you for this offer.") && !m.PlainText.Contains("signed up"));
    }

    [Test]
    public async Task SigningUpSomeoneElseKeepsBothSubscriptionsApart()
    {
        using var factory = new StoreFactory();
        await factory.CreateBrowser().RegisterAsync("sam@example.com");
        string sam = await factory.QueryDbAsync(db => db.Users.Where(u => u.Email == "sam@example.com").Select(u => u.Id).SingleAsync());

        await RunAsync<PickupBroadcastService>(factory, async broadcast =>
        {
            await broadcast.SubscribeAsync("wife@example.com", sam);
            await broadcast.SubscribeAsync("sam@example.com", sam);
            await broadcast.SetUserSubscriptionAsync(sam, "sam@example.com", false);
        });

        Dictionary<string, bool> subscribed = await factory.QueryDbAsync(db => db.PickupSubscribers.ToDictionaryAsync(s => s.Email, s => s.IsSubscribed));
        subscribed.Should().Equal(new Dictionary<string, bool> { ["wife@example.com"] = true, ["sam@example.com"] = false });
    }

    [Test]
    public async Task UnpaidPriceIsForgottenAfterAYearAndWithTheAccount()
    {
        using var factory = new StoreFactory();
        await factory.CreateBrowser().RegisterAsync("sam@example.com");
        await factory.WithDbAsync(async db =>
        {
            IdentityUser user = await db.Users.SingleAsync(u => u.Email == "sam@example.com");
            foreach ((string name, string? customer, int months) in new[] { ("Old", null, 13), ("Account", user.Id, 0), ("Recent", (string?)null, 1) })
            {
                var request = new CustomRequest
                {
                    Name = name, Email = "sam@example.com", CustomerId = customer, Status = CustomRequestStatuses.Expired, Description = "Private words",
                    CreatedAt = DateTimeOffset.UtcNow.AddMonths(-months), Order = NewOrder(PaymentStatuses.Expired)
                };
                db.CustomRequests.Add(request);
                await db.SaveChangesAsync();
                (request.Order!.CustomRequestId, request.Order.CustomerNotes) = (request.Id, "Private words");
                await db.SaveChangesAsync();
            }
        });

        await RunAsync<AccountData>(factory, a => a.RemoveOldRequestsAsync());
        await RunAsync<IServiceProvider>(factory, async services =>
        {
            UserManager<IdentityUser> users = services.GetRequiredService<UserManager<IdentityUser>>();
            (await services.GetRequiredService<AccountData>().DeleteAsync((await users.FindByEmailAsync("sam@example.com"))!)).Succeeded.Should().BeTrue();
        });

        (await factory.QueryDbAsync(db => db.CustomRequests.Select(r => r.Name).ToListAsync())).Should().Equal("Recent");
        (await factory.QueryDbAsync(db => db.Orders.CountAsync(o => o.CustomerNotes != null))).Should().Be(1);
    }

    [Test]
    public async Task AccentedEmailCanRegister() =>
        await new StoreFactory().CreateBrowser().RegisterAsync("josé!b@example.com");

    [Test]
    public async Task ClosedSiteStillLetsPeopleResetPasswordsAndUnsubscribe()
    {
        using var factory = new StoreFactory(new Dictionary<string, string?> { ["Maintenance:Enabled"] = "true" });
        HttpClient visitor = factory.CreateBrowser();

        (await visitor.GetAsync("/Catalog")).Location().Should().EndWith("/Maintenance");
        foreach (string path in new[] { "/Identity/Account/ForgotPassword", "/Identity/Account/Lockout", "/Unsubscribe?token=x" })
        {
            (await visitor.GetAsync(path)).StatusCode.Should().Be(HttpStatusCode.OK, path);
        }
    }

    [Test]
    public void PrivateLinksAreHiddenInEveryLogLine()
    {
        var seen = new List<LogEvent>();
        using Logger log = new LoggerConfiguration().Enrich.FromLogContext().Enrich.With<PrivateLinks.HideInLogs>().WriteTo.Sink(new Memory(seen)).CreateLogger();
        using (Serilog.Context.LogContext.PushProperty("RequestPath", "/CustomOrder/secret123"))
        {
            log.Information("Something happened");
        }

        seen.Single().Properties["RequestPath"].ToString().Should().Contain("***").And.NotContain("secret123");
    }

    private sealed class Memory(List<LogEvent> seen) : ILogEventSink
    {
        public void Emit(LogEvent logEvent) => seen.Add(logEvent);
    }

    [Test]
    public async Task LongIdeaWithAFlavorFitsEveryColumn()
    {
        using var factory = new StoreFactory();
        int id = await factory.SeedProductAsync();
        HttpClient visitor = await factory.CreateCustomerBrowserAsync();
        await visitor.PostFormAsync("/CustomRequest", new Dictionary<string, string>
        {
            ["Input.RequestType"] = CustomRequestTypes.CatalogRequest, ["Input.Name"] = "Sam", ["Input.Email"] = "sam@example.com",
            ["Input.Description"] = new string('x', 4900), ["Input.RequestedItems[0].ProductId"] = id.ToString(), ["Input.RequestedItems[0].Quantity"] = "2"
        });

        NextOrderRequest saved = await factory.QueryDbAsync(db => db.NextOrderRequests.SingleAsync());
        CustomRequest linked = await factory.QueryDbAsync(db => db.CustomRequests.SingleAsync());
        using SqlServerStoreDbContext live = new SqlServerStoreDbContextFactory().CreateDbContext([]);
        foreach (object row in new object[] { saved, linked })
        {
            foreach (IProperty property in live.Model.FindEntityType(row.GetType())!.GetProperties().Where(p => p.ClrType == typeof(string) && p.PropertyInfo is not null))
            {
                (((string?)property.PropertyInfo!.GetValue(row))?.Length ?? 0).Should().BeLessThanOrEqualTo(property.GetMaxLength() ?? int.MaxValue, property.Name);
            }
        }
    }

    /// <summary>SQLite accepts any number of ways to cascade from one table to another. Some SQL Server versions refuse a second one.</summary>
    [Test]
    public void NoTableIsReachedByTwoCascades()
    {
        using SqlServerStoreDbContext live = new SqlServerStoreDbContextFactory().CreateDbContext([]);
        List<IEntityType> tables = live.Model.GetEntityTypes().ToList();
        foreach (IEntityType root in tables)
        {
            var reached = new List<string>();
            void Follow(IEntityType from)
            {
                foreach (IForeignKey key in tables.SelectMany(t => t.GetForeignKeys())
                             .Where(k => k.PrincipalEntityType == from && k.DeleteBehavior is DeleteBehavior.Cascade or DeleteBehavior.SetNull && k.PrincipalEntityType == from))
                {
                    reached.Add(key.DeclaringEntityType.Name);
                    Follow(key.DeclaringEntityType);
                }
            }

            Follow(root);
            reached.Should().OnlyHaveUniqueItems($"{root.Name} may cascade to a table only one way");
        }
    }

    [Test]
    public async Task FirstOrdersAtOnceShareOneSecretAndNeedNoSavedSettings()
    {
        using var factory = new StoreFactory();
        int a = await AddAsync(factory, NewOrder()), b = await AddAsync(factory, NewOrder());
        await factory.WithDbAsync(db => db.StoreSettings.ExecuteDeleteAsync());

        foreach (int id in new[] { a, b })
        {
            await RunAsync<IServiceProvider>(factory, async services =>
                await services.GetRequiredService<OrderConfirmationService>().EnsureConfirmationCodeAsync(
                    await services.GetRequiredService<StoreDbContext>().Orders.Include(o => o.Items).SingleAsync(o => o.Id == id)));
        }

        string code = (await OrderAsync(factory, a)).ConfirmationCode!;
        await RunAsync<OrderConfirmationService>(factory, async c => (await c.VerifyByCodeAsync(code)).IsAuthentic.Should().BeTrue());
        (await factory.QueryDbAsync(db => db.StoreSettings.CountAsync())).Should().Be(1);
    }
}
