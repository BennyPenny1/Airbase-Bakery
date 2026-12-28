using System.Net;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Tests.TestSupport;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.Tests;

[Category("Integration")]
public class OrderExtrasTests
{
    private const string Email = "again@example.com";

    [TestCase(FulfillmentStatuses.Pending, true)]
    [TestCase(FulfillmentStatuses.NoShow, true)]
    [TestCase(FulfillmentStatuses.Collected, false)]
    public async Task APickedUpOrderOffersOnlyItsConfirmationAndAReview(string status, bool canAsk)
    {
        using var factory = new StoreFactory();
        int classic = await factory.SeedProductAsync("Classic", 500);
        HttpClient client = factory.CreateBrowser();
        await client.RegisterAsync(Email);
        int orderId = await SeedOrderAsync(factory, PaymentStatuses.Paid, (classic, "Classic", 3));
        await factory.WithDbAsync(db => db.Orders.Where(o => o.Id == orderId).ExecuteUpdateAsync(o => o.SetProperty(x => x.FulfillmentStatus, status)));

        string html = await client.GetStringAsync("/Orders");

        html.Should().Contain("View confirmation").And.NotContain("Order again");
        html.Contains("Ask a question").Should().Be(canAsk);
        html.Contains("Leave a review").Should().Be(!canAsk);
    }

    [Test]
    public async Task CustomersCannotGetTheCalendarFileOfSomeoneElsesOrder()
    {
        using var factory = new StoreFactory();
        int classic = await factory.SeedProductAsync("Classic", 500);
        HttpClient client = factory.CreateBrowser();
        await client.RegisterAsync(Email);
        int orderId = await SeedOrderAsync(factory, PaymentStatuses.Paid, (classic, "Classic", 3));
        HttpClient other = factory.CreateBrowser();
        await other.RegisterAsync("other@example.com");

        using HttpResponseMessage calendar = await other.GetAsync($"/Orders/Confirmation/{orderId}?handler=Calendar");
        calendar.StatusCode.Should().NotBe(HttpStatusCode.OK);
    }

    [Test]
    public async Task ConfirmationCanBeAddedToACalendar()
    {
        using var factory = new StoreFactory();
        int classic = await factory.SeedProductAsync("Classic", 500);
        HttpClient client = factory.CreateBrowser();
        await client.RegisterAsync(Email);
        int orderId = await SeedOrderAsync(factory, PaymentStatuses.Paid, (classic, "Classic", 3));

        using HttpResponseMessage response = await client.GetAsync($"/Orders/Confirmation/{orderId}?handler=Calendar");

        response.Content.Headers.ContentType!.MediaType.Should().Be("text/calendar");
        (await response.Content.ReadAsStringAsync()).Should()
            .Contain("DTSTART;VALUE=DATE:20990101").And.Contain("Classic").And.Contain("END:VCALENDAR");
    }

    [Test]
    public async Task MyOrdersShowsTenOnAPage()
    {
        using var factory = new StoreFactory();
        int classic = await factory.SeedProductAsync("Classic", 500);
        HttpClient client = factory.CreateBrowser();
        await client.RegisterAsync(Email);
        for (int i = 0; i < 10; i++)
        {
            await SeedOrderAsync(factory, PaymentStatuses.Paid, (classic, "Classic", 1));
        }

        (await client.GetStringAsync("/Orders")).Should().NotContain("data-grid__pager", "they all fit");
        await SeedOrderAsync(factory, PaymentStatuses.Paid, (classic, "Classic", 1));

        string first = await client.GetStringAsync("/Orders");
        first.Split("<article").Should().HaveCount(11);
        first.Should().Contain("1–10 of 11").And.Contain("Page 1 of 2").And.Contain("?pg=2");
        string last = await client.GetStringAsync("/Orders?pg=99");
        last.Split("<article").Should().HaveCount(2);
        last.Should().Contain("11–11 of 11").And.Contain("?pg=1").And.NotContain("?pg=3");
    }

    [Test]
    public async Task PastOrdersStartUnderTheirOwnHeading()
    {
        const string heading = ">Past orders</h2>";
        using var factory = new StoreFactory();
        int classic = await factory.SeedProductAsync("Classic", 500);
        HttpClient client = factory.CreateBrowser();
        await client.RegisterAsync(Email);
        int upcoming = await SeedOrderAsync(factory, PaymentStatuses.Paid, (classic, "Classic", 1));
        (await client.GetStringAsync("/Orders")).Should().NotContain(heading, "nothing is over yet");

        int refunded = await SeedOrderAsync(factory, PaymentStatuses.Refunded, (classic, "Classic", 1));
        string both = await client.GetStringAsync("/Orders");
        both.Split(heading).Should().HaveCount(2);
        both.IndexOf(heading, StringComparison.Ordinal).Should()
            .BeGreaterThan(both.IndexOf($"Order #{upcoming}<", StringComparison.Ordinal))
            .And.BeLessThan(both.IndexOf($"Order #{refunded}<", StringComparison.Ordinal));

        for (int i = 0; i < 9; i++)
        {
            await SeedOrderAsync(factory, PaymentStatuses.Refunded, (classic, "Classic", 1));
        }

        string later = await client.GetStringAsync("/Orders?pg=2");
        later.Split("<article").Should().HaveCount(2);
        later.IndexOf(heading, StringComparison.Ordinal).Should().BeInRange(0, later.IndexOf("<article", StringComparison.Ordinal));

        await factory.WithDbAsync(db => db.Orders.Where(o => o.Id == upcoming)
            .ExecuteUpdateAsync(o => o.SetProperty(x => x.FulfillmentStatus, FulfillmentStatuses.Collected)));
        (await client.GetStringAsync("/Orders")).Should().NotContain(heading, "every order is over");
    }

    [Test]
    public async Task AbandonedCheckoutsAreNotListedAsOrders()
    {
        using var factory = new StoreFactory();
        int classic = await factory.SeedProductAsync("Classic", 500);
        HttpClient client = factory.CreateBrowser();
        await client.RegisterAsync(Email);
        int abandoned = await SeedOrderAsync(factory, PaymentStatuses.Expired, (classic, "Classic", 1));
        int paid = await SeedOrderAsync(factory, PaymentStatuses.Paid, (classic, "Classic", 1));

        string html = await client.GetStringAsync("/Orders");

        html.Should().Contain($"Order #{paid}").And.NotContain($"Order #{abandoned}");
    }

    [Test]
    public async Task AnOrderTheBankIsStillWorkingOnIsListed()
    {
        using var factory = new StoreFactory();
        int classic = await factory.SeedProductAsync("Classic", 500);
        HttpClient client = factory.CreateBrowser();
        await client.RegisterAsync(Email);
        int order = await SeedOrderAsync(factory, PaymentStatuses.Pending, (classic, "Classic", 1));
        (await client.GetStringAsync("/Orders")).Should().NotContain($"Order #{order}", "it is an open checkout");

        await factory.WithDbAsync(db => db.Orders.ExecuteUpdateAsync(s => s.SetProperty(o => o.CreatedAt, DateTimeOffset.UtcNow.AddHours(-3))));
        (await client.GetStringAsync("/Orders")).Should().Contain($"Order #{order}").And.Contain("Not paid yet");
    }

    [Test]
    public async Task SearchEnginesSeeOnlyPublicPages()
    {
        using var factory = new StoreFactory();
        HttpClient client = factory.CreateBrowser();

        (await client.GetStringAsync("/robots.txt")).Should().Contain("Disallow: /Owner").And.Contain("/sitemap.xml");
        string home = await client.GetStringAsync("/");
        home.Should().Contain("\"@type\":\"Bakery\"").And.Contain("rel=\"canonical\"");
        string order = await client.GetStringAsync("/Catalog?utm_source=ad");
        order.Should().Contain("/Catalog\"/>").And.Contain("reserve homemade cinnamon rolls").And.NotContain("ld+json");
        (await client.GetStringAsync("/sitemap.xml")).Should().Contain("/Catalog</loc>").And.NotContain("Owner");
    }

    private static Task<int> SeedOrderAsync(StoreFactory factory, string status, params (int Id, string Name, int Quantity)[] items) =>
        factory.QueryDbAsync(async db =>
        {
            var order = new Order
            {
                CustomerId = await db.Users.Where(u => u.Email == Email).Select(u => u.Id).SingleAsync(),
                PickupDate = new DateOnly(2099, 1, 1),
                CreatedAt = DateTimeOffset.UtcNow,
                PaymentStatus = status,
                Items = [.. items.Select(i => new OrderItem { ProductId = i.Id, ProductName = i.Name, UnitPriceCents = 500, Quantity = i.Quantity, LineTotalCents = 500 * i.Quantity })]
            };
            db.Orders.Add(order);
            await db.SaveChangesAsync();
            return order.Id;
        });
}
