using System.Net;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Services;
using AirbaseBakery.Tests.TestSupport;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AirbaseBakery.Tests;

public class OwnerFeatureTests
{
    [Category("Integration")]
    [Category("Calendar")]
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

    [Category("Integration")]
    [Category("Calendar")]
    [Test]
    public async Task CalendarFeedNeedsTheSecretTokenAndListsClosedDaysAndPaidPickups()
    {
        using var factory = new StoreFactory();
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
                    Items = [new OrderItem { ProductName = "Classic, iced", Quantity = 2, UnitPriceCents = 400, },]
                });
            await db.SaveChangesAsync();
            return (await db.StoreSettings.SingleAsync()).CalendarFeedToken!;
        });

        HttpClient anonymous = factory.CreateBrowser();
        (await anonymous.GetAsync("/calendar-feed/wrong.ics")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        HttpResponseMessage feed = await anonymous.GetAsync($"/calendar-feed/{token}.ics");
        feed.StatusCode.Should().Be(HttpStatusCode.OK);
        feed.Content.Headers.ContentType!.MediaType.Should().Be("text/calendar");
        string ics = await feed.Content.ReadAsStringAsync();
        ics.Should()
            .StartWith("BEGIN:VCALENDAR\r\n")
            .And.Contain($"DTSTART;VALUE=DATE:{closed:yyyyMMdd}")
            .And.Contain("Bakery closed")
            .And.Contain(@"2× Classic\, iced");
    }

    [Category("Integration")]
    [Category("Owner")]
    [Test]
    public async Task OwnerSeesEditInsteadOfAddToCart()
    {
        using var factory = new StoreFactory();
        await factory.WithDbAsync(async db =>
        {
            db.Products.Add(new Product { Name = "Roll", PriceCents = 400, IsAvailable = true, });
            await db.SaveChangesAsync();
        });
        HttpClient client = factory.CreateBrowser();
        (await client.GetStringAsync("/Catalog")).Should().Contain("Add to cart").And.NotContain("Add a new bake");
        await client.SignInAsOwnerAsync();
        string html = await client.GetStringAsync("/Catalog");
        html.Should().MatchRegex(@"Edit\s+this bake").And.NotContain("Add to cart").And.Contain("Add a new bake");
    }
}