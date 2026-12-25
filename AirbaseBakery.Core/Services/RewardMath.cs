using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.Core.Services;

public enum RewardVerdict
{
    /// <summary>There is nothing to work it out from yet.</summary>
    Unknown,
    LosesMoney,
    Generous,
    OnTarget,

    /// <summary>Customers get so little back that few will bother.</summary>
    Stingy
}

/// <summary>What a reward is worth, and what someone has to spend to get it.</summary>
/// <param name="ValueCents">What it saves the customer.</param>
/// <param name="CostCents">What it costs the bakery: ingredients for a free bake, the money itself for a discount. Null when a bake has no cost filled in.</param>
/// <param name="SpendCents">What someone spends to earn the points.</param>
/// <param name="BackPercent">The value out of that spending.</param>
/// <param name="Orders">Usual orders until they have the points.</param>
/// <param name="KeptCents">What is left of that spending after ingredients and the reward. Null without costs.</param>
/// <param name="SuggestedPoints">The points that give back what the owner aims for.</param>
public sealed record RewardWorth(
    RewardVerdict Verdict, long ValueCents, long? CostCents, long SpendCents, decimal BackPercent, decimal Orders, long? KeptCents, int SuggestedPoints)
{
    /// <summary>The card people know: buy this many, get one free.</summary>
    public int PunchCard => ValueCents > 0 ? (int)Math.Max(1, Math.Round((decimal)SpendCents / ValueCents)) : 0;
}

/// <summary>Works out what rewards are worth from the menu and past orders, to help the owner price them.</summary>
public sealed class RewardMath
{
    /// <summary>With fewer orders than this, one big one would throw off the average.</summary>
    private const int EnoughOrders = 5;

    /// <summary>Guess for a usual order before there are enough of them.</summary>
    private const int GuessedBakes = 4;

    public required IReadOnlyList<Product> Bakes { get; init; }
    public required long UsualOrderCents { get; init; }

    /// <summary>True while the usual order is still a guess.</summary>
    public required bool IsGuess { get; init; }

    /// <summary>What ingredients take out of each dollar, or null when no bake has its cost filled in.</summary>
    public decimal? CostShare
    {
        get
        {
            List<Product> known = Bakes.Where(b => b.UnitCostCents is not null && b.PriceCents > 0).ToList();
            return known.Count == 0 ? null : (decimal)known.Sum(b => b.UnitCostCents!.Value) / known.Sum(b => b.PriceCents);
        }
    }

    public static async Task<RewardMath> LoadAsync(StoreDbContext db, CancellationToken cancellationToken = default)
    {
        List<Product> bakes = await db.Products.AsNoTracking().Where(p => p.IsAvailable && p.PriceCents > 0).OrderBy(p => p.Name).ToListAsync(cancellationToken);
        List<Order> recent = await db.Orders.AsNoTracking().Include(o => o.Items)
            .Where(o => o.PaymentStatus == PaymentStatuses.Paid && o.CustomRequestId == null)
            .OrderByDescending(o => o.Id).Take(200).ToListAsync(cancellationToken);
        bool isGuess = recent.Count < EnoughOrders;
        long usual = isGuess
            ? bakes.Count == 0 ? 0 : (long)bakes.Average(b => b.PriceCents) * GuessedBakes
            : (long)recent.Average(o => o.SubtotalCents);
        return new RewardMath { Bakes = bakes, UsualOrderCents = usual, IsGuess = isGuess };
    }

    public RewardWorth Work(OfferRules offer, int points, LoyaltyProgram program)
    {
        List<Product> counts = Bakes.Where(b => offer.BakeIds.Count == 0 || offer.BakeIds.Contains(b.Id)).ToList();
        long price = counts.Count == 0 ? 0 : (long)Math.Round(counts.Average(b => (decimal)b.PriceCents));
        // Their own costs where the owner filled them in, and the usual share of the price for the rest.
        long? ingredients = CostShare is { } share && counts.Count > 0
            ? (long)Math.Round(counts.Average(b => b.UnitCostCents ?? b.PriceCents * share))
            : null;
        long order = Math.Max(UsualOrderCents, offer.MinimumCents ?? 0);
        (long value, long? cost) = offer.Kind switch
        {
            PromoKinds.Percent => Same((long)Math.Round(order * (offer.PercentOff ?? 0) / 100m)),
            PromoKinds.Amount => Same(offer.AmountOffCents ?? 0),
            PromoKinds.Gift when offer.GiftProductId is { } id => FromMenu(Bakes.FirstOrDefault(b => b.Id == id)),
            PromoKinds.Gift => (offer.GiftCostCents ?? 0, offer.GiftCostCents),
            _ => (price * (offer.FreeQuantity ?? 1), ingredients * (offer.FreeQuantity ?? 1))
        };

        int rate = Math.Max(1, program.PointsPerDollar);
        long spend = (long)points * 100 / rate;
        decimal back = spend > 0 ? value * 100m / spend : 0;
        long? kept = CostShare is { } taken && cost is { } costs ? (long)Math.Round(spend * (1 - taken)) - costs : null;
        decimal aim = program.GiveBackPercent;
        int suggested = aim > 0 && value > 0 ? Rounded(value / aim * rate) : 0;
        RewardVerdict verdict = value <= 0 || points <= 0 ? RewardVerdict.Unknown
            : kept < 0 ? RewardVerdict.LosesMoney
            : back > aim * 1.4m ? RewardVerdict.Generous
            : back < aim * 0.6m ? RewardVerdict.Stingy
            : RewardVerdict.OnTarget;
        return new RewardWorth(verdict, value, cost, spend, back, UsualOrderCents > 0 ? (decimal)spend / UsualOrderCents : 0, kept, suggested);

        // Money off is money the bakery doesn't get, so it costs what it's worth.
        static (long, long?) Same(long cents) => (cents, cents);

        (long, long?) FromMenu(Product? bake) =>
            bake is null ? (0, null) : (bake.PriceCents, bake.UnitCostCents ?? (CostShare is { } part ? (long?)Math.Round(bake.PriceCents * part) : null));
    }

    /// <summary>A number that looks chosen on purpose, such as 550 and not 547.</summary>
    private static int Rounded(decimal points)
    {
        int step = points switch { < 20 => 1, < 100 => 5, < 500 => 25, < 2000 => 50, _ => 100 };
        return Math.Max(step, (int)Math.Round(points / step) * step);
    }
}
