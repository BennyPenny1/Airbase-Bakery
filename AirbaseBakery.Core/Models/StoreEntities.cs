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

    public int? UnitCostCents { get; set; }

    /// <summary>Fewest rolls of this flavour a customer can order (at least 1).</summary>
    public int MinimumQuantity { get; set; } = 1;

    public bool IsAvailable { get; set; }

    /// <summary>Cover photo: always the first of <see cref="Images"/> (kept in sync when photos change).</summary>
    public string? ImagePath { get; set; }

    /// <summary>Shown in the homepage "Customer favorites" section.</summary>
    public bool IsFavorite { get; set; }

    public int? DisplayOrder { get; set; }

    /// <summary>Days of notice this bake needs. Null uses the store default.</summary>
    public int? NoticeDaysOverride { get; set; }

    [MaxLength(200)]
    public string? ServingSize { get; set; }

    [MaxLength(500)]
    public string? Allergens { get; set; }

    [MaxLength(2000)]
    public string? Ingredients { get; set; }

    public List<ProductImage> Images { get; set; } = [];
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

public class StoreSettings
{
    public int Id { get; set; }
    public int MinimumNoticeDays { get; set; } = 3;
    public string TimeZoneId { get; set; } = "Europe/London";

    /// <summary>Secret token in the owner's calendar subscription URL (.ics). Regenerate to revoke.</summary>
    [MaxLength(64)]
    public string? CalendarFeedToken { get; set; }

    /// <summary>When true, customers cannot place new online orders.</summary>
    public bool OrdersPaused { get; set; }

    [MaxLength(400)]
    public string? OrdersPausedMessage { get; set; }

    /// <summary>Maximum number of paid pickup orders allowed per day. Null or &lt;= 0 means unlimited.</summary>
    public int? MaxOrdersPerDay { get; set; }
}

public class BlockedDate
{
    public int Id { get; set; }
    public DateOnly Date { get; set; }
}

public static class PaymentStatuses
{
    public const string Pending = "Pending";
    public const string Paid = "Paid";
    public const string Failed = "Failed";
    public const string Expired = "Expired";
}

public static class FulfillmentStatuses
{
    public const string Pending = "Pending";
    public const string Ready = "Ready";
    public const string Collected = "Collected";
    public static readonly IReadOnlyList<string> All = [Pending, Ready, Collected,];
}

public class Order
{
    public int Id { get; set; }
    public string CustomerId { get; set; } = string.Empty;
    public DateOnly PickupDate { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public string PaymentStatus { get; set; } = PaymentStatuses.Pending;
    public string FulfillmentStatus { get; set; } = FulfillmentStatuses.Pending;
    public string? StripePaymentIntentId { get; set; }
    public int NotificationAttempts { get; set; }
    public DateTimeOffset? NotificationSentAt { get; set; }
    public string? NotificationError { get; set; }

    [MaxLength(500)]
    public string? CustomerNotes { get; set; }

    [MaxLength(40)]
    public string? PromoCode { get; set; }

    public long DiscountCents { get; set; }

    public List<OrderItem> Items { get; set; } = [];
    public long SubtotalCents => Items.Sum(x => (long)x.UnitPriceCents * x.Quantity);
    public long TotalCents => Math.Max(0, SubtotalCents - DiscountCents);
}

public class PromoCode
{
    public int Id { get; set; }

    [Required]
    [MaxLength(40)]
    public string Code { get; set; } = string.Empty;

    [MaxLength(200)]
    public string? Description { get; set; }

    /// <summary>Percentage discount (1–100). Mutually exclusive with <see cref="AmountOffCents"/>.</summary>
    public int? PercentOff { get; set; }

    /// <summary>Fixed discount in USD cents. Mutually exclusive with <see cref="PercentOff"/>.</summary>
    public int? AmountOffCents { get; set; }

    public DateOnly? ExpiresOn { get; set; }
    public int? MaxUses { get; set; }
    public int TimesUsed { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>
    /// Computes the discount in cents for a given subtotal, leaving at least 50 cents
    /// when the subtotal is 50 cents or more so Stripe card payments remain valid.
    /// </summary>
    public long CalculateDiscountCents(long subtotalCents)
    {
        if (subtotalCents <= 0)
        {
            return 0;
        }

        long raw = PercentOff is > 0
            ? (long)Math.Round(subtotalCents * (Math.Min(PercentOff.Value, 100) / 100m), MidpointRounding.AwayFromZero)
            : AmountOffCents is > 0
                ? AmountOffCents.Value
                : 0;

        long maxDiscount = subtotalCents >= 50 ? subtotalCents - 50 : subtotalCents;
        return Math.Clamp(raw, 0, maxDiscount);
    }
}

public class StripeEvent
{
    public string Id { get; set; } = string.Empty;
}

public class OrderItem
{
    public int Id { get; set; }
    public int OrderId { get; set; }
    public Order Order { get; set; } = null!;
    public int? ProductId { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public int Quantity { get; set; }
    public int UnitPriceCents { get; set; }
    public int? UnitCostCents { get; set; }
}

public class CustomRequest
{
    public int Id { get; set; }
    public string? CustomerId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public DateOnly? ApproximateDate { get; set; }
    public string Description { get; set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>Set when the owner marks the request as dealt with.</summary>
    public DateTimeOffset? HandledAt { get; set; }

    public List<CustomRequestImage> Images { get; set; } = [];
}

/// <summary>Inspiration photo attached to a custom request. Only the owner can view these.</summary>
public class CustomRequestImage
{
    public int Id { get; set; }
    public int CustomRequestId { get; set; }

    [Required]
    [MaxLength(64)]
    public string ImagePath { get; set; } = string.Empty;
}

/// <summary>Photo in the owner-managed homepage slideshow (independent of product listings).</summary>
public class GalleryImage
{
    public int Id { get; set; }

    [Required]
    [MaxLength(64)]
    public string ImagePath { get; set; } = string.Empty;

    [Required]
    [MaxLength(300)]
    public string AltText { get; set; } = string.Empty;

    [MaxLength(300)]
    public string? Caption { get; set; }

    public int SortOrder { get; set; }
}

/// <summary>
/// A payment taken outside the online shop (Venmo, cash, etc.) that the owner records by hand
/// so it still counts in the dashboard's sales figures.
/// </summary>
public class ManualPayment
{
    public int Id { get; set; }

    /// <summary>Day the payment was received.</summary>
    public DateOnly Date { get; set; }

    public long AmountCents { get; set; }
    public int? UnitCostCents { get; set; }

    /// <summary>The bake that was ordered, if it's still on the menu. Null for "Other / custom order".</summary>
    public int? ProductId { get; set; }

    /// <summary>Name of the bake at the time (kept even if the bake is later renamed or deleted).</summary>
    [Required]
    [MaxLength(200)]
    public string ProductName { get; set; } = string.Empty;

    public int Quantity { get; set; } = 1;

    [MaxLength(200)]
    public string? Customer { get; set; }

    /// <summary>Any extra detail, e.g. "paid by Venmo, baby shower".</summary>
    [MaxLength(500)]
    public string? Note { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}

public class Purchase
{
    public int Id { get; set; }
    public DateOnly Date { get; set; }
    public long AmountCents { get; set; }

    [MaxLength(200)]
    public string Description { get; set; } = string.Empty;

    public bool IncludedInBakeCosts { get; set; }
}