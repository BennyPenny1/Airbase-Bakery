using AirbaseBakery.Core.Cart;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Options;
using AirbaseBakery.Core.Services;
using AirbaseBakery.Tests.TestSupport;
using Microsoft.EntityFrameworkCore;
using MsOptions = Microsoft.Extensions.Options.Options;

namespace AirbaseBakery.Tests;

/// <summary>
/// Everything goes by the store's calendar day, not UTC. At 23:30 UTC on 1 June 2030 it is already 2 June in London, but
/// still 1 June in New York.
/// </summary>
[Category("Integration")]
[Category("Pricing")]
public class SalePricingScheduleTests
{
    private InMemoryStore store = null!;
    private TestClock clock = null!;
    private Product product = null!;

    [SetUp]
    public async Task SetUp()
    {
        store = await InMemoryStore.CreateAsync();
        clock = new TestClock(new DateTimeOffset(2030, 6, 1, 23, 30, 0, TimeSpan.Zero));
        product = new Product
        {
            Name = "Roll", PriceCents = 500,
            IsAvailable = true, ImagePath = "roll.png",
        };
        store.Db.Products.Add(product);
        await store.Db.SaveChangesAsync();
    }

    [TearDown]
    public async Task TearDown() => await store.DisposeAsync();

    private StoreCalendar Calendar(string? timeZoneId = null) =>
        timeZoneId is null
            ? new StoreCalendar(store.Db, clock)
            : new StoreCalendar(store.Db, clock, MsOptions.Create(new StoreOptions { TimeZoneId = timeZoneId, }));

    [Test]
    public void TodayIsTheDayAtTheStore()
    {
        Calendar().Today.Should().Be(new DateOnly(2030, 6, 2));
        StoreCalendar newYork = Calendar("America/New_York");
        newYork.Today.Should().Be(new DateOnly(2030, 6, 1));

        clock.Now = clock.Now.AddHours(5);

        newYork.Today.Should().Be(new DateOnly(2030, 6, 2));
    }

    [Test]
    public async Task OrderKeepsTheSalePriceItWasPlacedAt()
    {
        StoreCalendar calendar = Calendar();
        PickupDay day = new()
        {
            Date = new DateOnly(2030, 6, 6),
            IsPublished = true,
            Items = [new PickupDayItem { ProductId = product.Id, SalePriceCents = 350, }],
        };
        store.Db.PickupDays.Add(day);
        await store.Db.SaveChangesAsync();
        var orders = new PickupOrders(store.Db, calendar, new CartPricing(store.Db, calendar), new Promotions(store.Db, calendar), clock);

        Order order = await orders.CreateAsync(
            "customer",
            new DateOnly(2030, 6, 6),
            new Dictionary<int, int> { [product.Id] = 2, });

        order.Items.Single().UnitPriceCents.Should().Be(350);
        order.TotalCents.Should().Be(700);

        day.Items[0].SalePriceCents = 250;
        product.PriceCents = 600;
        await store.Db.SaveChangesAsync();

        (await store.Db.OrderItems.AsNoTracking().SingleAsync()).UnitPriceCents.Should().Be(350);
    }
}
