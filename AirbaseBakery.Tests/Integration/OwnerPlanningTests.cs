using System.Net;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Tests.TestSupport;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.Tests.Integration;

/// <summary>Planning around real life: days off, calling a pickup off, and bakes that are archived.</summary>
public class OwnerPlanningTests
{
    private const string Dates = "/Owner/PickupDates";
    private const string Wizard = "/Owner/PickupDateWizard";
    private const string Calendar = "/Owner/Calendar";
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.UtcNow);

    [Test]
    public async Task CallingOffADaySaysWhatItCostsThenRefundsAndTellsEveryone()
    {
        var email = new FakeEmail();
        var stripe = FakeStripe.Accepting();
        using var factory = new StoreFactory(FakeStripe.Settings(), stripeHandler: stripe, emailDelivery: email);
        await SeedPaidAsync(factory, "a@example.com", "b@example.com");
        HttpClient owner = await factory.CreateOwnerBrowserAsync();

        Text(await owner.GetStringAsync(Dates)).Should().Contain("?callOff=2099-01-01");
        Text(await owner.GetStringAsync($"{Dates}?callOff=2099-01-01")).Should().Contain("2 paid orders").And.Contain("$16.00");
        stripe.RefundIds.Should().BeEmpty("nothing happens before the owner confirms");

        email.Sent.Clear();
        await CallOffAsync(owner);

        stripe.RefundIds.Should().HaveCount(2);
        email.Sent.Select(m => m.To).Should().BeEquivalentTo("a@example.com", "b@example.com");
        (await factory.QueryDbAsync(db => db.PickupDays.SingleAsync())).IsPublished.Should().BeFalse();
        (await factory.QueryDbAsync(db => db.Orders.ToListAsync())).Should()
            .OnlyContain(o => o.PaymentStatus == PaymentStatuses.Refunded && o.RefundReason == "I'm sick, sorry!");
    }

    [Test]
    public async Task CallingOffADayNamesCustomersWhoCouldNotBeTold()
    {
        var email = new FakeEmail();
        using var factory = new StoreFactory(FakeStripe.Settings(), stripeHandler: FakeStripe.Accepting(), emailDelivery: email);
        await SeedPaidAsync(factory, "a@example.com");
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        email.Fail = true;

        await CallOffAsync(owner);

        Text(await owner.GetStringAsync(Dates)).Should().Contain("Order #1 was refunded, but the email didn't send");
    }

    [Test]
    public async Task DaysOffWithPaidOrdersAreOnlyTakenAfterSayingWhatHappensToThem()
    {
        using var factory = new StoreFactory(emailDelivery: new FakeEmail());
        await SeedPaidAsync(factory, "a@example.com");
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        var form = new Dictionary<string, string> { ["From"] = "2099-01-01", ["To"] = "2099-01-02" };

        using HttpResponseMessage asked = await owner.PostFormAsync(Calendar, form, $"{Calendar}?handler=Block");
        Text(await asked.Content.ReadAsStringAsync()).Should().Contain("1 paid order is booked on those days");
        (await factory.QueryDbAsync(db => db.BlockedDates.CountAsync())).Should().Be(0);

        form["KeepOrders"] = "true";
        await owner.PostFormAsync(Calendar, form, $"{Calendar}?handler=Block");
        (await factory.QueryDbAsync(db => db.BlockedDates.CountAsync())).Should().Be(2);
    }

    [Test]
    public async Task AMistakeInDaysOffKeepsTheRestOfThePageRight()
    {
        using var factory = new StoreFactory();
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        await owner.PostFormAsync(Calendar, new Dictionary<string, string> { ["OrdersPaused"] = "true" }, $"{Calendar}?handler=Pause");

        using HttpResponseMessage response = await owner.PostFormAsync(
            Calendar, new Dictionary<string, string> { ["From"] = "2099-01-05", ["To"] = "2099-01-02" }, $"{Calendar}?handler=Block");

        Text(await response.Content.ReadAsStringAsync()).Should()
            .Contain("The last day must be on or after the first day").And.Contain("Orders are paused");
    }

    [Test]
    public async Task AnArchivedBakeCanGoOnADateButOneWithoutAPhotoCant()
    {
        using var factory = new StoreFactory();
        int roll = await factory.SeedProductAsync("Classic Roll", 500);
        int away = await factory.SeedProductAsync("Resting Roll", 500, isAvailable: false, schedule: false);
        int plain = await factory.SeedProductAsync("Plain Roll", 500, hasPhotos: false, schedule: false);
        int id = (await factory.QueryDbAsync(db => db.PickupDays.SingleAsync())).Id;
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        (await owner.GetStringAsync($"{Wizard}/{id}")).Should().Contain("Resting Roll").And.Contain("Archived. Tick it");

        Dictionary<string, string> form = Form(StoreFactory.OpenPickupDate, roll);
        form["Input.Id"] = id.ToString();
        (form["Input.Products[1].ProductId"], form["Input.Products[1].Selected"]) = (plain.ToString(), "true");
        Text(await (await owner.PostFormAsync($"{Wizard}/{id}", form)).Content.ReadAsStringAsync()).Should().Contain("Plain Roll needs a photo");

        form["Input.Products[1].ProductId"] = away.ToString();
        (await owner.PostFormAsync($"{Wizard}/{id}", form)).StatusCode.Should().Be(HttpStatusCode.Redirect);
        (await factory.CreateBrowser().GetStringAsync("/Catalog")).Should().Contain("Resting Roll");
    }

    [Test]
    public async Task ABakeThatLostItsPhotoStaysOnItsDate()
    {
        using var factory = new StoreFactory();
        int roll = await factory.SeedProductAsync("Classic Roll", 500);
        int id = (await factory.QueryDbAsync(db => db.PickupDays.SingleAsync())).Id;
        await factory.WithDbAsync(db => db.Products.ExecuteUpdateAsync(s => s.SetProperty(p => p.ImagePath, (string?)null)));
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        (await owner.GetStringAsync($"{Wizard}/{id}")).Should().Contain("Archived until it has a photo").And.NotContain("It needs a photo first");

        Dictionary<string, string> form = Form(StoreFactory.OpenPickupDate, roll);
        form["Input.Id"] = id.ToString();
        (await owner.PostFormAsync($"{Wizard}/{id}", form)).StatusCode.Should().Be(HttpStatusCode.Redirect);
        (await factory.QueryDbAsync(db => db.PickupDayItems.CountAsync(i => i.ProductId == roll))).Should().Be(1);
    }

    [Test]
    public async Task LettingCustomersCancelWithoutADateFillsOneInAndSaysSo()
    {
        using var factory = new StoreFactory();
        int roll = await factory.SeedProductAsync("Classic Roll", 500, schedule: false);
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        DateOnly day = Today.AddDays(20);
        Dictionary<string, string> form = Form(day, roll);
        form["Input.AllowFreeRefunds"] = "true";
        form["Input.FreeRefundDeadlineDate"] = string.Empty;

        await owner.PostFormAsync(Wizard, form);

        (await factory.QueryDbAsync(db => db.PickupDays.SingleAsync())).FreeRefundDeadlineDate.Should().Be(day.AddDays(-2), "it is the last day to order");
        Text(await owner.GetStringAsync(Dates)).Should().Contain("Customers can cancel until");
    }

    [Test]
    public async Task WithoutJavaScriptOnlyTheDateTheOwnerSeesIsSent()
    {
        using var factory = new StoreFactory();
        await factory.SeedProductAsync("Classic Roll", 500, schedule: false);
        HttpClient owner = await factory.CreateOwnerBrowserAsync();

        string page = await owner.GetStringAsync(Wizard);

        page.Split("name=\"Input.Date\"").Should().HaveCount(2, "a hidden copy of the field would win over the visible one");
    }

    private static Task<HttpResponseMessage> CallOffAsync(HttpClient owner) => owner.PostFormAsync(
        $"{Dates}?callOff=2099-01-01",
        new Dictionary<string, string> { ["date"] = "2099-01-01", ["reason"] = "I'm sick, sorry!" },
        $"{Dates}?handler=CallOff");

    private static async Task SeedPaidAsync(StoreFactory factory, params string[] emails)
    {
        await factory.SeedProductAsync("Classic Roll", 400);
        foreach (string email in emails)
        {
            await factory.CreateBrowser().RegisterAsync(email);
            await factory.WithDbAsync(async db =>
            {
                db.Orders.Add(new Order
                {
                    CustomerId = await db.Users.Where(u => u.Email == email).Select(u => u.Id).SingleAsync(),
                    PaymentStatus = PaymentStatuses.Paid, PickupDate = StoreFactory.OpenPickupDate, StripePaymentIntentId = "pi_" + email,
                    CreatedAt = DateTimeOffset.UtcNow, CustomerConfirmationSentAt = DateTimeOffset.UtcNow,
                    Items = [new OrderItem { ProductName = "Classic Roll", Quantity = 2, UnitPriceCents = 400 }]
                });
                await db.SaveChangesAsync();
            });
        }
    }

    private static Dictionary<string, string> Form(DateOnly date, int productId) => new()
    {
        ["Input.Date"] = date.ToString("yyyy-MM-dd"),
        ["Input.StartTime"] = "09:00",
        ["Input.EndTime"] = "12:00", ["Input.Location"] = "Front gate", ["Input.Instructions"] = "Side door",
        ["Input.IsPublished"] = "true",
        ["Input.SendAnnouncement"] = "false",
        ["Input.Products[0].ProductId"] = productId.ToString(),
        ["Input.Products[0].Selected"] = "true"
    };

    private static string Text(string html) => WebUtility.HtmlDecode(html);
}
