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

    public bool IsAvailable { get; set; }

    /// <summary>Cover photo: always the first of <see cref="Images"/> (kept in sync when photos change).</summary>
    public string? ImagePath { get; set; }

    /// <summary>Top-down photo used in the circular frame on the homepage next pickup menu.</summary>
    [MaxLength(64)]
    public string? TopDownImagePath { get; set; }

    /// <summary>Keys of the <see cref="Seasons"/> this bake is sold in. Empty means all year.</summary>
    public List<string> SeasonKeys { get; set; } = [];

    public bool IsSeasonal => SeasonKeys.Count > 0;

    /// <summary>Whether <paramref name="date"/> falls in one of this bake's seasons; always true for a year-round bake.</summary>
    public bool IsInSeason(DateOnly date) =>
        !IsSeasonal || Seasons.On(date) is { } season && SeasonKeys.Contains(season.Key);

    /// <summary>The season this bake is sold in on <paramref name="date"/>; null for a year-round bake.</summary>
    public Season? SeasonOn(DateOnly date) => IsSeasonal && IsInSeason(date) ? Seasons.On(date) : null;

    public bool IsActiveInCatalog(DateOnly date) => IsAvailable && IsInSeason(date);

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
    public List<ProductIngredient> RecipeIngredients { get; set; } = [];
}

public static class IngredientCategories
{
    public const string Baking = "Baking";
    public const string Dairy = "Dairy";
    public const string Produce = "Produce";
    public const string Flavorings = "Spices & Flavorings";
    public const string Packaging = "Packaging";
    public const string Other = "Other";

    public static readonly IReadOnlyList<string> All =
        [Baking, Dairy, Produce, Flavorings, Packaging, Other];
}

/// <summary>One recipe ingredient line for a product, used by the owner's Bake Planner to compute grocery lists.</summary>
public class ProductIngredient
{
    public int Id { get; set; }
    public int ProductId { get; set; }
    public Product Product { get; set; } = null!;

    [Required]
    [MaxLength(160)]
    public string Name { get; set; } = string.Empty;

    public decimal Quantity { get; set; }

    [Required]
    [MaxLength(40)]
    public string Unit { get; set; } = "cups";

    /// <summary>Number of rolls this ingredient quantity covers (e.g. 12 for a dozen-roll batch, or 1 per roll).</summary>
    public int PerRolls { get; set; } = 12;

    [MaxLength(60)]
    public string Category { get; set; } = IngredientCategories.Baking;

    public int SortOrder { get; set; }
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

    /// <summary>Whether the storefront shows seasonal banners and effects at all.</summary>
    public bool SeasonalThemeEnabled { get; set; } = true;

    /// <summary>Keys of <see cref="Seasons"/> whose banner and effect the owner turned off.</summary>
    public List<string> DisabledSeasonKeys { get; set; } = [];

    /// <summary>City/area where the bakery is based out of (e.g. "St. Edmund, UK").</summary>
    [MaxLength(200)]
    public string? BasedLocation { get; set; }

    /// <summary>Most common pickup location/spot (exact details shared once confirmed).</summary>
    [MaxLength(300)]
    public string? CommonPickupLocation { get; set; }

    [MaxLength(400)]
    public string? LocationAddress { get; set; }

    [MaxLength(500)]
    public string? LocationMapUrl { get; set; }

    /// <summary>Date the privacy notice was last updated (editable in Site Content).</summary>
    public DateOnly? PrivacyLastUpdated { get; set; }

    /// <summary>Owner-controlled maintenance toggle. Null falls back to appsettings Maintenance:Enabled.</summary>
    public bool? MaintenanceEnabled { get; set; }

    /// <summary>Expected return date displayed on the maintenance page.</summary>
    public DateTime? MaintenanceBackDate { get; set; }

    [MaxLength(80)]
    public string? MaintenanceBadge { get; set; }

    [MaxLength(160)]
    public string? MaintenanceHeading { get; set; }

    [MaxLength(600)]
    public string? MaintenanceMessage { get; set; }

    [MaxLength(120)]
    public string? MaintenanceFooterNote { get; set; }

    /// <summary>Auto-generated 256-bit secret (Base64) for HMAC-SHA256 order confirmation verification codes and QR signatures.</summary>
    [MaxLength(128)]
    public string? OrderVerificationSecret { get; set; }
}

public static class ContactChannelTypes
{
    public const string Email = "Email";
    public const string Phone = "Phone";
    public const string Social = "Social";

    public static readonly IReadOnlyList<string> All = [Email, Phone, Social];
}

public static class SocialPlatforms
{
    public const string Facebook = "Facebook";
    public const string Instagram = "Instagram";
    public const string TikTok = "TikTok";
    public const string X = "X";
    public const string YouTube = "YouTube";
    public const string Pinterest = "Pinterest";
    public const string WhatsApp = "WhatsApp";
    public const string Website = "Website";

    public static readonly IReadOnlyList<string> All =
        [Facebook, Instagram, TikTok, X, YouTube, Pinterest, WhatsApp, Website];
}

/// <summary>Owner-configured public contact channel shown on the Contact page and storefront.</summary>
public class ContactChannelConfig
{
    public int Id { get; set; }

    [Required]
    [MaxLength(32)]
    public string ChannelType { get; set; } = ContactChannelTypes.Email;

    [MaxLength(40)]
    public string? Platform { get; set; }

    [Required]
    [MaxLength(120)]
    public string Name { get; set; } = string.Empty;

    [MaxLength(240)]
    public string? Subtitle { get; set; }

    [Required]
    [MaxLength(500)]
    public string Value { get; set; } = string.Empty;

    public int SortOrder { get; set; }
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
    public const string Refunding = "Refunding";
    public const string Refunded = "Refunded";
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

    /// <summary>True when created from an approved custom bake or custom date request (fixed price, notifies owner when paid).</summary>
    public bool IsCustomOrder { get; set; }

    public int? CustomRequestId { get; set; }

    public DateTimeOffset? RefundedAt { get; set; }
    public long RefundedCents { get; set; }

    [MaxLength(120)]
    public string? StripeRefundId { get; set; }

    [MaxLength(500)]
    public string? RefundReason { get; set; }

    [MaxLength(32)]
    public string? RefundedBy { get; set; }

    /// <summary>HMAC-SHA256 derived human-readable confirmation code (e.g. AB-K7X2-9QMP) for proof of purchase at pickup.</summary>
    [MaxLength(32)]
    public string? ConfirmationCode { get; set; }

    /// <summary>Timestamp when the customer's order confirmation email was sent.</summary>
    public DateTimeOffset? CustomerConfirmationSentAt { get; set; }

    public List<OrderItem> Items { get; set; } = [];
    public long SubtotalCents => Items.Sum(x => x.GetLineTotalCents());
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

    /// <summary>When true, only users listed in <see cref="Recipients"/> may redeem this promo code.</summary>
    public bool IsRestrictedToRecipients { get; set; }

    public List<PromoCodeRecipient> Recipients { get; set; } = [];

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

    /// <summary>Exact line total in cents (used when rolling/volume pricing applies; null for legacy orders).</summary>
    public long? LineTotalCents { get; set; }

    public int? UnitCostCents { get; set; }

    public long GetLineTotalCents() => LineTotalCents ?? (long)UnitPriceCents * Quantity;
}

public static class CustomRequestTypes
{
    public const string CustomBake = "CustomBake";
    public const string CustomDate = "CustomDate";
    public const string CatalogRequest = "CatalogRequest";
}

public static class CustomRequestStatuses
{
    public const string New = "New";
    public const string Quoted = "Quoted";
    public const string Paid = "Paid";
    public const string Completed = "Completed";
    public const string Declined = "Declined";
    public const string RejectedByCustomer = "RejectedByCustomer";
    public const string Expired = "Expired";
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

    [MaxLength(32)]
    public string RequestType { get; set; } = CustomRequestTypes.CustomBake;

    [MaxLength(32)]
    public string Status { get; set; } = CustomRequestStatuses.New;

    [MaxLength(2000)]
    public string? OwnerResponse { get; set; }

    public DateOnly? ApprovedPickupDate { get; set; }

    [MaxLength(120)]
    public string? ApprovedPickupWindow { get; set; }

    /// <summary>Catalog product created or linked when approving a custom bake request.</summary>
    public int? CatalogProductId { get; set; }

    /// <summary>Fixed-price order built by the owner for the customer to pay upon approval.</summary>
    public int? OrderId { get; set; }
    public Order? Order { get; set; }

    public DateTimeOffset? QuotedAt { get; set; }
    public DateTimeOffset? CustomerRespondedAt { get; set; }

    /// <summary>Secure token for direct checkout/response link emailed to the customer.</summary>
    [MaxLength(64)]
    public string? QuoteToken { get; set; }

    /// <summary>Optional extra service fee in cents attached when quoting a private custom pickup date.</summary>
    public int? ServiceFeeCents { get; set; }

    /// <summary>Optional pickup day this custom bake request is targeting.</summary>
    public int? TargetPickupDayId { get; set; }

    /// <summary>Last calendar day the customer may pay an approved quote before it cancels automatically.</summary>
    public DateOnly? PaymentCutoffDate { get; set; }

    /// <summary>Set when the owner marks the request as dealt with.</summary>
    public DateTimeOffset? HandledAt { get; set; }

    public List<CustomRequestImage> Images { get; set; } = [];
    public List<CustomRequestItem> RequestedItems { get; set; } = [];
}

/// <summary>A catalog flavor and quantity requested as part of a custom pickup date request.</summary>
public class CustomRequestItem
{
    public int Id { get; set; }
    public int CustomRequestId { get; set; }
    public CustomRequest CustomRequest { get; set; } = null!;
    public int ProductId { get; set; }
    public Product Product { get; set; } = null!;
    public int Quantity { get; set; }
}

/// <summary>Stores a customer's display name alongside their ASP.NET Identity account.</summary>
public class CustomerProfile
{
    [Key]
    [MaxLength(450)]
    public string UserId { get; set; } = string.Empty;

    [Required]
    [MaxLength(120)]
    public string FullName { get; set; } = string.Empty;

    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>An allowed recipient for a targeted <see cref="PromoCode"/>.</summary>
public class PromoCodeRecipient
{
    public int Id { get; set; }
    public int PromoCodeId { get; set; }
    public PromoCode PromoCode { get; set; } = null!;

    [MaxLength(450)]
    public string? UserId { get; set; }

    [Required]
    [MaxLength(256)]
    public string Email { get; set; } = string.Empty;

    [MaxLength(120)]
    public string? CustomerName { get; set; }
}

/// <summary>A customer's demand tally / wishlist request for the next pickup date (or a custom bake idea for a scheduled pickup).</summary>
public class NextOrderRequest
{
    public int Id { get; set; }
    public string? CustomerId { get; set; }

    [Required, MaxLength(200)]
    public string Name { get; set; } = string.Empty;

    [Required, MaxLength(254)]
    public string Email { get; set; } = string.Empty;

    /// <summary>Null = demand tally for the next unscheduled pickup; set = linked to a specific upcoming pickup date.</summary>
    public int? TargetPickupDayId { get; set; }
    public PickupDay? TargetPickupDay { get; set; }

    [MaxLength(2000)]
    public string? CustomBakeNotes { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? ArchivedAt { get; set; }

    public List<NextOrderRequestItem> Items { get; set; } = [];
}

public class NextOrderRequestItem
{
    public int Id { get; set; }
    public int NextOrderRequestId { get; set; }
    public NextOrderRequest NextOrderRequest { get; set; } = null!;
    public int ProductId { get; set; }
    public Product Product { get; set; } = null!;
    public int Quantity { get; set; }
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

    [MaxLength(40)]
    public string PaymentMethod { get; set; } = PaymentMethods.Other;
}

public static class PaymentMethods
{
    public const string Cash = "Cash";
    public const string Venmo = "Venmo";
    public const string Zelle = "Zelle";
    public const string BankTransfer = "Bank Transfer";
    public const string Card = "Card";
    public const string Check = "Check";
    public const string Other = "Other";

    public static readonly IReadOnlyList<string> All =
        [Cash, Venmo, Zelle, BankTransfer, Card, Check, Other];
}

public static class PurchaseCategories
{
    public const string Ingredients = "Ingredients";
    public const string Packaging = "Packaging";
    public const string Equipment = "Equipment";
    public const string Marketing = "Marketing";
    public const string Supplies = "Supplies";
    public const string Fees = "Fees & Permits";
    public const string Other = "Other";

    public static readonly IReadOnlyList<string> All =
        [Ingredients, Packaging, Equipment, Supplies, Marketing, Fees, Other];
}

public class Purchase
{
    public int Id { get; set; }
    public DateOnly Date { get; set; }
    public long AmountCents { get; set; }

    [MaxLength(200)]
    public string Description { get; set; } = string.Empty;

    public bool IncludedInBakeCosts { get; set; }

    [MaxLength(60)]
    public string Category { get; set; } = PurchaseCategories.Other;

    [MaxLength(200)]
    public string? Vendor { get; set; }

    [MaxLength(500)]
    public string? Note { get; set; }
}

/// <summary>A scheduled storefront pickup date ("bake drop") with date-specific menu, stock limits, and sales.</summary>
public class PickupDay
{
    public int Id { get; set; }
    public DateOnly Date { get; set; }

    [MaxLength(160)]
    public string? Title { get; set; }

    [MaxLength(120)]
    public string? PickupWindow { get; set; }

    [MaxLength(1000)]
    public string? Notes { get; set; }

    /// <summary>Last calendar day customers may place orders for this pickup date. Null defaults to the store notice rule.</summary>
    public DateOnly? OrderCutoffDate { get; set; }

    /// <summary>Last calendar day customers can self-cancel for a free automatic refund. After this date, all sales are final.</summary>
    public DateOnly? FreeRefundDeadlineDate { get; set; }

    /// <summary>When true, the owner has explicitly stopped accepting new orders for this pickup date.</summary>
    public bool OrdersClosedManually { get; set; }

    /// <summary>Timestamp when the owner's "ordering window closed" summary email was sent.</summary>
    public DateTimeOffset? CutoffNotificationSentAt { get; set; }

    /// <summary>Optional cap on total rolls across all flavors for this pickup date. Null means uncapped.</summary>
    public int? MaxTotalRolls { get; set; }

    public bool IsPublished { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? AnnouncementSentAt { get; set; }

    public List<PickupDayItem> Items { get; set; } = [];
}

/// <summary>One bake offered on a specific <see cref="PickupDay"/> with stock limit, per-order cap, and optional sale price.</summary>
public class PickupDayItem
{
    public int Id { get; set; }
    public int PickupDayId { get; set; }
    public PickupDay PickupDay { get; set; } = null!;
    public int ProductId { get; set; }
    public Product Product { get; set; } = null!;

    /// <summary>Optional max rolls for this flavor across all orders on this pickup date. Null means no flavor-specific cap.</summary>
    public int? StockLimit { get; set; }

    /// <summary>Optional maximum rolls a single customer order may include.</summary>
    public int? MaxPerOrder { get; set; }

    /// <summary>Optional sale price in cents for this pickup date only. Marks the product on sale when lower than base price.</summary>
    public int? SalePriceCents { get; set; }

    /// <summary>Optional pickup-date override for rolling/volume pricing start quantity (null uses product default).</summary>
    public int? RollingPriceStartQuantityOverride { get; set; }

    /// <summary>Optional pickup-date override for rolling/volume additional roll price in cents (null uses product default).</summary>
    public int? RollingAdditionalPriceCentsOverride { get; set; }

    /// <summary>When true, disables the product's default rolling/volume pricing for this pickup date.</summary>
    public bool DisableRollingPricing { get; set; }

    public int SortOrder { get; set; }

    public bool IsOnSale(Product product) =>
        SalePriceCents is > 0 && SalePriceCents < product.PriceCents;

    public int GetEffectiveUnitPriceCents(Product product) =>
        IsOnSale(product) ? SalePriceCents!.Value : product.PriceCents;
}

/// <summary>A customer or visitor subscribed to email notifications when new pickup dates open.</summary>
public class PickupSubscriber
{
    public int Id { get; set; }

    [Required]
    [MaxLength(254)]
    public string Email { get; set; } = string.Empty;

    [MaxLength(450)]
    public string? UserId { get; set; }

    [MaxLength(200)]
    public string? Name { get; set; }

    public bool IsSubscribed { get; set; } = true;

    [Required]
    [MaxLength(64)]
    public string UnsubscribeToken { get; set; } = string.Empty;

    public DateTimeOffset SubscribedAt { get; set; }
    public DateTimeOffset? UnsubscribedAt { get; set; }
}

public static class CampaignStatuses
{
    public const string Draft = "Draft";
    public const string Sent = "Sent";
    public const string PartialFailure = "PartialFailure";
    public const string Failed = "Failed";
}

/// <summary>A broadcast email sent by the owner (pickup drop announcement or bakery update).</summary>
public static class CampaignAudiences
{
    public const string Subscribers = "Subscribers";
    public const string PaidCustomers = "PaidCustomers";
    public static readonly IReadOnlyList<string> All = [Subscribers, PaidCustomers,];
}
public class EmailCampaign
{
    public int Id { get; set; }
    public int? PickupDayId { get; set; }
    public PickupDay? PickupDay { get; set; }

    [Required]
    [MaxLength(200)]
    public string Subject { get; set; } = string.Empty;

    [MaxLength(200)]
    public string? Headline { get; set; }

    [MaxLength(5000)]
    public string MessageBody { get; set; } = string.Empty;

    /// <summary>Who it was sent to: one of <see cref="CampaignAudiences"/>.</summary>
    [Required]
    [MaxLength(32)]
    public string Audience { get; set; } = CampaignAudiences.Subscribers;

    [MaxLength(64)]
    public string? HeroImagePath { get; set; }

    [MaxLength(100)]
    public string? CtaLabel { get; set; }

    public bool IncludeMenu { get; set; } = true;
    public bool IncludePickupInfo { get; set; } = true;
    public int RecipientCount { get; set; }
    public int SentCount { get; set; }
    public int FailedCount { get; set; }

    [Required]
    [MaxLength(32)]
    public string Status { get; set; } = CampaignStatuses.Draft;

    [MaxLength(1000)]
    public string? ErrorSummary { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? SentAt { get; set; }
}

/// <summary>A message submitted through the public Contact page.</summary>
public class ContactMessage
{
    public int Id { get; set; }

    [Required]
    [MaxLength(200)]
    public string Name { get; set; } = string.Empty;

    [Required]
    [MaxLength(254)]
    public string Email { get; set; } = string.Empty;

    [Required]
    [MaxLength(120)]
    public string Topic { get; set; } = string.Empty;

    [Required]
    [MaxLength(4000)]
    public string Message { get; set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? HandledAt { get; set; }
}

/// <summary>
/// Owner-editable 3-color Little Drum theme tokens and logo uploads.
/// Null fields fall back to Airbase Bakery defaults (#1E324A, #F5F3EE, #B87D3B).
/// Always stored as a single row (Id = 1).
/// </summary>
public class SiteTheme
{
    public const int SettingsId = 1;

    public int Id { get; set; } = SettingsId;

    // 3 core Little Drum tokens: PrimaryColor (Primary/Ink), BackgroundColor (Surface/Paper), AccentColor (Secondary/Accent).
    // Additional columns are retained for EF Core schema compatibility with existing migrations.
    [MaxLength(16)] public string? PrimaryColor { get; set; }
    [MaxLength(16)] public string? PrimaryDarkColor { get; set; }
    [MaxLength(16)] public string? AccentColor { get; set; }
    [MaxLength(16)] public string? AccentTextColor { get; set; }
    [MaxLength(16)] public string? HighlightColor { get; set; }
    [MaxLength(16)] public string? SandColor { get; set; }
    [MaxLength(16)] public string? BackgroundColor { get; set; }
    [MaxLength(16)] public string? SurfaceColor { get; set; }
    [MaxLength(16)] public string? TextColor { get; set; }
    [MaxLength(16)] public string? MutedTextColor { get; set; }
    [MaxLength(16)] public string? BorderColor { get; set; }
    [MaxLength(16)] public string? SuccessColor { get; set; }
    [MaxLength(16)] public string? WarningColor { get; set; }

    [MaxLength(16)] public string? TertiaryColor { get; set; }
    [MaxLength(16)] public string? AccentSunflowerColor { get; set; }
    [MaxLength(16)] public string? AccentButterColor { get; set; }
    [MaxLength(16)] public string? AccentOrangeColor { get; set; }
    [MaxLength(16)] public string? AccentFuchsiaColor { get; set; }
    [MaxLength(16)] public string? AccentIceColor { get; set; }
    [MaxLength(16)] public string? AccentCyanColor { get; set; }
    [MaxLength(16)] public string? AccentBlushColor { get; set; }
    [MaxLength(16)] public string? AccentLavenderColor { get; set; }
    [MaxLength(16)] public string? WineColor { get; set; }
    [MaxLength(16)] public string? MidnightColor { get; set; }

    /// <summary>Main brand emblem / navbar &amp; footer logo (framed 1:1 circle, 64x64 viewBox).</summary>
    [MaxLength(64)] public string? LogoImagePath { get; set; }

    /// <summary>Browser tab favicon / app icon (framed 1:1 square).</summary>
    [MaxLength(64)] public string? FaviconImagePath { get; set; }

    /// <summary>Optional homepage hero illustration/photo override (unused; preserved for schema compatibility).</summary>
    [MaxLength(64)] public string? HeroImagePath { get; set; }

    [MaxLength(64)] public string? PresetName { get; set; }

    /// <summary>Optional active saved palette Id (null = Airbase Default).</summary>
    public int? ActivePaletteId { get; set; }
}

/// <summary>An owner-saved 3-color palette in Theme Studio (in addition to the built-in Airbase Default palette).</summary>
public class SavedThemePalette
{
    public int Id { get; set; }

    [Required]
    [MaxLength(80)]
    public string Name { get; set; } = string.Empty;

    [Required, MaxLength(16)] public string PrimaryColor { get; set; } = "#1E324A";
    [Required, MaxLength(16)] public string PrimaryDarkColor { get; set; } = "#1E324A";
    [Required, MaxLength(16)] public string AccentColor { get; set; } = "#B87D3B";
    [Required, MaxLength(16)] public string AccentTextColor { get; set; } = "#B87D3B";
    [Required, MaxLength(16)] public string HighlightColor { get; set; } = "#B87D3B";
    [Required, MaxLength(16)] public string SandColor { get; set; } = "#F5F3EE";
    [Required, MaxLength(16)] public string BackgroundColor { get; set; } = "#F5F3EE";
    [Required, MaxLength(16)] public string SurfaceColor { get; set; } = "#F5F3EE";
    [Required, MaxLength(16)] public string TextColor { get; set; } = "#1E324A";
    [Required, MaxLength(16)] public string MutedTextColor { get; set; } = "#4B5D73";
    [Required, MaxLength(16)] public string BorderColor { get; set; } = "#1E324A";
    [Required, MaxLength(16)] public string SuccessColor { get; set; } = "#1E324A";
    [Required, MaxLength(16)] public string WarningColor { get; set; } = "#B87D3B";

    [Required, MaxLength(16)] public string TertiaryColor { get; set; } = "#1E324A";
    [Required, MaxLength(16)] public string AccentSunflowerColor { get; set; } = "#B87D3B";
    [Required, MaxLength(16)] public string AccentButterColor { get; set; } = "#F5F3EE";
    [Required, MaxLength(16)] public string AccentOrangeColor { get; set; } = "#B87D3B";
    [Required, MaxLength(16)] public string AccentFuchsiaColor { get; set; } = "#B87D3B";
    [Required, MaxLength(16)] public string AccentIceColor { get; set; } = "#F5F3EE";
    [Required, MaxLength(16)] public string AccentCyanColor { get; set; } = "#B87D3B";
    [Required, MaxLength(16)] public string AccentBlushColor { get; set; } = "#F5F3EE";
    [Required, MaxLength(16)] public string AccentLavenderColor { get; set; } = "#1E324A";
    [Required, MaxLength(16)] public string WineColor { get; set; } = "#8C2D2D";
    [Required, MaxLength(16)] public string MidnightColor { get; set; } = "#1E324A";

    public DateTimeOffset CreatedAt { get; set; }
}