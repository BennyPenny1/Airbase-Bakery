using System.ComponentModel.DataAnnotations;

namespace AirbaseBakery.Core.Models;

/// <summary>
/// A payment taken outside the online shop (Venmo, cash, etc.) that the owner records by hand
/// so it still counts in the dashboard's sales figures.
/// </summary>
public class ManualPayment
{
    /// <summary>What all of it cost to make. Null when nobody has filled that in.</summary>
    public long? CostCents => (long?)UnitCostCents * Quantity;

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
