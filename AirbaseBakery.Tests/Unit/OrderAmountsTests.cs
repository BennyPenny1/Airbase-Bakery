using AirbaseBakery.Core.Cart;

namespace AirbaseBakery.Tests.Unit;

/// <summary>How many of a bake one order can have, by its sets and smallest order.</summary>
public class OrderAmountsTests
{
    [TestCase(4, null, 6, 6)]
    [TestCase(8, null, 6, 0, TestName = "Sold out when fewer are left than the smallest order")]
    [TestCase(0, 3, 2, 0, TestName = "Sold out when less than one set is left")]
    [TestCase(null, 4, 6, 4, TestName = "One full set can still be bought")]
    [TestCase(8, 4, 11, 8)]
    [TestCase(null, null, 0, 0)]
    [TestCase(null, null, null, 100)]
    [TestCase(null, 40, null, 80)]
    public void WhatIsLeftDecidesTheMost(int? smallest, int? sets, int? left, int most) =>
        new OrderAmounts(smallest, sets).Most(left).Should().Be(most);

    [TestCase(6, 2, null, "Customers can order 6, 8, 10 and so on.")]
    [TestCase(null, 2, null, "Customers can order 2, 4, 6 and so on.")]
    [TestCase(6, null, 24, "Customers can order 6, 7, 8 and so on, up to 24.")]
    [TestCase(6, 2, 10, "Customers can order 6, 8 or 10.")]
    [TestCase(6, 2, 7, "Customers can only order 6.")]
    [TestCase(6, 2, 4, "Nobody can buy it, because the smallest order is 6.")]
    [TestCase(1, 1, null, "Customers can order any amount.")]
    [TestCase(null, null, 12, "Customers can order up to 12.")]
    [TestCase(null, 40, null, "Customers can order 40 or 80.")]
    public void TheOwnerReadsWhatCustomersCanOrder(int? smallest, int? sets, int? limit, string words) =>
        new OrderAmounts(smallest, sets).InWords(limit).Should().Be(words);

    [TestCase(4, 8, null)]
    [TestCase(4, 10, "8 or 12")]
    [TestCase(4, 3, "4")]
    [TestCase(40, 90, "80")]
    public void ALimitHasToBeFullSets(int sets, int limit, string? instead) =>
        new OrderAmounts(null, sets).Instead(limit).Should().Be(instead);

    [TestCase(4, 2, 1, 4)]
    [TestCase(4, 2, 5, 6)]
    [TestCase(5, 2, 1, 6, TestName = "An old smallest order that isn't full sets goes up")]
    public void AskingForLessGetsTheNextAmount(int smallest, int sets, int asked, int gets)
    {
        var amounts = new OrderAmounts(smallest, sets);
        amounts.AtLeast(asked).Should().Be(gets);
        amounts.WhyNot("Roll", gets).Should().BeNull();
        amounts.WhyNot("Roll", asked).Should().NotBeNull();
    }
}
