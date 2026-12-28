using AirbaseBakery.Core.Models;

namespace AirbaseBakery.UI.Infrastructure;

/// <summary>
/// What some paid orders, recorded payments and purchases come to, in cents. The whole time, the chosen dates, each month and each
/// day are all added up here, so they always agree.
/// </summary>
public sealed class FinanceTotals(IReadOnlyCollection<Order> orders, IReadOnlyCollection<ManualPayment> payments, IReadOnlyCollection<Purchase> purchases)
{
    public static readonly FinanceTotals None = new([], [], []);

    /// <summary>What the bakery still has of the money from online orders.</summary>
    public long Online { get; } = orders.Sum(o => o.KeptCents);

    public long Recorded { get; } = payments.Sum(p => (long)p.AmountCents);

    /// <summary>What promos and rewards took off, less what customers paid back of them. It was never paid, so it isn't in the sales.</summary>
    public long Discounts { get; } = orders.Sum(o => o.DiscountCents - o.OfferChangeCents);

    /// <summary>What gifts that aren't on the menu cost.</summary>
    public long GiftCosts { get; } = orders.Sum(o => (long)(o.GiftCostCents ?? 0));

    /// <summary>What loyalty rewards took off or cost. It is part of the discounts and gifts.</summary>
    public long Rewards { get; } = orders.Sum(o => (o.IsReward ? o.PromoCostCents : 0) - o.RewardBackCents);

    public long BakeCosts { get; } =
        orders.SelectMany(o => o.Bakes).Sum(i => (long)(i.UnitCostCents ?? 0) * i.Quantity) + payments.Sum(p => (long)(p.UnitCostCents ?? 0) * p.Quantity);

    public long Expenses { get; } = purchases.Where(p => !p.IncludedInBakeCosts).Sum(p => (long)p.AmountCents);

    public int Rolls { get; } = orders.SelectMany(o => o.Bakes).Sum(i => i.Quantity) + payments.Sum(p => p.Quantity);
    public int SaleCount { get; } = orders.Count + payments.Count;
    public int EntryCount { get; } = orders.Count + payments.Count + purchases.Count;
    public int OrdersMissingCosts { get; } = orders.Count(o => o.IsMissingCost);
    public int PaymentsMissingCosts { get; } = payments.Count(p => p.UnitCostCents is null);

    public long Sales => Online + Recorded;
    public long OnlineAtMenuPrices => Online + Discounts;
    public long SalesAtMenuPrices => Sales + Discounts;

    /// <summary>What promos cost, without the loyalty rewards.</summary>
    public long PromosAndGifts => Discounts + GiftCosts - Rewards;

    public long Net => Sales - BakeCosts - Expenses - GiftCosts;
    public decimal MarginPercent => Sales > 0 ? Math.Round(Net * 100m / Sales, 1) : 0m;
    public long AverageSale => SaleCount > 0 ? Sales / SaleCount : 0;
}
