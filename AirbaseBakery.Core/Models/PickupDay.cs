using System.ComponentModel.DataAnnotations;

namespace AirbaseBakery.Core.Models;

/// <summary>A scheduled storefront pickup date ("bake drop") with date-specific menu, stock limits, and sales.</summary>
public class PickupDay
{
    public int Id { get; set; }
    public DateOnly Date { get; set; }

    [MaxLength(160)]
    public string? Title { get; set; }

    [MaxLength(120)]
    public string? PickupWindow { get; set; }

    /// <summary>Where this day's orders are handed over. Every date has its own, because the place can change.</summary>
    [MaxLength(200)]
    public string Location { get; set; } = string.Empty;

    /// <summary>How to collect: where to park, which door, who to ask for.</summary>
    [MaxLength(1000)]
    public string Instructions { get; set; } = string.Empty;

    /// <summary>Last calendar day customers may place orders for this pickup date. Null keeps orders open through the pickup day.</summary>
    public DateOnly? OrderCutoffDate { get; set; }

    /// <summary>Last calendar day customers can self-cancel for a free automatic refund. After this date, all sales are final.</summary>
    public DateOnly? FreeRefundDeadlineDate { get; set; }

    /// <summary>When true, the owner has explicitly stopped accepting new orders for this pickup date.</summary>
    public bool OrdersClosedManually { get; set; }

    /// <summary>Timestamp when the owner's "ordering window closed" summary email was sent.</summary>
    public DateTimeOffset? CutoffNotificationSentAt { get; set; }

    /// <summary>Optional cap on total rolls across all bakes for this pickup date. Null means uncapped.</summary>
    public int? MaxTotalRolls { get; set; }

    public bool IsPublished { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? AnnouncementSentAt { get; set; }

    public List<PickupDayItem> Items { get; set; } = [];

    /// <summary>Where the owner sees what to bake for it.</summary>
    public static string PlannerPath(int id) => $"/Owner/Planner?pickupDayId={id}";
}

/// <summary>One bake offered on a specific <see cref="PickupDay"/> with stock limit, per-order cap, and optional sale price.</summary>
public class PickupDayItem
{
    public int Id { get; set; }
    public int PickupDayId { get; set; }
    public PickupDay PickupDay { get; set; } = null!;
    public int ProductId { get; set; }
    public Product Product { get; set; } = null!;

    /// <summary>Optional max of this bake across all orders on this pickup date. Null means no limit of its own.</summary>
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
