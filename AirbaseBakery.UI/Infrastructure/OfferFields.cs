using System.ComponentModel.DataAnnotations;
using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.UI.Infrastructure;

/// <summary>What the owner fills in about an offer, for a promo or a loyalty reward.</summary>
public abstract class OfferInput
{
    [StringLength(80, ErrorMessage = "Keep the name to 80 characters or fewer.")]
    public string? Title { get; set; }

    [AllowedValues(PromoKinds.Percent, PromoKinds.Amount, PromoKinds.BuyGet, PromoKinds.FreeBake, PromoKinds.Gift, ErrorMessage = "Choose a kind of offer.")]
    public string DiscountType { get; set; } = PromoKinds.Percent;

    [Range(0.01, 10000, ErrorMessage = "Enter how much to take off, more than 0.")]
    public decimal? Value { get; set; }

    [Range(1, 100, ErrorMessage = "Enter a number from 1 to 100.")]
    public int? BuyQuantity { get; set; }

    [Range(1, 100, ErrorMessage = "Enter a number from 1 to 100.")]
    public int? FreeQuantity { get; set; }

    [Range(1, 1000, ErrorMessage = "Enter 1 or more, or leave it blank for no limit.")]
    public int? MaxFree { get; set; }

    /// <summary>Null for something that isn't on the menu.</summary>
    public int? GiftProductId { get; set; }

    [StringLength(120)]
    public string? GiftName { get; set; }

    [Range(0, 10000, ErrorMessage = "Enter what one gift costs you.")]
    public decimal? GiftCost { get; set; }

    [Range(0.01, 10000, ErrorMessage = "Enter an amount above zero, or leave it blank.")]
    public decimal? Minimum { get; set; }

    /// <summary>Empty means every bake.</summary>
    public List<int> BakeIds { get; set; } = [];

    /// <summary>Says what is missing for the chosen kind, and forgets mistakes in boxes that belong to another.</summary>
    /// <param name="prefix">The name of this object in the form.</param>
    public async Task CheckAsync(ModelStateDictionary state, string prefix, StoreDbContext db)
    {
        void Need(bool isMissing, string field, string message)
        {
            if (isMissing)
            {
                state.AddModelError($"{prefix}.{field}", message);
            }
        }

        if (DiscountType is not (PromoKinds.Percent or PromoKinds.Amount))
        {
            state.Remove($"{prefix}.{nameof(Value)}");
        }

        switch (DiscountType)
        {
            case PromoKinds.BuyGet:
                Need(BuyQuantity is null, nameof(BuyQuantity), "Enter how many they buy.");
                Need(FreeQuantity is null, nameof(FreeQuantity), "Enter how many are free.");
                break;
            case PromoKinds.FreeBake:
                Need(FreeQuantity is null, nameof(FreeQuantity), "Enter how many are free.");
                break;
            case PromoKinds.Gift:
                Need(GiftProductId is null && string.IsNullOrWhiteSpace(GiftName), nameof(GiftName), "Say what the gift is.");
                Need(GiftProductId is { } bake && !await db.Products.AnyAsync(p => p.Id == bake), nameof(GiftProductId), "Choose a bake from the list.");
                break;
            default:
                Need(Value is null, nameof(Value), "Enter how much to take off.");
                Need(
                    DiscountType == PromoKinds.Percent && Value is { } percent && (percent is < 1 or > 100 || percent != decimal.Truncate(percent)),
                    nameof(Value),
                    "Enter a whole number from 1 to 100.");
                break;
        }
    }

    /// <summary>Copies the form onto an offer. What belongs to another kind is left empty.</summary>
    public async Task CopyToAsync(OfferRules offer, StoreDbContext db)
    {
        static int? Cents(decimal? dollars) => dollars is { } d ? (int)Math.Round(d * 100m, MidpointRounding.AwayFromZero) : null;
        bool isGift = DiscountType == PromoKinds.Gift, isBuyGet = DiscountType == PromoKinds.BuyGet;
        offer.PercentOff = DiscountType == PromoKinds.Percent ? (int?)Value : null;
        offer.AmountOffCents = DiscountType == PromoKinds.Amount ? Cents(Value) : null;
        offer.BuyQuantity = isBuyGet ? BuyQuantity : null;
        offer.FreeQuantity = isBuyGet || DiscountType == PromoKinds.FreeBake ? FreeQuantity : null;
        offer.MaxFree = isBuyGet ? MaxFree : null;
        offer.GiftProductId = isGift ? GiftProductId : null;
        offer.GiftName = !isGift ? null
            : GiftProductId is { } bake ? await db.Products.Where(p => p.Id == bake).Select(p => p.Name).SingleAsync()
            : GiftName!.Trim();
        offer.GiftCostCents = isGift && GiftProductId is null ? Cents(GiftCost) : null;
        offer.BakeIds = isGift ? [] : BakeIds.Distinct().ToList();
        offer.MinimumCents = Cents(Minimum);
        offer.Title = Title.TrimToNull();
    }

    /// <summary>Fills the form from an offer that exists.</summary>
    public void Read(OfferRules offer)
    {
        Title = offer.Title;
        DiscountType = offer.Kind;
        Value = offer.PercentOff ?? offer.AmountOffCents / 100m;
        BuyQuantity = offer.BuyQuantity;
        FreeQuantity = offer.FreeQuantity;
        MaxFree = offer.MaxFree;
        GiftProductId = offer.GiftProductId;
        GiftName = offer.GiftProductId is null ? offer.GiftName : null;
        GiftCost = offer.GiftCostCents / 100m;
        Minimum = offer.MinimumCents / 100m;
        BakeIds = offer.BakeIds;
    }
}

/// <param name="Prefix">The name of the form's input object, such as "Input".</param>
public sealed record OfferFields(string Prefix, List<Product> Bakes, OfferInput Input);
