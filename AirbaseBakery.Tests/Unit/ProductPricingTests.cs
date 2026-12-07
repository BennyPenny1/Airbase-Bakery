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
}
