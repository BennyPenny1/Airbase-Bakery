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

    private static RewardMath Menu(int? cost = 120) => new()
    {
        Bakes = [new Product { Id = 1, Name = "Classic", PriceCents = 400, UnitCostCents = cost }, new Product { Id = 2, Name = "Orange", PriceCents = 600, UnitCostCents = cost + 60 }],
        UsualOrderCents = 2000,
        IsGuess = false
    };

    private static readonly LoyaltyProgram Program = new() { PointsPerDollar = 10, GiveBackPercent = 8 };

    [Test]
    public void AFreeBakeIsWorthItsPriceAndCostsItsIngredients()
    {
        RewardWorth worth = Menu().Work(new LoyaltyReward { FreeQuantity = 1 }, 600, Program);

        worth.ValueCents.Should().Be(500);
        worth.CostCents.Should().Be(150);
        worth.SpendCents.Should().Be(6000);
        worth.BackPercent.Should().BeApproximately(8.33m, 0.01m);
        worth.Orders.Should().Be(3);
        worth.PunchCard.Should().Be(12);
        worth.KeptCents.Should().Be(6000 * 7 / 10 - 150);
        worth.Verdict.Should().Be(RewardVerdict.OnTarget);
        worth.SuggestedPoints.Should().Be(600); // $5 is 8% of $62.50, which earns 625
    }

    [TestCase(200, RewardVerdict.Generous)]
    [TestCase(600, RewardVerdict.OnTarget)]
    [TestCase(2000, RewardVerdict.Stingy)]
    public void TheVerdictFollowsWhatTheOwnerAimsFor(int points, RewardVerdict verdict) =>
        Menu().Work(new LoyaltyReward { FreeQuantity = 1 }, points, Program).Verdict.Should().Be(verdict);

    [Test]
    public void ItWarnsWhenARewardCostsMoreThanItBringsIn()
    {
        // $10 off after spending $10 leaves $7 after ingredients, so $3 is lost.
        RewardWorth worth = Menu().Work(new LoyaltyReward { AmountOffCents = 1000 }, 100, Program);
        worth.KeptCents.Should().Be(-300);
        worth.Verdict.Should().Be(RewardVerdict.LosesMoney);
    }

    [Test]
    public void PercentOffIsWorkedOutFromAUsualOrder()
    {
        Menu().Work(new LoyaltyReward { PercentOff = 10 }, 250, Program).ValueCents.Should().Be(200);
        Menu().Work(new LoyaltyReward { PercentOff = 10, MinimumCents = 5000 }, 250, Program).ValueCents.Should().Be(500);
    }

    [Test]
    public void WithoutCostsItSaysNothingAboutWhatIsKept()
    {
        RewardWorth worth = Menu(cost: null).Work(new LoyaltyReward { FreeQuantity = 1 }, 600, Program);
        worth.CostCents.Should().BeNull();
        worth.KeptCents.Should().BeNull();
        worth.Verdict.Should().Be(RewardVerdict.OnTarget);
    }

    [Test]
    public void AnEmptyShopDoesNotBreakIt()
    {
        var empty = new RewardMath { Bakes = [], UsualOrderCents = 0, IsGuess = true };
        empty.Work(new LoyaltyReward { FreeQuantity = 1 }, 0, Program).Verdict.Should().Be(RewardVerdict.Unknown);
    }
}
