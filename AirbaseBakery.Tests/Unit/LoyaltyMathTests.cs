using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Services;

namespace AirbaseBakery.Tests.Unit;

/// <summary>Adding up points, and what the reward calculator tells the owner.</summary>
public class LoyaltyMathTests
{
    private static readonly DateOnly Today = new(2026, 12, 25);

    private static LoyaltyEntry Entry(int points, DateOnly on) => new() { Points = points, SpendableOn = on };

    [Test]
    public void PointsForAnOrderAreReadyOnItsPickupDay()
    {
        LoyaltyEntry[] entries = [Entry(100, Today), Entry(50, Today.AddDays(1)), Entry(-30, Today)];
        LoyaltyBalance.Of(entries, null, Today).Should().Be(new LoyaltyBalance(70, 50, null));
        LoyaltyBalance.Of(entries, null, Today.AddDays(1)).Should().Be(new LoyaltyBalance(120, 0, null));
    }

    [Test]
    public void ALongGapWithoutAnOrderLosesTheOldPointsOnly()
    {
        LoyaltyEntry[] entries = [Entry(100, Today.AddMonths(-14)), Entry(40, Today.AddMonths(-2))];
        LoyaltyBalance.Of(entries, 6, Today).Should().Be(new LoyaltyBalance(40, 0, Today.AddMonths(4)));
        LoyaltyBalance.Of(entries, 12, Today).Ready.Should().Be(140, "the gap was exactly as long as allowed");
        LoyaltyBalance.Of(entries, null, Today).Ready.Should().Be(140);
        LoyaltyBalance.Of(entries, 6, Today.AddMonths(4)).Ready.Should().Be(40);
        LoyaltyBalance.Of(entries, 6, Today.AddMonths(4).AddDays(1)).Ready.Should().Be(0);
    }

    [Test]
    public void TakingARewardAndGivingItBackDoesntKeepPointsAlive()
    {
        LoyaltyEntry[] entries =
        [
            Entry(100, Today.AddMonths(-5)),
            new() { Points = -50, SpendableOn = Today, Key = "claim:A" }, new() { Points = 50, SpendableOn = Today, Key = "return:A" }
        ];
        LoyaltyBalance.Of(entries, 6, Today).Should().Be(new LoyaltyBalance(100, 0, Today.AddMonths(1)));
    }

    [Test]
    public void ABalanceIsNeverShownBelowZeroButWhatIsOwedIs() =>
        LoyaltyBalance.Of([Entry(50, Today), Entry(-100, Today)], null, Today).Should().Be(LoyaltyBalance.None with { Owed = 50 });

    private static Product[] Menu(int? cost) =>
        [new() { Name = "Classic", PriceCents = 400, UnitCostCents = cost }, new() { Name = "Orange", PriceCents = 600, UnitCostCents = cost + 60 }];

    [Test]
    public void AFreeRollCostsItsIngredients()
    {
        RewardMath math = RewardMath.Work(Menu(120), 250, 5);

        math.Should().Be(new RewardMath(5000, 3500, 150));
        math.LeftCents.Should().Be(3350);
    }

    [Test]
    public void WithoutCostsItOnlySaysWhatTheySpend()
    {
        RewardMath.Work(Menu(null), 250, 3).Should().Be(new RewardMath(8334, null, null));
        RewardMath.Work([], 250, 5).LeftCents.Should().BeNull();
    }
}
