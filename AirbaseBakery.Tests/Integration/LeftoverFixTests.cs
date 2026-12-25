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

        Text(await owner.GetStringAsync("/Owner/Orders?tab=late")).Should().Contain("Nothing to prepare");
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

    private static string Text(string html) => WebUtility.HtmlDecode(html);
}
