using AirbaseBakery.Core.Models;

namespace AirbaseBakery.Tests.Unit;

public class BakeCountTests
{
    [Test]
    public void CountsAreNamedAfterTheTypeOfBake()
    {
        BakeCount.Of(1, ProductType.CinnamonRoll).Should().Be("1 roll");
        BakeCount.Of(24, ProductType.Cookie).Should().Be("24 cookies");
        BakeCount.OfAll([]).Should().Be("0 bakes");
        BakeCount.OfAll([(ProductType.CinnamonRoll, 20), (ProductType.Cookie, 12), (ProductType.DinnerRoll, 10)])
            .Should().Be("30 rolls and 12 cookies");
        BakeCount.OfAll([(ProductType.Cookie, 12), (ProductType.Other, 1), (null, 2), (ProductType.DinnerRoll, 0)])
            .Should().Be("12 cookies and 3 items");
    }
}
