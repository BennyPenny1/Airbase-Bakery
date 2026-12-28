using AirbaseBakery.Core.Services;
using AirbaseBakery.Core.Models;

namespace AirbaseBakery.Tests;

[Category("Unit")]
[Category("Pricing")]
public class ProductPricingTests
{
    private static readonly DateOnly Start = new(2030, 4, 1);
    private static readonly DateOnly End = Start.AddDays(1);

    private static Product OnSale() =>
        new() { PriceCents = 500, SalePriceCents = 350, SaleStartDate = Start, SaleEndDate = End, };

    [TestCase(-1, 500, TestName = "DayBeforeTheSaleUsesTheRegularPrice")]
    [TestCase(0, 350, TestName = "FirstDayOfTheSaleUsesTheSalePrice")]
    [TestCase(1, 350, TestName = "LastDayOfTheSaleUsesTheSalePrice")]
    [TestCase(2, 500, TestName = "DayAfterTheSaleUsesTheRegularPrice")]
    public void SaleDatesAreInclusive(int daysFromStart, int expectedCents) =>
        OnSale().GetPriceCents(Start.AddDays(daysFromStart)).Should().Be(expectedCents);

    [Test]
    public void SaleOnASingleDayIsActiveOnThatDay()
    {
        Product product = OnSale();
        product.SaleEndDate = Start;

        product.IsSaleActive(Start).Should().BeTrue();
    }

    [Test]
    public void SaleEndingBeforeItStartsIsNeverActive()
    {
        Product product = OnSale();
        product.SaleEndDate = Start.AddDays(-1);

        product.IsSaleActive(Start).Should().BeFalse();
    }

    [Test]
    public void SaleWithoutAnEndDateIsNotActive()
    {
        Product product = OnSale();
        product.SaleEndDate = null;

        product.IsSaleActive(Start).Should().BeFalse();
    }

    [Test]
    public void SaleWithoutAStartDateIsNotActive()
    {
        Product product = OnSale();
        product.SaleStartDate = null;

        product.IsSaleActive(Start).Should().BeFalse();
    }

    // A sale price that is missing, non-positive or not below the regular price must never reach a customer.
    [TestCase(null)]
    [TestCase(-1)]
    [TestCase(0)]
    [TestCase(500)]
    [TestCase(501)]
    public void UnusableSalePriceFallsBackToTheRegularPrice(int? salePriceCents)
    {
        Product product = OnSale();
        product.SalePriceCents = salePriceCents;

        product.GetPriceCents(Start).Should().Be(500);
    }

    private static PickupDayItemSnapshot OnADay(Product product) =>
        new(new PickupDayItem { Product = product }, product, product.GetPriceCents(Start), product.IsSaleActive(Start), 0, null, null, 100);

    private static Product WithRollingPricing(int priceCents = 500, int startQty = 4, int extraCents = 350) =>
        new()
        {
            PriceCents = priceCents,
            RollingPriceStartQuantity = startQty,
            RollingAdditionalPriceCents = extraCents,
        };

    [TestCase(0, 0, 0)]
    [TestCase(-2, 0, 0)]
    [TestCase(1, 500, 0)]
    [TestCase(3, 1500, 0)]
    [TestCase(4, 2000, 0)]
    [TestCase(5, 2350, 150)]
    [TestCase(6, 2700, 300)]
    [TestCase(7, 3050, 450)]
    [TestCase(12, 4800, 1200)]
    public void RollingPricingAppliesLowerPriceOnlyAfterThreshold(int quantity, long expectedTotal, long expectedSavings)
    {
        Product product = WithRollingPricing();

        OnADay(product).HasRollingPricing.Should().BeTrue();
        OnADay(product).CalculateLineTotalCents(quantity).Should().Be(expectedTotal);
        OnADay(product).CalculateSavingsCents(quantity).Should().Be(expectedSavings);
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
        OnADay(product).CalculateSavingsCents(6).Should().Be(0);
    }

    [Test]
    public void RollingPricingUsesActiveSaleAsBasePriceAndNeverOvercharges()
    {
        Product product = WithRollingPricing(priceCents: 500, startQty: 4, extraCents: 350);
        product.SalePriceCents = 400;
        product.SaleStartDate = Start;
        product.SaleEndDate = End;

        // Active sale ($4.00) still above rolling extra ($3.50): 4 * 400 + 2 * 350 = 2300, saving 100 vs 6 * 400.
        OnADay(product).HasRollingPricing.Should().BeTrue();
        OnADay(product).CalculateLineTotalCents(6).Should().Be(2300);
        OnADay(product).CalculateSavingsCents(6).Should().Be(100);

        // If sale price ($3.00) is lower than rolling extra ($3.50), rolling pricing does not apply.
        product.SalePriceCents = 300;
        OnADay(product).HasRollingPricing.Should().BeFalse();
        OnADay(product).CalculateLineTotalCents(6).Should().Be(1800);
        OnADay(product).CalculateSavingsCents(6).Should().Be(0);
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
