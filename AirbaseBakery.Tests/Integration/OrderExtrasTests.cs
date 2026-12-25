using System.Net;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Tests.TestSupport;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.Tests;

[Category("Integration")]
public class OrderExtrasTests
{
    private const string Email = "again@example.com";

    [Test]
    public async Task OrderAgainFillsTheCartWithWhatIsAvailable()
    {
        using var factory = new StoreFactory();
        int classic = await factory.SeedProductAsync("Classic", 500);
        int gone = await factory.SeedProductAsync("Retired", 500, schedule: false);
        HttpClient client = factory.CreateBrowser();
        await client.RegisterAsync(Email);
        int orderId = await SeedOrderAsync(factory, PaymentStatuses.Paid, (classic, "Classic", 3), (gone, "Retired", 2));

        using HttpResponseMessage response = await client.PostEmptyFormAsync("/Orders", $"/Orders?handler=OrderAgain&id={orderId}");

        response.StatusCode.Should().Be(HttpStatusCode.Redirect);
        response.Location().Should().Be("/Cart");
        string cart = await client.GetStringAsync("/Cart");
        cart.Should().Contain("Classic").And.Contain("Retired").And.Contain("$15.00");
        cart.Should().Contain("on this pickup date");
    }

    [Test]
    public async Task CustomersCannotReuseSomeoneElsesOrder()
    {
        using var factory = new StoreFactory();
        int classic = await factory.SeedProductAsync("Classic", 500);
        HttpClient client = factory.CreateBrowser();
        await client.RegisterAsync(Email);
        int orderId = await SeedOrderAsync(factory, PaymentStatuses.Paid, (classic, "Classic", 3));
        HttpClient other = factory.CreateBrowser();
        await other.RegisterAsync("other@example.com");

        using HttpResponseMessage again = await other.PostEmptyFormAsync("/Orders", $"/Orders?handler=OrderAgain&id={orderId}");
        again.StatusCode.Should().Be(HttpStatusCode.NotFound);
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
