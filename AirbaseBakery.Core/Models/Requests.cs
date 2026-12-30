using System.ComponentModel.DataAnnotations;

namespace AirbaseBakery.Core.Models;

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
    public const string Refunded = "Refunded";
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

    /// <summary>Only when this order is handed over somewhere other than the pickup date's own place.</summary>
    [MaxLength(200)]
    public string? ApprovedPickupLocation { get; set; }

    [MaxLength(1000)]
    public string? ApprovedPickupInstructions { get; set; }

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

    /// <summary>The <see cref="QuoteToken"/> whose "approved" card the customer opened or closed. A new price has a new link, so it shows again.</summary>
    [MaxLength(64)]
    public string? SeenQuoteToken { get; set; }

    /// <summary>The private page where they see the price and pay.</summary>
    public static string PayPath(string quoteToken) => $"/CustomOrder/{Uri.EscapeDataString(quoteToken)}";

    /// <summary>Optional extra service fee in cents attached when quoting a private custom pickup date.</summary>
    public int? ServiceFeeCents { get; set; }

    /// <summary>Optional pickup day this custom bake request is targeting.</summary>
    public int? TargetPickupDayId { get; set; }

    /// <summary>Last calendar day the customer may pay an approved quote before it cancels automatically.</summary>
    public DateOnly? PaymentCutoffDate { get; set; }

    /// <summary>Set when the owner marks the request as dealt with.</summary>
    public DateTimeOffset? HandledAt { get; set; }

    /// <summary>A private pickup the owner made for this customer herself. They never asked, so it starts at waiting for payment.</summary>
    public bool MadeByOwner { get; set; }

    /// <summary>The email that brought a <see cref="MadeByOwner"/> one, kept so it can be sent again. Null is the usual words.</summary>
    [MaxLength(200)]
    public string? EmailSubject { get; set; }

    [MaxLength(200)]
    public string? EmailHeadline { get; set; }

    [MaxLength(4000)]
    public string? EmailBody { get; set; }

    /// <summary>What it says at the bottom, under the pay-by day and its button.</summary>
    [MaxLength(1000)]
    public string? EmailEnding { get; set; }

    /// <summary>What it says as a phone notification, when the owner wrote that herself. Null follows the email.</summary>
    [MaxLength(PhoneNoticeLimits.Title)]
    public string? PhoneTitle { get; set; }

    [MaxLength(PhoneNoticeLimits.Text)]
    public string? PhoneText { get; set; }

    /// <summary>Whether it is also shown on phones, and not only emailed.</summary>
    public bool AlsoPhones { get; set; } = true;

    public List<CustomRequestImage> Images { get; set; } = [];
    public List<CustomRequestItem> RequestedItems { get; set; } = [];
}

/// <summary>What the email about a private pickup the owner made says until she changes it.</summary>
public static class PrivatePickupInvite
{
    public const string Subject = "A private pickup, just for you";
    public const string Headline = "A pickup just for you";
    public const string Message = "I set aside a private pickup for you. Take a look, and it's yours once you've paid.";
    public const string Ending = "I start on your order once you've paid. Need to cancel after that? Message me.";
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

/// <summary>Inspiration photo attached to a custom request. Only the owner can view these.</summary>
public class CustomRequestImage
{
    public int Id { get; set; }
    public int CustomRequestId { get; set; }

    [Required]
    [MaxLength(64)]
    public string ImagePath { get; set; } = string.Empty;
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

    [MaxLength(5000)]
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
