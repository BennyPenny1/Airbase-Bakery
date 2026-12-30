using AirbaseBakery.Core.Services;
using AirbaseBakery.Core.Models;

namespace AirbaseBakery.Tests;

[Category("Unit")]
[Category("Pricing")]
public class ProductPricingTests
{
    /// <param name="salePriceCents">The sale is on the pickup date, not on the bake.</param>
    private static PickupDayItemSnapshot OnADay(Product product, int? salePriceCents = null)
    {
        var item = new PickupDayItem { Product = product, SalePriceCents = salePriceCents };
        return new PickupDayItemSnapshot(item, product, item.GetEffectiveUnitPriceCents(product), item.IsOnSale(product), 0, null, null);
    }

    // A sale price that is missing, non-positive or not below the regular price must never reach a customer.
    [TestCase(null, 500)]
    [TestCase(-1, 500)]
    [TestCase(0, 500)]
    [TestCase(500, 500)]
    [TestCase(501, 500)]
    [TestCase(350, 350)]
    public void OnlyALowerSalePriceIsCharged(int? salePriceCents, long expectedCents) =>
        OnADay(new Product { PriceCents = 500 }, salePriceCents).CalculateLineTotalCents(1).Should().Be(expectedCents);

    private static Product WithRollingPricing(int priceCents = 500, int startQty = 4, int extraCents = 350) =>
        new()
        {
            PriceCents = priceCents,
            RollingPriceStartQuantity = startQty,
            RollingAdditionalPriceCents = extraCents,
        };

    [TestCase(0, 0)]
    [TestCase(-2, 0)]
    [TestCase(1, 500)]
    [TestCase(3, 1500)]
    [TestCase(4, 2000)]
    [TestCase(5, 2350)]
    [TestCase(6, 2700)]
    [TestCase(7, 3050)]
    [TestCase(12, 4800)]
    public void RollingPricingAppliesLowerPriceOnlyAfterThreshold(int quantity, long expectedTotal)
    {
        Product product = WithRollingPricing();

        OnADay(product).HasRollingPricing.Should().BeTrue();
        OnADay(product).CalculateLineTotalCents(quantity).Should().Be(expectedTotal);
    }

    [TestCase(null, 350)]
    [TestCase(0, 350)]
    [TestCase(-1, 350)]
    [TestCase(4, null)]
    [TestCase(4, 0)]
    [TestCase(4, -50)]
    [TestCase(4, 500)]
    [TestCase(4, 600)]
    public void UnusableRollingPricingFallsBackToBasePrice(int? startQty, int? extraCents)
    {
        var product = new Product
        {
            PriceCents = 500,
            RollingPriceStartQuantity = startQty,
            RollingAdditionalPriceCents = extraCents,
        };

        OnADay(product).HasRollingPricing.Should().BeFalse();
        OnADay(product).CalculateLineTotalCents(6).Should().Be(3000);
    }

    [Test]
    public void RollingPricingUsesActiveSaleAsBasePriceAndNeverOvercharges()
    {
        Product product = WithRollingPricing(priceCents: 500, startQty: 4, extraCents: 350);

        // Active sale ($4.00) still above rolling extra ($3.50): 4 * 400 + 2 * 350 = 2300.
        OnADay(product, 400).HasRollingPricing.Should().BeTrue();
        OnADay(product, 400).CalculateLineTotalCents(6).Should().Be(2300);

        // If sale price ($3.00) is lower than rolling extra ($3.50), rolling pricing does not apply.
        OnADay(product, 300).HasRollingPricing.Should().BeFalse();
        OnADay(product, 300).CalculateLineTotalCents(6).Should().Be(1800);
    }

    [Test]
    public void OrderItemLineTotalPrefersExplicitTotalAndSupportsLegacyNullItems()
    {
        var order = new Order
        {
            Items =
            [
                new OrderItem { ProductName = "Rolling roll", Quantity = 7, UnitPriceCents = 500, LineTotalCents = 3050, },
                new OrderItem { ProductName = "Legacy roll", Quantity = 2, UnitPriceCents = 425, LineTotalCents = null, },
            ],
        };

        order.Items[0].GetLineTotalCents().Should().Be(3050);
        order.Items[1].GetLineTotalCents().Should().Be(850);
        order.SubtotalCents.Should().Be(3900);
        order.TotalCents.Should().Be(3900);
    }
}
