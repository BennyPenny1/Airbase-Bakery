using System.Net;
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
    public async Task CartNoticeIsTheLongestOfEachBakesOwnNotice()
    {
        using var factory = new StoreFactory();
        int quick = 0, slow = 0;
        await factory.WithDbAsync(async db =>
        {
            var a = new Product { Name = "Quick", PriceCents = 400, IsAvailable = true, NoticeDaysOverride = 1, };
            var b = new Product { Name = "Slow", PriceCents = 900, IsAvailable = true, NoticeDaysOverride = 10, };
            db.Products.AddRange(a, b);
            await db.SaveChangesAsync();
            (quick, slow) = (a.Id, b.Id);
        });

        using IServiceScope scope = factory.Services.CreateScope();
        StoreCalendar calendar = scope.ServiceProvider.GetRequiredService<StoreCalendar>();
        int storeDefault = await calendar.GetNoticeDaysAsync();
        (await calendar.GetNoticeDaysAsync([quick,])).Should().Be(1);
        (await calendar.GetNoticeDaysAsync([quick, slow,])).Should().Be(10);
        (await calendar.GetNoticeDaysAsync([])).Should().Be(storeDefault);
        (await calendar.IsAvailableAsync(calendar.Today.AddDays(5), [slow,])).Should().BeFalse();
        (await calendar.IsAvailableAsync(calendar.Today.AddDays(5), [quick,])).Should().BeTrue();
    }

    [Test]
    public async Task CalendarFeedIsNotServedWithoutTheSecretToken()
    {
        using var factory = new StoreFactory();
        _ = factory.Services;

        using HttpResponseMessage response = await factory.CreateBrowser().GetAsync("/calendar-feed/wrong.ics");

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Test]
    public async Task CalendarFeedListsClosedDaysAndPaidPickups()
    {
        using var factory = new StoreFactory();
        // The feed token is created the first time the owner opens the calendar.
        HttpClient owner = factory.CreateBrowser();
        await owner.SignInAsOwnerAsync();
        (await owner.GetAsync("/Owner/Calendar")).StatusCode.Should().Be(HttpStatusCode.OK);
        DateOnly closed = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(20);
        string token = await factory.QueryDbAsync(async db =>
        {
            db.BlockedDates.Add(new BlockedDate { Date = closed, });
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
            .And.Contain($"DTSTART;VALUE=DATE:{closed:yyyyMMdd}")
            .And.Contain("Bakery closed")
            .And.Contain(@"2× Classic\, iced")
            .And.NotContain("Unpaid cake", "only paid pickups are shown");
    }
}
