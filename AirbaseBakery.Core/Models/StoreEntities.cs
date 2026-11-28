using System.ComponentModel.DataAnnotations;

namespace AirbaseBakery.Core.Models;

public class Product
{
    public int Id { get; set; }
    [Required, MaxLength(200)] public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public int PriceCents { get; set; }
    public bool IsAvailable { get; set; }
    public string? ImagePath { get; set; }
}

public class StoreSettings
{
    public int Id { get; set; }
    public int MinimumNoticeDays { get; set; } = 3;
    public string TimeZoneId { get; set; } = "Europe/London";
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
    public static readonly IReadOnlyList<string> All = [Pending, Ready, Collected];
}

public class Order
{
    public int Id { get; set; }
    public string CustomerId { get; set; } = "";
    public DateOnly PickupDate { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public string PaymentStatus { get; set; } = PaymentStatuses.Pending;
    public string FulfillmentStatus { get; set; } = FulfillmentStatuses.Pending;
    public string? StripeSessionId { get; set; }
    public int NotificationAttempts { get; set; }
    public DateTimeOffset? NotificationSentAt { get; set; }
    public string? NotificationError { get; set; }
    public List<OrderItem> Items { get; set; } = [];
    public long TotalCents => Items.Sum(x => (long)x.UnitPriceCents * x.Quantity);
}

public class StripeEvent
{
    public string Id { get; set; } = "";
}

public class OrderItem
{
    public int Id { get; set; }
    public int OrderId { get; set; }
    public Order Order { get; set; } = null!;
    public int? ProductId { get; set; }
    public string ProductName { get; set; } = "";
    public int Quantity { get; set; }
    public int UnitPriceCents { get; set; }
}

public class CustomRequest
{
    public int Id { get; set; }
    public string? CustomerId { get; set; }
    public string Name { get; set; } = "";
    public string Email { get; set; } = "";
    public DateOnly? ApproximateDate { get; set; }
    public string Description { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
    /// <summary>Set when the owner marks the request as dealt with.</summary>
    public DateTimeOffset? HandledAt { get; set; }
}

/// <summary>Photo in the owner-managed homepage slideshow (independent of product listings).</summary>
public class GalleryImage
{
    public int Id { get; set; }
    [Required, MaxLength(64)] public string ImagePath { get; set; } = "";
    [Required, MaxLength(300)] public string AltText { get; set; } = "";
    [MaxLength(300)] public string? Caption { get; set; }
    public int SortOrder { get; set; }
}
