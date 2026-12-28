using System.Net;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Services;
using AirbaseBakery.Tests.TestSupport;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AirbaseBakery.Tests.Integration;

/// <summary>People who don't show up, and records that shouldn't be kept.</summary>
public class LeftoverFixTests
{
    [Test]
    public async Task SomeoneWhoDidNotShowUpNoLongerNeedsTheOwner()
    {
        using var factory = new StoreFactory(emailDelivery: new FakeEmail());
        await factory.WithDbAsync(async db =>
        {
            db.Orders.Add(new Order
            {
                CustomerId = "x", PaymentStatus = PaymentStatuses.Paid, PickupDate = new DateOnly(2020, 1, 1),
                Items = [new OrderItem { ProductName = "Roll", Quantity = 2, UnitPriceCents = 425 }]
            });
            await db.SaveChangesAsync();
        });
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        Text(await owner.GetStringAsync("/Owner/Orders?tab=late")).Should().Contain("Didn't show up");

        await owner.PostEmptyFormAsync("/Owner/Orders", "/Owner/Orders?handler=Status&id=1&status=NoShow");

        Text(await owner.GetStringAsync("/Owner/Orders?tab=late")).Should().Contain("Nothing here right now");
        Text(await owner.GetStringAsync("/Owner/Orders?tab=all")).Should().Contain("Picked up after all");
    }

    [Test]
    public async Task RequestsThatNeverBecameAnOrderAreGoneAfterAYear()
    {
        using var factory = new StoreFactory();
        await factory.WithDbAsync(async db =>
        {
            foreach (int months in new[] { 11, 13 })
            {
                DateTimeOffset sent = DateTimeOffset.UtcNow.AddMonths(-months);
                db.CustomRequests.Add(new CustomRequest { Name = $"Sent {months}", Email = "a@example.com", CreatedAt = sent });
                db.NextOrderRequests.Add(new NextOrderRequest { Name = $"Sent {months}", Email = "a@example.com", CreatedAt = sent });
            }

            await db.SaveChangesAsync();
        });
        using (IServiceScope scope = factory.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<AccountData>().RemoveOldRequestsAsync();
        }

        (await factory.QueryDbAsync(db => db.CustomRequests.Select(r => r.Name).ToListAsync())).Should().Equal("Sent 11");
        (await factory.QueryDbAsync(db => db.NextOrderRequests.Select(r => r.Name).ToListAsync())).Should().Equal("Sent 11");
    }

    private static IEnumerable<bool> OpenDates(string cart) =>
        System.Text.RegularExpressions.Regex.Matches(cart, "<details[^>]*class=\"cart-pickup\"[^>]*>").Select(m => m.Value.Contains(" open"));

    [Test]
    public async Task EachPickupDateIsItsOwnOrderWithItsOwnPlace()
    {
        using var factory = new StoreFactory(FakeStripe.Settings(), stripeHandler: FakeStripe.Accepting());
        int roll = await factory.SeedProductAsync("Classic Roll", 400);
        await AddSecondDateAsync(factory, roll);
        HttpClient customer = factory.CreateBrowser();
        await customer.RegisterAsync("mine@example.com");
        await AddAsync(customer, roll, 2, "2099-01-01");
        await AddAsync(customer, roll, 3, "2099-01-08");

        string cart = Text(await customer.GetStringAsync("/Cart"));
        cart.Should().Contain("Pickup 1 of 2").And.Contain("Front gate").And.Contain("Look for the blue car.")
            .And.Contain("Pickup 2 of 2").And.Contain("Chapel car park").And.Contain("By the oak tree.")
            .And.Contain("$8.00").And.Contain("$12.00");
        OpenDates(cart).Should().Equal([false, true], "the date they last added to is open");
        await customer.PostFormAsync("/Cart", new Dictionary<string, string> { ["pickupDate"] = "2099-01-01", ["productId"] = $"{roll}", ["quantity"] = "2" }, "/Cart?handler=Update");
        OpenDates(await customer.GetStringAsync("/Cart")).Should().Equal([true, false], "changing a date's bakes keeps it open");

        (await customer.CheckoutAsync("2099-01-08")).Location().Should().StartWith("/Checkout?orderId=");
        Order order = await factory.QueryDbAsync(db => db.Orders.Include(o => o.Items).SingleAsync());
        (order.PickupDate, order.Items.Single().Quantity).Should().Be((new DateOnly(2099, 1, 8), 3));
        await factory.WithDbAsync(db => db.Orders.ExecuteUpdateAsync(o => o.SetProperty(x => x.PaymentStatus, PaymentStatuses.Paid)));

        Text(await customer.GetStringAsync($"/CheckoutResult?orderId={order.Id}")).Should()
            .Contain("Chapel car park").And.Contain("By the oak tree.").And.Contain("You still have bakes in your cart for Thu, Jan 1, 2099");
        Text(await customer.GetStringAsync("/Cart")).Should().Contain("Front gate").And.NotContain("Chapel car park");
    }

    [Test]
    public async Task APickupDateNeedsAPlaceAndInstructions()
    {
        using var factory = new StoreFactory();
        await factory.SeedProductAsync();
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        using HttpResponseMessage response = await owner.PostFormAsync("/Owner/PickupDateWizard", new Dictionary<string, string>
        {
            ["Input.Date"] = "2099-03-01", ["Input.StartTime"] = "09:00", ["Input.EndTime"] = "10:00",
            ["Input.Products[0].ProductId"] = "1", ["Input.Products[0].Selected"] = "true"
        });

        Text(await response.Content.ReadAsStringAsync()).Should()
            .Contain("Say where customers pick up on this day.").And.Contain("Tell customers how to pick up on this day.");
        (await factory.QueryDbAsync(db => db.PickupDays.CountAsync())).Should().Be(1);
    }

    [Test]
    public async Task MovingThePlaceTellsEveryoneWhoAlreadyOrdered()
    {
        var email = new FakeEmail();
        using var factory = new StoreFactory(emailDelivery: email);
        await factory.SeedProductAsync();
        HttpClient customer = factory.CreateBrowser();
        await customer.RegisterAsync("mine@example.com");
        await factory.WithDbAsync(async db =>
        {
            string id = await db.Users.Where(u => u.Email == "mine@example.com").Select(u => u.Id).SingleAsync();
            db.Orders.Add(new Order { CustomerId = id, PaymentStatus = PaymentStatuses.Paid, PickupDate = StoreFactory.OpenPickupDate });
            await db.SaveChangesAsync();
        });
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        var form = new Dictionary<string, string>
        {
            ["Input.Id"] = "1", ["Input.Date"] = "2099-01-01", ["Input.StartTime"] = "09:00", ["Input.EndTime"] = "10:00",
            ["Input.Location"] = "Chapel car park", ["Input.Instructions"] = "By the oak tree.", ["Input.IsPublished"] = "true",
            ["Input.TellCustomers"] = "true", ["Input.Products[0].ProductId"] = "1", ["Input.Products[0].Selected"] = "true"
        };
        await owner.PostFormAsync("/Owner/PickupDateWizard/1", form);
        await owner.PostFormAsync("/Owner/PickupDateWizard/1", form); // nothing changed, so nobody is told again

        email.Sent.Where(m => m.Subject.StartsWith("New pickup details")).Should().ContainSingle()
            .Which.PlainText.Should().Contain("Chapel car park").And.Contain("By the oak tree.");
    }

    private static Task<HttpResponseMessage> AddAsync(HttpClient client, int roll, int quantity, string date) => client.PostFormAsync(
        "/Catalog",
        new Dictionary<string, string> { ["productId"] = roll.ToString(), ["quantity"] = quantity.ToString(), ["pickupDate"] = date },
        "/Cart?handler=Add");

    private static Task AddSecondDateAsync(StoreFactory factory, int roll) => factory.WithDbAsync(async db =>
    {
        db.PickupDays.Add(new PickupDay
        {
            Date = new DateOnly(2099, 1, 8), Location = "Chapel car park", Instructions = "By the oak tree.",
            Items = [new PickupDayItem { ProductId = roll }]
        });
        await db.SaveChangesAsync();
    });

    private static string Text(string html) => WebUtility.HtmlDecode(html);
}
