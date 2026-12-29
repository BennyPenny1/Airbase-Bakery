using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace AirbaseBakery.Core.Models;

/// <summary>What a customer gets and what for. The same for a promo and for a loyalty reward.</summary>
public abstract class OfferRules
{
    /// <summary>What customers see it called. Without one they see <see cref="Offer"/>.</summary>
    [MaxLength(80)]
    public string? Title { get; set; }

    /// <summary>Percentage discount (1–100). An offer is only one kind of thing, see <see cref="Kind"/>.</summary>
    public int? PercentOff { get; set; }

    /// <summary>Fixed discount in USD cents.</summary>
    public int? AmountOffCents { get; set; }

    /// <summary>What has to be left in the cart, before the offer and without the free bake.</summary>
    public int? MinimumCents { get; set; }

    /// <summary>The bakes that percent off or buy some, get some free counts for. Empty means all of them, as it always is for the other kinds.</summary>
    public List<int> BakeIds { get; set; } = [];

    /// <summary>Buy this many…</summary>
    public int? BuyQuantity { get; set; }

    /// <summary>…and get this many of the cheapest ones free.</summary>
    public int? FreeQuantity { get; set; }

    /// <summary>The most free bakes in one order. Null means it repeats.</summary>
    public int? MaxFree { get; set; }

    /// <summary>The free bake, or null when <see cref="GiftName"/> is something that isn't on the menu.</summary>
    public int? GiftProductId { get; set; }

    [MaxLength(120)]
    public string? GiftName { get; set; }

    /// <summary>What a gift that isn't on the menu costs the bakery.</summary>
    public int? GiftCostCents { get; set; }

    /// <summary>Takes over everything about what is offered.</summary>
    public void CopyOffer(OfferRules other)
    {
        Title = other.Title;
        PercentOff = other.PercentOff;
        AmountOffCents = other.AmountOffCents;
        MinimumCents = other.MinimumCents;
        BakeIds = [.. other.BakeIds];
        BuyQuantity = other.BuyQuantity;
        FreeQuantity = other.FreeQuantity;
        MaxFree = other.MaxFree;
        GiftProductId = other.GiftProductId;
        GiftName = other.GiftName;
        GiftCostCents = other.GiftCostCents;
    }

    [NotMapped]
    public string Kind =>
        BuyQuantity is > 0 ? PromoKinds.BuyGet
        : FreeQuantity is > 0 ? PromoKinds.FreeBake
        : GiftName is not null ? PromoKinds.Gift
        : PercentOff is not null ? PromoKinds.Percent
        : PromoKinds.Amount;

    /// <summary>The offer in a few words, such as "Buy 3, get 1 free".</summary>
    [NotMapped]
    public virtual string Offer => Kind switch
    {
        PromoKinds.BuyGet => $"Buy {BuyQuantity}, get {FreeQuantity} free",
        PromoKinds.FreeBake => FreeQuantity == 1 ? "1 bake free" : $"{FreeQuantity} bakes free",
        PromoKinds.Gift => $"Free {GiftName}",
        PromoKinds.Percent => $"{PercentOff}% off",
        _ => $"{Dollars(AmountOffCents ?? 0)} off"
    };

    /// <summary>Dollars off and gifts go with what they have to spend, such as "$5 off when you spend $30".</summary>
    [NotMapped]
    public virtual string OfferInFull => Kind is PromoKinds.Amount or PromoKinds.Gift && MinimumCents is { } spend ? $"{Offer} when you spend {Dollars(spend)}" : Offer;

    /// <summary>The bakes it is limited to, such as "Orange Roll and Classic Roll", or null when it is for all of them.</summary>
    /// <param name="bakes">The menu, or at least the bakes it is for.</param>
    public string? OnlyFor(IEnumerable<Product> bakes)
    {
        if (BakeIds.Count == 0 || Kind == PromoKinds.Gift)
        {
            return null;
        }

        List<string> names = bakes.Where(b => BakeIds.Contains(b.Id)).Select(b => b.Name).ToList();
        return names.Count is 0 or > 3 ? "certain bakes"
            : names.Count == 1 ? names[0]
            : $"{string.Join(", ", names.SkipLast(1))} and {names[^1]}";
    }

    /// <summary>The offer with what it is limited to, such as "15% off Orange Roll" or "Buy 3, get 1 free on Orange Roll".</summary>
    public string OfferFor(IEnumerable<Product> bakes) =>
        OnlyFor(bakes) is not { } only ? OfferInFull
        : Kind is PromoKinds.Percent ? $"{Offer} {only}"
        : $"{OfferInFull} on {only}";

    /// <summary>"$5" or "$2.50", for an offer in words.</summary>
    public static string Dollars(long cents) =>
        (cents / 100m).ToString(cents % 100 == 0 ? "C0" : "C2", System.Globalization.CultureInfo.GetCultureInfo("en-US"));

    [NotMapped]
    public string DisplayName => string.IsNullOrWhiteSpace(Title) ? Offer : Title;
}

/// <summary>Spend this much, get this much off.</summary>
public sealed record PromoStep(int SpendCents, int OffCents)
{
    public string InWords => $"Spend {OfferRules.Dollars(SpendCents)}, get {OfferRules.Dollars(OffCents)} off.";
}

public static class PromoKinds
{
    public const string Percent = "percent";
    public const string Amount = "amount";
    public const string BuyGet = "buyget";

    /// <summary>The cheapest bake in the cart, with nothing extra to buy. Only for the loyalty reward.</summary>
    public const string FreeBake = "freebake";
    public const string Gift = "gift";
}
