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

    private InMemoryStore store = null!;
    private Product roll = null!;
    private Product hidden = null!;
    private PickupOrders orders = null!;

    [SetUp]
    public async Task SetUp()
    {
        store = await InMemoryStore.CreateAsync();
        // 23:30 UTC on 30 March 2030 is still 30 March in London (clocks go forward at 01:00 UTC on the 31st),
        // so with three days' notice the earliest pickup is 2 April.
        var clock = new TestClock(new DateTimeOffset(2030, 3, 30, 23, 30, 0, TimeSpan.Zero));
        roll = new Product { Name = "Roll", PriceCents = 425, UnitCostCents = 125, IsAvailable = true, };
        hidden = new Product { Name = "Hidden", PriceCents = 100, IsAvailable = false, };
        store.Db.Products.AddRange(roll, hidden);
        store.Db.BlockedDates.Add(new BlockedDate { Date = BlockedDate, });
        await store.Db.SaveChangesAsync();
        orders = new PickupOrders(store.Db, new StoreCalendar(store.Db, clock), new CartPricing(store.Db), clock);
    }

    [TearDown]
    public async Task TearDown() => await store.DisposeAsync();

    private Task<Order> PlaceAsync(DateOnly pickup, Product product, int quantity = 1) =>
        orders.CreateAsync("customer", pickup, new Dictionary<int, int> { [product.Id] = quantity, });

    [Test]
    public async Task PickupInsideTheNoticePeriodIsRejected() =>
        await FluentActions.Awaiting(() => PlaceAsync(new DateOnly(2030, 4, 1), roll))
            .Should()
            .ThrowAsync<ArgumentException>();

    [Test]
    public async Task EarliestPickupAfterTheNoticePeriodIsAccepted()
    {
        Order order = await PlaceAsync(new DateOnly(2030, 4, 2), roll);

        order.PickupDate.Should().Be(new DateOnly(2030, 4, 2));
    }

    [Test]
    public async Task BlockedPickupDateIsRejected() =>
        await FluentActions.Awaiting(() => PlaceAsync(BlockedDate, roll)).Should().ThrowAsync<ArgumentException>();

    [Test]
    public async Task HiddenProductCannotBeOrdered() =>
        await FluentActions.Awaiting(() => PlaceAsync(new DateOnly(2030, 4, 4), hidden))
            .Should()
            .ThrowAsync<ArgumentException>();

    [Test]
    public async Task QuantityAboveTheMaximumIsRejected() =>
        await FluentActions
            .Awaiting(() => PlaceAsync(new DateOnly(2030, 4, 4), roll, CartLimits.MaxQuantityPerProduct + 1))
            .Should()
            .ThrowAsync<ArgumentException>();

    [Test]
    public async Task ValidOrderIsPendingAndPricedOnTheServer()
    {
        Order order = await PlaceAsync(new DateOnly(2030, 4, 4), roll, 2);

        order.PaymentStatus.Should().Be(PaymentStatuses.Pending);
        order.Items.Should().ContainSingle().Which.UnitPriceCents.Should().Be(425);
        order.TotalCents.Should().Be(850);
    }

    [Test]
    public async Task OrderKeepsItsPriceAndCostWhenTheProductChangesLater()
    {
        await PlaceAsync(new DateOnly(2030, 4, 4), roll);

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

    [Test]
    public async Task TotalIsTheSumOfEveryLine()
    {
        var roll = new Product { Name = "Roll", PriceCents = 425, IsAvailable = true, };
        var loaf = new Product { Name = "Loaf", PriceCents = 300, IsAvailable = true, };
        store.Db.Products.AddRange(roll, loaf);
        await store.Db.SaveChangesAsync();

        CartSummary summary = await new CartPricing(store.Db).PriceAsync(
            new Dictionary<int, int> { [roll.Id] = 2, [loaf.Id] = 3, });

        summary.TotalCents.Should().Be(2 * 425 + 3 * 300);
    }

    [Test]
    public async Task QuantityIsCappedAtTheMaximumPerProduct()
    {
        var roll = new Product { Name = "Roll", PriceCents = 425, IsAvailable = true, };
        store.Db.Products.Add(roll);
        await store.Db.SaveChangesAsync();

        CartSummary summary = await new CartPricing(store.Db).PriceAsync(new Dictionary<int, int> { [roll.Id] = 500, });

        summary.Lines.Should().ContainSingle().Which.Quantity.Should().Be(CartLimits.MaxQuantityPerProduct);
        summary.TotalCents.Should().Be(CartLimits.MaxQuantityPerProduct * 425);
    }

    [Test]
    public async Task UnavailableAndUnknownProductsAreFlaggedAndNotPriced()
    {
        var roll = new Product { Name = "Roll", PriceCents = 425, IsAvailable = true, };
        var hidden = new Product { Name = "Hidden", PriceCents = 100, IsAvailable = false, };
        store.Db.Products.AddRange(roll, hidden);
        await store.Db.SaveChangesAsync();
        const int unknownId = 9999;

        CartSummary summary = await new CartPricing(store.Db).PriceAsync(
            new Dictionary<int, int> { [roll.Id] = 1, [hidden.Id] = 1, [unknownId] = 1, });

        summary.Lines.Should().ContainSingle().Which.ProductId.Should().Be(roll.Id);
        summary.UnavailableProductIds.Should().BeEquivalentTo([hidden.Id, unknownId,]);
        summary.TotalCents.Should().Be(425);
    }
}
