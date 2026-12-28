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
    public async Task CustomersChooseWhenTheyComeAndCanTurnThemOff()
    {
        HttpClient jane = await JaneAsync();
        await OrderAsync(await IdOfAsync(Jane));
        (await jane.GetStringAsync("/Orders")).Should().Contain("Pickup reminders: the day before at 6 PM.");

        await ChooseAsync(jane, "9", "", "7");
        (await jane.GetStringAsync("/Orders")).Should().Contain("Pickup reminders: 2 days before at 9 AM and that morning at 7 AM.");
        await RunAtAsync(2, 9);
        await RunAtAsync(1, 18);
        await RunAtAsync(0, 7);
        email.Sent.Select(m => m.Subject).Should().Equal("Your pickup is on Thursday", "Your pickup is today");

        await ChooseAsync(jane, "", "", "");
        (await jane.GetStringAsync("/Orders")).Should().Contain("Pickup reminders: off.");
        await OrderAsync(await IdOfAsync(Jane));
        await RunAtAsync(1, 18);
        email.Sent.Should().HaveCount(2);
    }

    [Test]
    public async Task ATimeThatIsNotOfferedIsRefused()
    {
        HttpClient jane = await JaneAsync();

        (await ChooseAsync(jane, "", "3", "")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ChooseAsync(jane, "", "", "18")).StatusCode.Should().Be(HttpStatusCode.BadRequest, "the pickup may be over by then");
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
        await ChooseAsync(await JaneAsync(), "8", "", "");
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

    private static Task<HttpResponseMessage> ChooseAsync(HttpClient customer, string twoDays, string dayBefore, string sameDay) =>
        customer.PostFormAsync(Settings, new Dictionary<string, string>
        {
            ["TwoDaysBeforeHour"] = twoDays, ["DayBeforeHour"] = dayBefore, ["SameDayHour"] = sameDay
        });

    /// <summary>That hour at the bakery, some days before the pickup.</summary>
    private DateTimeOffset At(int daysBefore, int hour)
    {
        using IServiceScope scope = shop.Services.CreateScope();
        return scope.ServiceProvider.GetRequiredService<StoreCalendar>().StartOf(Pickup.AddDays(-daysBefore)).AddHours(hour);
    }

    private async Task RunAtAsync(int daysBefore, int hour)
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
