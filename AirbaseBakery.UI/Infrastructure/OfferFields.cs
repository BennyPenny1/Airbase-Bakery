using System.ComponentModel.DataAnnotations;
using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.UI.Infrastructure;

/// <summary>What the owner fills in about an offer.</summary>
public abstract class OfferInput
{
    public const int MostSteps = 9;

    [StringLength(80, ErrorMessage = "Keep the name to 80 characters or fewer.")]
    public string? Title { get; set; }

    [AllowedValues(PromoKinds.Percent, PromoKinds.Amount, PromoKinds.BuyGet, PromoKinds.Gift, ErrorMessage = "Choose a kind of offer.")]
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

    /// <summary>Bigger steps for dollars off, if any.</summary>
    public List<StepInput> Steps { get; set; } = [];

    public sealed class StepInput
    {
        public decimal? Off { get; set; }
        public decimal? Spend { get; set; }
    }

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
                Need(DiscountType == PromoKinds.Amount && Minimum is null, nameof(Minimum), "Enter how much they have to spend.");
                Need(DiscountType == PromoKinds.Amount && Minimum <= Value, nameof(Minimum), "This has to be more than what you take off.");
                if (DiscountType == PromoKinds.Amount)
                {
                    Steps = Steps.Where(s => s.Off is not null || s.Spend is not null).OrderBy(s => s.Spend).ToList();
                    Need(Steps.Count > MostSteps, nameof(Steps), $"Use {MostSteps} extra steps or fewer.");
                    Need(Steps.Any(s => s is not { Off: >= 0.01m and <= 10000, Spend: <= 10000 }), nameof(Steps), "Fill in both boxes of each step, up to $10,000.");
                    Need(Steps.Any(s => s.Spend <= s.Off), nameof(Steps), "They have to spend more than what you take off.");
                    Need(
                        Steps.Prepend(new StepInput { Off = Value, Spend = Minimum }).Zip(Steps).Any(p => p.Second.Off <= p.First.Off || p.Second.Spend <= p.First.Spend),
                        nameof(Steps),
                        "Each step has to ask for more than the one before, and take more off.");
                }
                break;
        }
    }

    /// <summary>Copies the form onto an offer. What belongs to another kind is left empty.</summary>
    public async Task CopyToAsync(PromoCode offer, StoreDbContext db)
    {
        static int? Cents(decimal? dollars) => dollars is { } d ? (int)Math.Round(d * 100m, MidpointRounding.AwayFromZero) : null;
        bool isGift = DiscountType == PromoKinds.Gift, isBuyGet = DiscountType == PromoKinds.BuyGet;
        offer.PercentOff = DiscountType == PromoKinds.Percent ? (int?)Value : null;
        offer.AmountOffCents = DiscountType == PromoKinds.Amount ? Cents(Value) : null;
        offer.MoreSteps = DiscountType == PromoKinds.Amount ? Steps.Select(s => new PromoStep(Cents(s.Spend)!.Value, Cents(s.Off)!.Value)).ToList() : [];
        offer.BuyQuantity = isBuyGet ? BuyQuantity : null;
        offer.FreeQuantity = isBuyGet ? FreeQuantity : null;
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
    public void Read(PromoCode offer)
    {
        Title = offer.Title;
        DiscountType = offer.Kind;
        Value = offer.PercentOff ?? offer.AmountOffCents / 100m;
        Steps = offer.MoreSteps.Select(s => new StepInput { Off = s.OffCents / 100m, Spend = s.SpendCents / 100m }).ToList();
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
