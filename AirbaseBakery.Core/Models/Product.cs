using System.ComponentModel.DataAnnotations;

namespace AirbaseBakery.Core.Models;

public class Product
{
    public int Id { get; set; }

    [Required]
    [MaxLength(200)]
    public string Name { get; set; } = string.Empty;

    public string Description { get; set; } = string.Empty;

    /// <summary>Price per roll.</summary>
    public int PriceCents { get; set; }

    public int? SalePriceCents { get; set; }
    public DateOnly? SaleStartDate { get; set; }
    public DateOnly? SaleEndDate { get; set; }

    public bool IsSaleActive(DateOnly date) =>
        SalePriceCents is > 0 &&
        SalePriceCents < PriceCents &&
        SaleStartDate is { } start &&
        SaleEndDate is { } end &&
        start <= end &&
        date >= start &&
        date <= end;

    public int GetPriceCents(DateOnly date) => IsSaleActive(date) ? SalePriceCents!.Value : PriceCents;

    /// <summary>Number of rolls at the standard unit price before the lower rolling price kicks in.</summary>
    public int? RollingPriceStartQuantity { get; set; }

    /// <summary>Discounted price in cents for each additional roll after <see cref="RollingPriceStartQuantity"/>.</summary>
    public int? RollingAdditionalPriceCents { get; set; }

    public bool HasRollingPricing(DateOnly date) =>
        RollingPriceStartQuantity is >= 1 &&
        RollingAdditionalPriceCents is > 0 &&
        RollingAdditionalPriceCents < GetPriceCents(date);

    public long CalculateLineTotalCents(int quantity, DateOnly date)
    {
        if (quantity <= 0)
        {
            return 0;
        }

        int basePrice = GetPriceCents(date);
        if (!HasRollingPricing(date) || quantity <= RollingPriceStartQuantity!.Value)
        {
            return (long)basePrice * quantity;
        }

        int baseQty = RollingPriceStartQuantity.Value;
        int extraQty = quantity - baseQty;
        return (long)basePrice * baseQty + (long)RollingAdditionalPriceCents!.Value * extraQty;
    }

    public long CalculateSavingsCents(int quantity, DateOnly date) =>
        Math.Max(0, (long)GetPriceCents(date) * Math.Max(0, quantity) - CalculateLineTotalCents(quantity, date));

    public int? UnitCostCents { get; set; }

    /// <summary>Fewest rolls of this flavour a customer can order (at least 1).</summary>
    public int MinimumQuantity { get; set; } = 1;

    /// <summary>Only sold in multiples of this: 2 means 2, 4, 6. <see cref="MinimumQuantity"/> is always one of them.</summary>
    public int QuantityStep { get; set; } = 1;

    /// <summary>
    /// False while it is archived: customers don't see it in the catalog and can't request it. It still sells on the pickup
    /// dates the owner puts it on. A seasonal bake is archived and brought back by <see cref="FollowSeason"/>.
    /// </summary>
    public bool IsAvailable { get; set; }

    /// <summary>Archived by the owner or its season, or because it has no photo: customers never see a bake without one.</summary>
    public bool IsArchived => !IsAvailable || !HasPhoto;

    public bool HasPhoto => !string.IsNullOrWhiteSpace(ImagePath);

    /// <summary>Cover photo: always the first of <see cref="Images"/> (kept in sync when photos change).</summary>
    public string? ImagePath { get; set; }

    /// <summary>The photo from above for the circles on the homepage. Null shows the main photo there.</summary>
    [MaxLength(64)]
    public string? TopDownImagePath { get; set; }

    /// <summary>True when that is the main photo framed for the circle, so it goes when the main photo changes. The owner's own stays.</summary>
    public bool TopDownIsMainPhoto { get; set; }

    public ProductType Type { get; set; }

    /// <summary>Keys of the <see cref="Seasons"/> this bake is for; empty means all year.</summary>
    public List<string> SeasonKeys { get; set; } = [];

    public bool IsSeasonal => SeasonKeys.Count > 0;

    /// <summary>Whether its season was on when <see cref="FollowSeason"/> last looked. Null when it hasn't yet.</summary>
    public bool? WasInSeason { get; set; }

    /// <summary>Archives a seasonal bake when its season ends and brings it back when one starts. What the owner chose in between stays.</summary>
    public void FollowSeason(SeasonCalendar seasons, DateOnly today)
    {
        bool? now = IsSeasonal ? seasons.Includes(this, today) : null;
        if (now == WasInSeason)
        {
            return;
        }

        if (now is { } isOn)
        {
            // The first look never brings back one the owner archived.
            IsAvailable = isOn && HasPhoto && (IsAvailable || WasInSeason is not null);
        }

        WasInSeason = now;
    }

    /// <summary>The owner's own choice, which stays until the season next starts or ends.</summary>
    public void SetArchived(bool archived, SeasonCalendar seasons, DateOnly today)
    {
        IsAvailable = !archived;
        WasInSeason = IsSeasonal ? seasons.Includes(this, today) : null;
    }

    /// <summary>Whether a new pickup date starts with it ticked: a seasonal bake in its season, any other unless it is archived. One without a photo is left for the owner to tick.</summary>
    public bool IsSuggestedFor(SeasonCalendar seasons, DateOnly date, DateOnly today) =>
        HasPhoto && seasons.Includes(this, date) && (IsAvailable || (IsSeasonal && !seasons.Includes(this, today)));

    /// <summary>Shown in the homepage "Customer favorites" section.</summary>
    public bool IsFavorite { get; set; }

    public int? DisplayOrder { get; set; }

    /// <summary>No longer shown or asked for. Kept so what was typed before isn't erased.</summary>
    [MaxLength(200)]
    public string? ServingSize { get; set; }

    [MaxLength(500)]
    public string? Allergens { get; set; }

    [MaxLength(2000)]
    public string? Ingredients { get; set; }

    public List<ProductImage> Images { get; set; } = [];
    public List<ProductIngredient> RecipeIngredients { get; set; } = [];

    /// <summary>The doughs, fillings and icings it is made of, on top of its own ingredients.</summary>
    public List<RecipePart> Parts { get; set; } = [];

    /// <summary>The same <see cref="Parts"/>, with the note each one has for this bake.</summary>
    public List<ProductRecipePart> PartLinks { get; set; } = [];

    /// <summary>How to put it together and bake it, one step on each line. Only the owner sees it.</summary>
    [MaxLength(RecipeText.StepsLimit)]
    public string? RecipeSteps { get; set; }

    /// <summary>What the owner wants to remember next time, one note on each line.</summary>
    [MaxLength(RecipeText.NotesLimit)]
    public string? RecipeNotes { get; set; }

    /// <summary>Keeps <see cref="UnitCostCents"/> equal to what the recipe costs. It is null while a price is missing.</summary>
    public bool CostFromRecipe { get; set; }
}

/// <summary>One photo in a product's slideshow. Lowest <see cref="SortOrder"/> is the cover.</summary>
public class ProductImage
{
    public int Id { get; set; }
    public int ProductId { get; set; }
    public Product Product { get; set; } = null!;

    [Required]
    [MaxLength(64)]
    public string ImagePath { get; set; } = string.Empty;

    public int SortOrder { get; set; }
}
