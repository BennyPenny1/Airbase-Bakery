using AirbaseBakery.Core.Cart;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Services;
using AirbaseBakery.Tests.TestSupport;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.Tests;

/// <summary>The rules for turning a cart into a pending pickup order, against a real migrated SQLite database.</summary>
[Category("Integration")]
[Category("Checkout")]
public class OrderCreationTests
{
    private static readonly DateOnly BlockedDate = new(2030, 4, 3);
    private static readonly DateOnly OpenDate = new(2030, 4, 4);

    private InMemoryStore store = null!;
    private TestClock clock = null!;
    private Product roll = null!;
    private Product hidden = null!;
    private PickupOrders orders = null!;

    [SetUp]
    public async Task SetUp()
    {
        store = await InMemoryStore.CreateAsync();
        clock = new TestClock(new DateTimeOffset(2030, 3, 30, 23, 30, 0, TimeSpan.Zero));
        roll = new Product { Name = "Roll", PriceCents = 425, UnitCostCents = 125, IsAvailable = true, ImagePath = "roll.png", };
        hidden = new Product { Name = "Hidden", PriceCents = 100, IsAvailable = false, };
        store.Db.Products.AddRange(roll, hidden);
        store.Db.BlockedDates.Add(new BlockedDate { Date = BlockedDate, });
        foreach (DateOnly date in new[] { BlockedDate, OpenDate, })
        {
            store.Db.PickupDays.Add(new PickupDay
            {
                Date = date,
                IsPublished = true,
                Items = [new PickupDayItem { Product = roll, }],
            });
        }

        await store.Db.SaveChangesAsync();
        orders = new PickupOrders(store.Db, new StoreCalendar(store.Db, clock), new CartPricing(store.Db), new Promotions(store.Db, new StoreCalendar(store.Db, clock)), clock);
    }

    [TearDown]
    public async Task TearDown() => await store.DisposeAsync();

    private Task<Order> PlaceAsync(DateOnly pickup, Product product, int quantity = 1) =>
        orders.CreateAsync("customer", pickup, new Dictionary<int, int> { [product.Id] = quantity, });

    [Test]
    public async Task ADateThatWasNeverScheduledIsRejected() =>
        await FluentActions.Awaiting(() => PlaceAsync(new DateOnly(2030, 4, 5), roll))
            .Should()
            .ThrowAsync<ArgumentException>();

    [Test]
    public async Task BlockedPickupDateIsRejected() =>
        await FluentActions.Awaiting(() => PlaceAsync(BlockedDate, roll)).Should().ThrowAsync<ArgumentException>();

    [Test]
    public async Task AnUnpaidCheckoutHoldsItsRollsButNotAgainstTheSameCustomer()
    {
        PickupDay day = await store.Db.PickupDays.SingleAsync(d => d.Date == OpenDate);
        day.MaxTotalRolls = 10;
        await store.Db.SaveChangesAsync();
        await PlaceAsync(OpenDate, roll, 8);

        await FluentActions
            .Awaiting(() => orders.CreateAsync("someone-else", OpenDate, new Dictionary<int, int> { [roll.Id] = 3, }))
            .Should()
            .ThrowAsync<ArgumentException>()
            .WithMessage("Only 2 left in total*");

        var schedule = new PickupScheduleService(store.Db, new StoreCalendar(store.Db, clock)) { CurrentCustomerId = "customer", };
        (await schedule.GetPickupDayAsync(OpenDate))!.TotalRemaining.Should().Be(10);
    }

    [Test]
    public async Task RollsOfAFlavorTakenOffTheDateStillCountTowardItsMaximum()
    {
        PickupDay day = await store.Db.PickupDays.Include(d => d.Items).SingleAsync(d => d.Date == OpenDate);
        day.MaxTotalRolls = 10;
        var loaf = new Product { Name = "Loaf", PriceCents = 300, IsAvailable = true, ImagePath = "roll.png", };
        day.Items.Add(new PickupDayItem { Product = loaf, });
        await store.Db.SaveChangesAsync();
        await PlaceAsync(OpenDate, loaf, 9);
        store.Db.PickupDayItems.Remove(day.Items.Single(i => i.ProductId == loaf.Id));
        await store.Db.SaveChangesAsync();

        await FluentActions
            .Awaiting(() => orders.CreateAsync("someone-else", OpenDate, new Dictionary<int, int> { [roll.Id] = 2, }))
            .Should()
            .ThrowAsync<ArgumentException>()
            .WithMessage("Only 1 left in total*");
    }

    [Test]
    public async Task ABakeThatIsNotOnTheDateCannotBeOrdered() =>
        await FluentActions.Awaiting(() => PlaceAsync(OpenDate, hidden))
            .Should()
            .ThrowAsync<ArgumentException>();

    [Test]
    public async Task QuantityAboveTheMaximumIsRejected() =>
        await FluentActions
            .Awaiting(() => PlaceAsync(OpenDate, roll, CartLimits.MaxQuantityPerProduct + 1))
            .Should()
            .ThrowAsync<ArgumentException>();

    [Test]
    public async Task ValidOrderIsPendingAndPricedOnTheServer()
    {
        Order order = await PlaceAsync(OpenDate, roll, 2);

        order.PaymentStatus.Should().Be(PaymentStatuses.Pending);
        order.Items.Should().ContainSingle().Which.UnitPriceCents.Should().Be(425);
        order.TotalCents.Should().Be(850);
    }

    [Test]
    public async Task OrderKeepsItsPriceAndCostWhenTheProductChangesLater()
    {
        await PlaceAsync(OpenDate, roll);

        roll.PriceCents = 500;
        roll.UnitCostCents = 150;
        await store.Db.SaveChangesAsync();

        OrderItem item = await store.Db.OrderItems.AsNoTracking().SingleAsync();
        item.UnitPriceCents.Should().Be(425);
        item.UnitCostCents.Should().Be(125);
    }
}

/// <summary>Cart totals always come from the database, never from the client.</summary>
[Category("Integration")]
[Category("Cart")]
public class CartPricingTests
{
    private InMemoryStore store = null!;

    [SetUp]
    public async Task SetUp() => store = await InMemoryStore.CreateAsync();

    [TearDown]
    public async Task TearDown() => await store.DisposeAsync();

    private static readonly DateOnly Day = new(2099, 1, 2);

    private async Task OnADayAsync(params Product[] bakes)
    {
        store.Db.PickupDays.Add(new PickupDay { Date = Day, IsPublished = true, Items = [.. bakes.Select(b => new PickupDayItem { Product = b })] });
        await store.Db.SaveChangesAsync();
    }

    [Test]
    public async Task TotalIsTheSumOfEveryLine()
    {
        var roll = new Product { Name = "Roll", PriceCents = 425, IsAvailable = true, ImagePath = "roll.png", };
        var loaf = new Product { Name = "Loaf", PriceCents = 300, IsAvailable = true, ImagePath = "roll.png", };
        store.Db.Products.AddRange(roll, loaf);
        await OnADayAsync(roll, loaf);

        CartSummary summary = await new CartPricing(store.Db).PriceAsync(
            new Dictionary<int, int> { [roll.Id] = 2, [loaf.Id] = 3, }, Day);

        summary.TotalCents.Should().Be(2 * 425 + 3 * 300);
    }

    [Test]
    public async Task QuantityIsCappedAtTheMaximumPerProduct()
    {
        var roll = new Product { Name = "Roll", PriceCents = 425, IsAvailable = true, ImagePath = "roll.png", };
        store.Db.Products.Add(roll);
        await OnADayAsync(roll);

        CartSummary summary = await new CartPricing(store.Db).PriceAsync(new Dictionary<int, int> { [roll.Id] = 500, }, Day);

        summary.Lines.Should().ContainSingle().Which.Quantity.Should().Be(CartLimits.MaxQuantityPerProduct);
        summary.TotalCents.Should().Be(CartLimits.MaxQuantityPerProduct * 425);
    }

    [Test]
    public async Task UnavailableAndUnknownProductsAreFlaggedAndNotPriced()
    {
        var roll = new Product { Name = "Roll", PriceCents = 425, IsAvailable = true, ImagePath = "roll.png", };
        var hidden = new Product { Name = "Hidden", PriceCents = 100, IsAvailable = false, };
        store.Db.Products.AddRange(roll, hidden);
        await OnADayAsync(roll);
        const int unknownId = 9999;

        CartSummary summary = await new CartPricing(store.Db).PriceAsync(
            new Dictionary<int, int> { [roll.Id] = 1, [hidden.Id] = 1, [unknownId] = 1, }, Day);

        summary.Lines.Should().ContainSingle().Which.ProductId.Should().Be(roll.Id);
        summary.UnavailableProductIds.Should().BeEquivalentTo([hidden.Id, unknownId,]);
        summary.TotalCents.Should().Be(425);
    }
}
