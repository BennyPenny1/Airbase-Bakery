using System.Net;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Services;
using AirbaseBakery.Tests.TestSupport;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AirbaseBakery.Tests.Integration;

/// <summary>Reminders before a pickup, at the times each customer chose.</summary>
public class PickupReminderTests
{
    private const string Settings = "/Identity/Account/Manage/Notifications";
    private const string Jane = "jane@example.com";
    private static readonly DateOnly Pickup = StoreFactory.OpenPickupDate; // January 1, 2099

    private TestClock clock = null!;
    private FakeEmail email = null!;
    private StoreFactory shop = null!;

    [SetUp]
    public void SetUp()
    {
        clock = new TestClock(DateTimeOffset.UtcNow);
        email = new FakeEmail();
        shop = new StoreFactory(emailDelivery: email, clock: clock);
    }

    [TearDown]
    public void TearDown() => shop.Dispose();

    [Test]
    public async Task ByDefaultItComesOnceTheEveningBefore()
    {
        await JaneAsync();
        await OrderAsync(await IdOfAsync(Jane));

        await RunAtAsync(2, 20);
        await RunAtAsync(1, 17);
        email.Sent.Should().BeEmpty();
        await RunAtAsync(1, 18);
        await RunAtAsync(1, 19);
        await RunAtAsync(0, 8);

        email.Sent.Should().ContainSingle().Which.Subject.Should().Be("Your pickup is tomorrow");
        email.Sent[0].PlainText.Should().Contain("Here's what you need for order #").And.NotContain("tomorrow", "the title already says it");
        email.Sent[0].To.Should().Be(Jane);
        email.Sent[0].PlainText.Should().Contain("2 x Roll").And.Contain("/Orders/Confirmation/1").And.Contain(Settings);
    }

    [Test]
    public async Task CustomersChooseUpToThreeAndCanRemoveThemAll()
    {
        HttpClient jane = await JaneAsync();
        await PickupAt("9:00 AM – 11:00 AM");
        await OrderAsync(await IdOfAsync(Jane));
        (await jane.GetStringAsync("/Orders")).Should().Contain("Pickup reminders: the day before at 6 PM.");

        await ChooseAsync(jane, (0, 30), (5, 9), (1, 20));
        (await jane.GetStringAsync("/Orders")).Should().Contain("Pickup reminders: 5 days before at 9 AM, the day before at 8 PM and 30 minutes before pickup.");
        await RunAtAsync(5, 9);
        await RunAtAsync(1, 18);
        email.Sent.Should().ContainSingle();
        await RunAtAsync(1, 20);
        await RunAtAsync(0, 8);
        email.Sent.Should().HaveCount(2);
        await RunAtAsync(0, 8.5);
        await RunAtAsync(0, 8.75);
        email.Sent.Select(m => m.Subject).Should().Equal("Your pickup is on Thursday", "Your pickup is tomorrow", "Your pickup is today");

        await ChooseAsync(jane);
        (await jane.GetStringAsync("/Orders")).Should().Contain("Pickup reminders: off.");
        await OrderAsync(await IdOfAsync(Jane));
        await RunAtAsync(1, 18);
        email.Sent.Should().HaveCount(3);
    }

    [Test]
    public async Task TwoOnOneDayBothComeAndNoneComesOncePickupStarted()
    {
        HttpClient jane = await JaneAsync();
        await PickupAt("2:00 PM – 4:00 PM");
        await OrderAsync(await IdOfAsync(Jane));
        await ChooseAsync(jane, (0, 240), (0, 60));

        await RunAtAsync(0, 9);
        email.Sent.Should().BeEmpty();
        await RunAtAsync(0, 10);
        await RunAtAsync(0, 13);
        email.Sent.Should().HaveCount(2);
        email.Sent.Select(m => m.OnlyOnce).Should().OnlyHaveUniqueItems("the email service drops a repeat");

        await OrderAsync(Order.GuestPrefix + "2", o => (o.GuestEmail, o.GuestName, o.GuestKey) = ("gail@example.com", "Gail", "secret"));
        await shop.WithDbAsync(db => db.SentReminders.ExecuteDeleteAsync());
        await RunAtAsync(0, 14);
        email.Sent.Should().HaveCount(2, "pickup has started");
    }

    [Test]
    public async Task TimesAreToTheMinute()
    {
        HttpClient jane = await JaneAsync();
        await PickupAt("2:00 PM – 4:00 PM");
        await OrderAsync(await IdOfAsync(Jane));
        await ChooseAsync(jane, (2, 17 * 60 + 45), (0, 75));
        (await jane.GetStringAsync("/Orders")).Should().Contain("Pickup reminders: 2 days before at 5:45 PM and 1 hour 15 minutes before pickup.");

        await RunAtAsync(2, 17.7);
        email.Sent.Should().BeEmpty();
        await RunAtAsync(2, 17.75);
        await RunAtAsync(0, 12.7);
        email.Sent.Should().ContainSingle();
        await RunAtAsync(0, 12.75);
        email.Sent.Should().HaveCount(2);
    }

    [Test]
    public async Task SeveralDueAtOnceMakeOneMessage()
    {
        HttpClient jane = await JaneAsync();
        await OrderAsync(await IdOfAsync(Jane));
        await ChooseAsync(jane, (1, 9), (1, 12), (1, 18));

        await RunAtAsync(1, 19);
        await RunAtAsync(1, 20);

        email.Sent.Should().ContainSingle();
    }

    [Test]
    public async Task ATimeAddedTooLateWaitsForTheNextPickup()
    {
        HttpClient jane = await JaneAsync();
        await OrderAsync(await IdOfAsync(Jane));
        string id = await IdOfAsync(Jane);
        await shop.WithDbAsync(async db =>
        {
            await db.PickupReminderChoices.ExecuteDeleteAsync();
            db.PickupReminderChoices.Add(new PickupReminderChoice { UserId = id, Times = [new ReminderTime(1, 9 * 60)], TimesChangedAt = At(1, 15) });
            await db.SaveChangesAsync();
        });

        await RunAtAsync(1, 16);

        email.Sent.Should().BeEmpty();
    }

    [Test]
    public async Task HoursThatCannotBeReadCountAsMorning()
    {
        HttpClient jane = await JaneAsync();
        await PickupAt("after school");
        await OrderAsync(await IdOfAsync(Jane));
        await ChooseAsync(jane, (0, 60));

        await RunAtAsync(0, 7);

        email.Sent.Should().ContainSingle();
    }

    [Test]
    public async Task ATimeThatIsNotOfferedIsRefused()
    {
        HttpClient jane = await JaneAsync();

        (await ChooseAsync(jane, (1, 3))).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ChooseAsync(jane, (1, 23))).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ChooseAsync(jane, (0, 5))).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ChooseAsync(jane, (0, 390))).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ChooseAsync(jane, (6, 9))).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ChooseAsync(jane, (-1, 9))).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ChooseAsync(jane, (1, 9), (2, 9), (3, 9), (4, 9))).StatusCode.Should().Be(HttpStatusCode.BadRequest, "three is the most");
    }

    [Test]
    public async Task GuestsGetTheUsualOneWithTheirPrivateLink()
    {
        await OrderAsync(Order.GuestPrefix + "1", o => (o.GuestEmail, o.GuestName, o.GuestKey) = ("gail@example.com", "Gail", "secret"));

        await RunAtAsync(1, 18);

        email.Sent.Should().ContainSingle().Which.PlainText.Should().Contain("/Orders/Confirmation/1?key=secret").And.NotContain(Settings);
    }

    [Test]
    public async Task NothingIsSentForOrdersThatAreOverUnpaidOrJustPlaced()
    {
        await JaneAsync();
        string id = await IdOfAsync(Jane);
        await OrderAsync(id, o => o.FulfillmentStatus = FulfillmentStatuses.Collected);
        await OrderAsync(id, o => o.PaymentStatus = PaymentStatuses.Refunded);
        await OrderAsync(id, o => o.PaymentStatus = PaymentStatuses.Pending);
        await OrderAsync(id, o => o.PaidAt = At(1, 19));

        await RunAtAsync(1, 20);

        email.Sent.Should().BeEmpty();
    }

    [Test]
    public async Task OneThatFailedIsTriedAgainAndAnOrderThatMovedGetsANewOne()
    {
        await JaneAsync();
        await OrderAsync(await IdOfAsync(Jane));
        email.Fail = true;
        await RunAtAsync(1, 18);
        email.Fail = false;
        await RunAtAsync(1, 19);
        email.Sent.Should().ContainSingle();

        await shop.WithDbAsync(db => db.Orders.ExecuteUpdateAsync(s => s.SetProperty(o => o.PickupDate, Pickup.AddDays(7))));
        await RunAtAsync(-6, 18);

        email.Sent.Should().HaveCount(2);
    }

    [Test]
    public async Task DeletingTheAccountRemovesTheChoice()
    {
        await ChooseAsync(await JaneAsync(), (2, 8));
        _ = shop.Services;
        using IServiceScope scope = shop.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<Microsoft.AspNetCore.Identity.UserManager<Microsoft.AspNetCore.Identity.IdentityUser>>();
        await scope.ServiceProvider.GetRequiredService<AccountData>().DeleteAsync((await users.FindByEmailAsync(Jane))!);

        (await shop.QueryDbAsync(db => db.PickupReminderChoices.CountAsync())).Should().Be(0);
    }

    private async Task<HttpClient> JaneAsync()
    {
        HttpClient jane = shop.CreateBrowser();
        await jane.RegisterAsync(Jane, StoreFactory.CustomerPassword);
        email.Sent.Clear();
        return jane;
    }

    private Task<string> IdOfAsync(string address) => shop.QueryDbAsync(db => db.Users.Where(u => u.Email == address).Select(u => u.Id).SingleAsync());

    private Task OrderAsync(string customer, Action<Order>? change = null) => shop.WithDbAsync(async db =>
    {
        var order = new Order
        {
            CustomerId = customer, PickupDate = Pickup, PaymentStatus = PaymentStatuses.Paid, CreatedAt = DateTimeOffset.UtcNow,
            CustomerConfirmationSentAt = DateTimeOffset.UtcNow, Items = [new OrderItem { ProductName = "Roll", Quantity = 2, UnitPriceCents = 425 }]
        };
        change?.Invoke(order);
        db.Orders.Add(order);
        await db.SaveChangesAsync();
    });

    /// <param name="reminders">On an earlier day the hour, or the minutes after midnight. On the pickup day the minutes before.</param>
    private static Task<HttpResponseMessage> ChooseAsync(HttpClient customer, params (int Day, int Time)[] reminders)
    {
        var form = new Dictionary<string, string> { ["HasReminderList"] = "true" };
        for (int i = 0; i < reminders.Length; i++)
        {
            (int day, int time) = reminders[i];
            (form[$"RemindDay[{i}]"], form[$"RemindTime[{i}]"]) = ($"{day}", day == 0 ? "18:00" : $"{(time < 24 ? time * 60 : time) / 60:00}:{(time < 24 ? 0 : time % 60):00}");
            (form[$"RemindHours[{i}]"], form[$"RemindMinutes[{i}]"]) = day == 0 ? ($"{time / 60}", $"{time % 60}") : ("1", "0");
        }

        return customer.PostFormAsync(Settings, form);
    }

    private Task PickupAt(string hours) => shop.WithDbAsync(async db =>
    {
        db.PickupDays.Add(new PickupDay { Date = Pickup, IsPublished = true, Location = "Front gate", Instructions = "Look for the blue car.", PickupWindow = hours });
        await db.SaveChangesAsync();
    });

    /// <summary>That hour at the bakery, some days before the pickup.</summary>
    private DateTimeOffset At(int daysBefore, double hour)
    {
        using IServiceScope scope = shop.Services.CreateScope();
        return scope.ServiceProvider.GetRequiredService<StoreCalendar>().StartOf(Pickup.AddDays(-daysBefore)).AddHours(hour);
    }

    private async Task RunAtAsync(int daysBefore, double hour)
    {
        DateTimeOffset before = clock.Now;
        clock.Now = At(daysBefore, hour);
        using (IServiceScope scope = shop.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<PickupReminders>().SendDueAsync("https://shop.example.com");
        }

        clock.Now = before; // so the customer stays signed in
    }
}
