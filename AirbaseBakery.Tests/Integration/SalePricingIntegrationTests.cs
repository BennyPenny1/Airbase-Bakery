using AirbaseBakery.Core.Cart;
using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Options;
using AirbaseBakery.Core.Services;
using AirbaseBakery.Tests.TestSupport;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.DependencyInjection;

namespace AirbaseBakery.Tests;

[Category("Integration")]
public class SalePricingIntegrationTests
{
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2030, 6, 1, 23, 30, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    [Test]
    public void ApplicationLoadsConfiguredStoreTimeZone()
    {
        using var factory =
            new StoreFactory(new Dictionary<string, string?> { ["Store:TimeZoneId"] = "America/New_York", });
        using IServiceScope scope = factory.Services.CreateScope();
        StoreCalendar calendar = scope.ServiceProvider.GetRequiredService<StoreCalendar>();
        var before = DateOnly.FromDateTime(
            TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, TimeZoneInfo.FindSystemTimeZoneById("America/New_York"))
                .DateTime);
        DateOnly actual = calendar.Today;
        var after = DateOnly.FromDateTime(
            TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, TimeZoneInfo.FindSystemTimeZoneById("America/New_York"))
                .DateTime);
        (actual == before || actual == after).Should().BeTrue();
    }

    [Test]
    public void ApplicationRejectsInvalidStoreTimeZone()
    {
        using var factory =
            new StoreFactory(new Dictionary<string, string?> { ["Store:TimeZoneId"] = "Invalid/TimeZone", });
        Action start = () => { _ = factory.Services; };
        start.Should().Throw<OptionsValidationException>().WithMessage("*Store:TimeZoneId*");
    }

    [Test]
    public async Task StoreTimeZoneControlsSaleAndPickupDates()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var db =
            new StoreDbContext(new DbContextOptionsBuilder<StoreDbContext>().UseSqlite(connection).Options);
        await db.Database.MigrateAsync();
        var clock = new Clock();
        var london = new StoreCalendar(db, clock);
        london.Today.Should().Be(new DateOnly(2030, 6, 2));

        var product = new Product
        {
            Name = "Roll", PriceCents = 500, SalePriceCents = 350, SaleStartDate = new DateOnly(2030, 6, 2),
            SaleEndDate = new DateOnly(2030, 6, 2), IsAvailable = true
        };
        db.Products.Add(product);
        await db.SaveChangesAsync();
        var calendar = new StoreCalendar(
            db,
            clock,
            Options.Create(new StoreOptions { TimeZoneId = "America/New_York", }));
        calendar.Today.Should().Be(new DateOnly(2030, 6, 1));
        (await calendar.EarliestPickupAsync()).Should().Be(new DateOnly(2030, 6, 4));
        (await new CartPricing(db, calendar).PriceAsync(new Dictionary<int, int> { [product.Id] = 1, })).TotalCents
            .Should()
            .Be(500);
        clock.Now = clock.Now.AddHours(5);
        calendar.Today.Should().Be(new DateOnly(2030, 6, 2));
        (await new CartPricing(db, calendar).PriceAsync(new Dictionary<int, int> { [product.Id] = 1, })).TotalCents
            .Should()
            .Be(350);
    }

    [Test]
    public async Task CartAndOrderUseLondonDateAndPersistSaleSnapshot()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var db =
            new StoreDbContext(new DbContextOptionsBuilder<StoreDbContext>().UseSqlite(connection).Options);
        await db.Database.MigrateAsync();
        var product = new Product
        {
            Name = "Roll", PriceCents = 500, SalePriceCents = 350, SaleStartDate = new DateOnly(2030, 6, 2),
            SaleEndDate = new DateOnly(2030, 6, 2), IsAvailable = true
        };
        db.Products.Add(product);
        await db.SaveChangesAsync();
        var clock = new Clock();
        var calendar = new StoreCalendar(db, clock);
        var pricing = new CartPricing(db, calendar);
        var quantities = new Dictionary<int, int> { [product.Id] = 2, };
        (await pricing.PriceAsync(quantities)).TotalCents.Should().Be(700);
        var orders = new PickupOrders(db, calendar, pricing, clock);
        Order order = await orders.CreateAsync("customer", new DateOnly(2030, 6, 6), quantities);
        order.Items.Single().UnitPriceCents.Should().Be(350);
        clock.Now = clock.Now.AddDays(1);
        (await pricing.PriceAsync(quantities)).TotalCents.Should().Be(1000);
        product.SalePriceCents = 250;
        await db.SaveChangesAsync();
        (await db.OrderItems.AsNoTracking().SingleAsync()).UnitPriceCents.Should().Be(350);
    }
}