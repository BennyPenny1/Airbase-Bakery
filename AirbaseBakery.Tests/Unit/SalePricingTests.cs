using AirbaseBakery.Core.Models;

namespace AirbaseBakery.Tests;

public class SalePricingTests
{
    [Test]
    public void SaleRangeIsInclusiveAndInvalidSalesUseRegularPrice()
    {
        var start = new DateOnly(2030, 4, 1);
        var product = new Product
            { PriceCents = 500, SalePriceCents = 350, SaleStartDate = start, SaleEndDate = start.AddDays(1), };
        product.GetPriceCents(start.AddDays(-1)).Should().Be(500);
        product.GetPriceCents(start).Should().Be(350);
        product.GetPriceCents(start.AddDays(1)).Should().Be(350);
        product.GetPriceCents(start.AddDays(2)).Should().Be(500);
        product.SaleEndDate = start;
        product.IsSaleActive(start).Should().BeTrue();
        product.SaleEndDate = start.AddDays(-1);
        product.IsSaleActive(start).Should().BeFalse();
        product.SaleEndDate = null;
        product.IsSaleActive(start).Should().BeFalse();
        product.SaleEndDate = start;
        product.SaleStartDate = null;
        product.IsSaleActive(start).Should().BeFalse();
        product.SaleStartDate = start;
        foreach (int? price in new int?[] { null, -1, 0, 500, 501, })
        {
            product.SalePriceCents = price;
            product.GetPriceCents(start).Should().Be(500);
        }
    }
}