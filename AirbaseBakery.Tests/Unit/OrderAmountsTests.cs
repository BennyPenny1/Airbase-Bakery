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
    [TestCase(6, 4, 12, 10, TestName = "Orders start at the smallest and go up by the set size")]
    [TestCase(6, 4, 5, 0)]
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
    [TestCase(6, 4, null, "Customers can order 6, 10, 14 and so on.")]
    [TestCase(6, 4, 12, "Customers can order 6 or 10.")]
    public void TheOwnerReadsWhatCustomersCanOrder(int? smallest, int? sets, int? limit, string words) =>
        new OrderAmounts(smallest, sets).InWords(limit).Should().Be(words);

    [TestCase(4, 2, 8, 4, "8, 12, 16")]
    [TestCase(4, 2, null, null, "4, 6, 8")]
    [TestCase(null, 2, null, 4, "4, 8, 12", TestName = "Usual sets aren't a smallest order")]
    [TestCase(6, 2, null, 8, "8, 16, 24", TestName = "A usual smallest order is at least one private set")]
    [TestCase(12, 2, null, 4, "12, 16, 20")]
    [TestCase(null, 4, 8, null, "8, 12, 16")]
    [TestCase(4, 2, 1, 1, null, TestName = "Any amount on private pickups")]
    public void PrivatePickupsStartFromTheUsualAmounts(int? smallest, int? sets, int? privateSmallest, int? privateSets, string? first) =>
        new OrderAmounts(smallest, sets).ForPrivatePickup(privateSmallest, privateSets).InWords()
            .Should().Be(first is null ? "Customers can order any amount." : $"Customers can order {first} and so on.");

    [TestCase(14, null, TestName = "10 of one and 4 of the other")]
    [TestCase(13, "12 or 14")]
    [TestCase(3, "4")]
    [TestCase(5000, null)]
    public void OneBakeCanFillWhatAnotherLeavesOver(int total, string? instead) =>
        OrderAmounts.InsteadOfTotal(total, [new(new OrderAmounts(4, 2)), new(new OrderAmounts(6, 4))]).Should().Be(instead);

    [Test]
    public void EachBakesOwnLimitsCount()
    {
        var pairs = new OrderAmounts(null, 2);
        var single = OrderAmounts.Any;
        OrderAmounts.InsteadOfTotal(9, [new(pairs), new(single, null, 1)]).Should().BeNull("the single one fills it");
        OrderAmounts.InsteadOfTotal(9, [new(new OrderAmounts(null, 4)), new(single, null, 2)]).Should().BeNull();
        OrderAmounts.InsteadOfTotal(11, [new(new OrderAmounts(null, 4)), new(single, null, 2)]).Should().Be("10 or 12");
        OrderAmounts.InsteadOfTotal(12, [new(new OrderAmounts(6, 4))]).Should().BeNull("two people can buy 6 each");
        OrderAmounts.InsteadOfTotal(25, [new(pairs, null, 10), new(single, null, 5)]).Should().BeNull("their own limits stop orders first");
    }

    [Test]
    public void AHugeLimitIsNotWorkedOut()
    {
        var pairs = new OrderAmounts(null, 2);
        foreach (int total in new[] { int.MaxValue, int.MaxValue - 1, 999_999_999, CartLimits.MaxPerPickupDate + 1, 0, -1, int.MinValue })
        {
            OrderAmounts.InsteadOfTotal(total, [new(pairs)]).Should().BeNull();
        }

        OrderAmounts.InsteadOfTotal(CartLimits.MaxPerPickupDate - 1, [new(pairs)]).Should().Be("4998 or 5000");
        pairs.InWords(int.MaxValue).Should().Be("Customers can order 2, 4, 6 and so on.");
    }

    [TestCase(6, 4, 14, new[] { 6, 10, 14 })]
    [TestCase(null, null, 3, new[] { 1, 2, 3 })]
    [TestCase(6, 4, 5, new int[0])]
    public void EveryAmountUpToALimit(int? smallest, int? sets, int most, int[] amounts) =>
        new OrderAmounts(smallest, sets).Choices(most).Should().Equal(amounts);

    [TestCase(4, 2, 1, 4)]
    [TestCase(4, 2, 5, 6)]
    [TestCase(6, 4, 7, 10)]
    public void AskingForLessGetsTheNextAmount(int smallest, int sets, int asked, int gets)
    {
        var amounts = new OrderAmounts(smallest, sets);
        amounts.AtLeast(asked).Should().Be(gets);
        amounts.WhyNot("Roll", gets).Should().BeNull();
        amounts.WhyNot("Roll", asked).Should().NotBeNull();
    }
}
