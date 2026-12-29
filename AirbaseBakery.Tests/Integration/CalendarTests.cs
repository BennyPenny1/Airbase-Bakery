using System.Net;
using System.Text.Json;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Services;
using AirbaseBakery.Tests.TestSupport;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AirbaseBakery.Tests;

[Category("Integration")]
[Category("Calendar")]
public class CalendarTests
{
    [Test]
    public async Task CalendarFeedIsNotServedWithoutTheSecretToken()
    {
        using var factory = new StoreFactory();
        _ = factory.Services;

        using HttpResponseMessage response = await factory.CreateBrowser().GetAsync("/calendar-feed/wrong.ics");

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Test]
    public async Task CalendarFeedListsPaidPickups()
    {
        using var factory = new StoreFactory();
        // The feed token is created the first time the owner opens the calendar.
        HttpClient owner = factory.CreateBrowser();
        await owner.SignInAsOwnerAsync();
        (await owner.GetAsync("/Owner/Calendar")).StatusCode.Should().Be(HttpStatusCode.OK);
        DateOnly closed = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(20);
        string token = await factory.QueryDbAsync(async db =>
        {
            db.Orders.Add(
                new Order
                {
                    CustomerId = "x", PickupDate = closed.AddDays(1), CreatedAt = DateTimeOffset.UtcNow,
                    PaymentStatus = PaymentStatuses.Paid,
                    Items = [new OrderItem { ProductName = "Classic, iced", Quantity = 2, UnitPriceCents = 400, },],
                });
            db.Orders.Add(
                new Order
                {
                    CustomerId = "y", PickupDate = closed.AddDays(2), CreatedAt = DateTimeOffset.UtcNow,
                    PaymentStatus = PaymentStatuses.Pending,
                    Items = [new OrderItem { ProductName = "Unpaid cake", Quantity = 1, UnitPriceCents = 400, },],
                });
            await db.SaveChangesAsync();
            return (await db.StoreSettings.SingleAsync()).CalendarFeedToken!;
        });

        using HttpResponseMessage feed = await factory.CreateBrowser().GetAsync($"/calendar-feed/{token}.ics");

        feed.StatusCode.Should().Be(HttpStatusCode.OK);
        feed.Content.Headers.ContentType!.MediaType.Should().Be("text/calendar");
        string ics = await feed.Content.ReadAsStringAsync();
        ics.Should()
            .StartWith("BEGIN:VCALENDAR\r\n")
            .And.Contain($"DTSTART;VALUE=DATE:{closed.AddDays(1):yyyyMMdd}")
            .And.Contain(@"2× Classic\, iced")
            .And.NotContain("Unpaid cake", "only paid pickups are shown");
    }

    private static readonly DateOnly Day = StoreFactory.OpenPickupDate;

    [Test]
    public async Task EveryPickupIsItsOwnBlockAtItsOwnTime()
    {
        using var factory = new StoreFactory();
        await PlanAsync(factory, "9:00 AM – 12:00 PM");
        await factory.WithDbAsync(async db =>
        {
            // Two payments by one customer are one handover.
            db.Orders.AddRange(Lineup("kim", 6), Lineup("kim", 4), Lineup("lee", 12));
            await db.SaveChangesAsync();
        });
        await AddRequestAsync(factory, "Casey Moore", CustomRequestTypes.CustomDate, "11:00 AM – 12:30 PM", "Main gate");
        await AddRequestAsync(factory, "Riley Chen", CustomRequestTypes.CustomDate, "2:00 PM – 3:00 PM", null);
        await AddRequestAsync(factory, "Baker Bo", CustomRequestTypes.CustomBake, null, null);

        List<JsonElement> blocks = await BlocksAsync(factory);

        blocks.Select(b => (Text(b, "title"), Text(b, "start"), Text(b, "end"), Text(b, "orders"), Text(b, "bakes"), Text(b, "place"))).Should().Equal(
            [
                ("Lineup", "2099-01-01T09:00", "2099-01-01T12:00", "3 orders", "29 bakes", null),
                ("Casey Moore", "2099-01-01T11:00", "2099-01-01T12:30", null, "7 bakes", "Main gate"),
                ("Riley Chen", "2099-01-01T14:00", "2099-01-01T15:00", null, "7 bakes", null)
            ], "a custom bake at the usual time and place is one of the lineup's orders");
        blocks.Select(b => b.GetProperty("isPrivate").GetBoolean()).Should().Equal(false, true, true);
        Text(blocks[0], "editUrl").Should().Contain("PickupDateWizard");
        Text(blocks[1], "editUrl").Should().BeNull();
        Text(blocks[1], "url").Should().Contain("pickupDate=2099-01-01#order-");
    }

    [Test]
    public async Task HoursThatAreNotTimesTakeTheWholeDay()
    {
        using var factory = new StoreFactory();
        await PlanAsync(factory, "after school");

        JsonElement block = (await BlocksAsync(factory)).Should().ContainSingle().Subject;

        block.GetProperty("allDay").GetBoolean().Should().BeTrue();
        Text(block, "start").Should().Be("2099-01-01");
        Text(block, "hours").Should().Be("after school");
        Text(block, "orders").Should().Be("0 orders");
    }

    [Test]
    public async Task ADateThatIsNotOnTheWebsiteIsMarkedHidden()
    {
        using var factory = new StoreFactory();
        await PlanAsync(factory, "9:00 AM – 12:00 PM", isPublished: false);
        await AddRequestAsync(factory, "Casey Moore", CustomRequestTypes.CustomDate, "2:00 PM – 3:00 PM", null);

        List<JsonElement> blocks = await BlocksAsync(factory);

        blocks.Select(b => (Text(b, "title"), Text(b, "hidden"))).Should().Equal(("Lineup", "Hidden"), ("Casey Moore", null));
    }

    [Test]
    public async Task APlaceIsNamedOnlyWhenItIsNotTheUsualOne()
    {
        using var factory = new StoreFactory();
        await PlanAsync(factory, "9:00 AM – 12:00 PM");
        await factory.WithDbAsync(async db =>
        {
            db.PickupDays.AddRange(
                new PickupDay { Date = Day.AddDays(1), Location = "Front door" },
                new PickupDay { Date = Day.AddDays(2), Location = "Library" });
            await db.SaveChangesAsync();
        });

        (await BlocksAsync(factory)).Select(b => Text(b, "place")).Should().Equal(null, null, "Library");
    }

    private static string? Text(JsonElement block, string name) => block.GetProperty(name).GetString();

    private static async Task<List<JsonElement>> BlocksAsync(StoreFactory factory)
    {
        _ = factory.Services;
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        using JsonDocument events = JsonDocument.Parse(await owner.GetStringAsync("/Owner/Calendar?handler=Events&start=2099-01-01&end=2099-02-01"));
        return events.RootElement.GetProperty("pickups").EnumerateArray().Select(e => e.Clone()).ToList();
    }

    /// <summary>The only pickup date there is.</summary>
    private static Task PlanAsync(StoreFactory factory, string hours, bool isPublished = true) => factory.WithDbAsync(async db =>
    {
        await db.PickupDays.ExecuteDeleteAsync();
        db.PickupDays.Add(new PickupDay { Date = Day, PickupWindow = hours, Location = "Front door", IsPublished = isPublished });
        await db.SaveChangesAsync();
    });

    private static Order Lineup(string customer, int quantity) => new()
    {
        CustomerId = customer, PickupDate = Day, CreatedAt = DateTimeOffset.UtcNow, PaymentStatus = PaymentStatuses.Paid,
        Items = [new OrderItem { ProductName = "Classic Roll", Quantity = quantity, UnitPriceCents = 400 }]
    };

    private static Task AddRequestAsync(StoreFactory factory, string name, string type, string? hours, string? place) => factory.WithDbAsync(async db =>
    {
        var request = new CustomRequest
        {
            Name = name, Email = "private@example.com", Description = "Rolls", Status = CustomRequestStatuses.Paid, RequestType = type,
            CreatedAt = DateTimeOffset.UtcNow, ApprovedPickupDate = Day, ApprovedPickupWindow = hours, ApprovedPickupLocation = place
        };
        db.CustomRequests.Add(request);
        await db.SaveChangesAsync();
        Order order = Lineup(string.Empty, 7);
        (order.IsCustomOrder, order.CustomRequestId) = (true, request.Id);
        db.Orders.Add(order);
        await db.SaveChangesAsync();
    });
}
