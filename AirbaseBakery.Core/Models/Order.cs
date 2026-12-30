using System.ComponentModel.DataAnnotations.Schema;
using System.ComponentModel.DataAnnotations;

namespace AirbaseBakery.Core.Models;

public static class PaymentStatuses
{
    public const string Pending = "Pending";
    public const string Paid = "Paid";
    public const string Expired = "Expired";
    public const string Refunding = "Refunding";
    public const string Refunded = "Refunded";
}

public static class FulfillmentStatuses
{
    public const string Pending = "Pending";

    /// <summary>No longer set. Older orders that have it still count as <see cref="Pending"/>.</summary>
    public const string Ready = "Ready";

    public const string Collected = "Collected";
    public const string NoShow = "NoShow";
    public static readonly IReadOnlyList<string> All = [Pending, Collected, NoShow];

    /// <summary>Still to be handed over.</summary>
    public static readonly IReadOnlyList<string> Open = [Pending, Ready];
}

/// <summary>Who to hand the order to and where to send the confirmation, when they have no account.</summary>
public sealed record GuestDetails(string Name, string Email);

public class Order
{
    public const string GuestPrefix = "guest:";

    public int Id { get; set; }

    /// <summary>The account, or <see cref="GuestPrefix"/> and an id for someone without one.</summary>
    public string CustomerId { get; set; } = string.Empty;

    [MaxLength(120)]
    public string? GuestName { get; set; }

    [MaxLength(254)]
    public string? GuestEmail { get; set; }

    /// <summary>The secret in a guest's link to their order. Whoever has it can see and cancel the order.</summary>
    [MaxLength(64)]
    public string? GuestKey { get; set; }

    [NotMapped]
    public bool IsGuest => CustomerId.StartsWith(GuestPrefix, StringComparison.Ordinal);

    /// <summary>Paid, and not picked up yet.</summary>
    [NotMapped]
    public bool IsToHandOver => PaymentStatus == PaymentStatuses.Paid && FulfillmentStatuses.Open.Contains(FulfillmentStatus);

    /// <summary>The page with their confirmation code. Guests need the key in it, because they can't sign in.</summary>
    public static string PassPath(int id, string? guestKey) =>
        $"/Orders/Confirmation/{id}" + (guestKey is null ? string.Empty : $"?key={guestKey}");

    public DateOnly PickupDate { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public string PaymentStatus { get; set; } = PaymentStatuses.Pending;
    public string FulfillmentStatus { get; set; } = FulfillmentStatuses.Pending;
    public string? StripePaymentIntentId { get; set; }
    public int NotificationAttempts { get; set; }
    public DateTimeOffset? NotificationSentAt { get; set; }
    public string? NotificationError { get; set; }

    public const int MaxNotes = 4000;

    /// <summary>What to know when baking it: the note from checkout, or the whole request for a custom order.</summary>
    [MaxLength(MaxNotes)]
    public string? CustomerNotes { get; set; }

    [MaxLength(40)]
    public string? PromoCode { get; set; }

    public long DiscountCents { get; set; }

    /// <summary>What the offer was called when they ordered. Null for a plain code.</summary>
    [MaxLength(180)]
    public string? PromoName { get; set; }

    /// <summary>The offer was a loyalty reward, so its cost is counted apart from promos.</summary>
    public bool IsReward { get; set; }

    /// <summary>A free gift to pack that isn't one of the bakes.</summary>
    [MaxLength(120)]
    public string? GiftName { get; set; }

    public int? GiftCostCents { get; set; }

    /// <summary>What to call the discount on this order.</summary>
    [NotMapped]
    public string PromoLabel => PromoName ?? $"Promo ({PromoCode})";

    /// <summary>What the offer cost the bakery: the money taken off, and the gift.</summary>
    [NotMapped]
    public long PromoCostCents => DiscountCents + (GiftCostCents ?? 0);

    /// <summary>True when created from an approved custom bake or private pickup request (fixed price, notifies owner when paid).</summary>
    public bool IsCustomOrder { get; set; }

    public int? CustomRequestId { get; set; }

    /// <summary>When the money came in. A custom order can be paid days after it was priced.</summary>
    public DateTimeOffset? PaidAt { get; set; }

    /// <summary>When a refund was asked for, so one that was cut off halfway can be finished.</summary>
    public DateTimeOffset? RefundStartedAt { get; set; }

    public DateTimeOffset? RefundedAt { get; set; }

    /// <summary>What went back to the customer. A paid order has some here after a part refund in Stripe or a lost dispute.</summary>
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

    /// <summary>No longer set. Kept for what older orders have.</summary>
    public DateTimeOffset? ReadyEmailSentAt { get; set; }

    /// <summary>What goes in each box, for the labels. Empty when it all goes in one.</summary>
    public List<List<PackedItem>> Boxes { get; set; } = [];

    public List<OrderItem> Items { get; set; } = [];

    /// <summary>Everything the customer wrote: the notes on single bakes first, then the one for the whole order. Null when there is nothing.</summary>
    [NotMapped]
    public string? AllNotes => NotesOn(null);

    /// <param name="itemIds">Only the notes about these items, and the one for the whole order. Null for all of them.</param>
    public string? NotesOn(IReadOnlyCollection<int>? itemIds)
    {
        IEnumerable<string> lines = Bakes.Where(i => itemIds is null || itemIds.Contains(i.Id))
            .SelectMany(i => i.Notes.Select(n => $"{(n.Quantity < i.Quantity ? $"{n.Quantity} of {i.Quantity} " : string.Empty)}{i.ProductName}: {n.Text}"));
        string all = string.Join('\n', string.IsNullOrWhiteSpace(CustomerNotes) ? lines : lines.Append(CustomerNotes));
        return all.Length == 0 ? null : all;
    }

    /// <summary>The items to bake and box, without charges such as a service fee.</summary>
    [NotMapped]
    public IEnumerable<OrderItem> Bakes => Items.Where(i => !i.IsFee);

    /// <summary>A paid order whose profit can't be known yet, because a bake in it has no cost.</summary>
    public bool IsMissingCost => PaymentStatus == PaymentStatuses.Paid && Bakes.Any(i => i.UnitCostCents is null);

    public long SubtotalCents => Items.Sum(x => x.GetLineTotalCents());
    public long TotalCents => Math.Max(0, SubtotalCents - DiscountCents);

    /// <summary>
    /// What this order paid because it added a bake that is cheaper than the free one on an earlier order for the same date.
    /// It takes back part of that reward, so it isn't a sale.
    /// </summary>
    [NotMapped]
    public long RewardChangeCents => Items.Where(i => i.IsRewardChange).Sum(i => i.GetLineTotalCents());

    /// <summary>That, and what it paid to take the date's earlier promo or reward off and use another one.</summary>
    [NotMapped]
    public long OfferChangeCents => Items.Where(i => i.IsOfferChange).Sum(i => i.GetLineTotalCents());

    /// <summary>The part of it that takes back a reward, which costs less then.</summary>
    [NotMapped]
    public long RewardBackCents => Items.Where(i => i.IsRewardChange || i.IsRewardBack).Sum(i => i.GetLineTotalCents());

    /// <summary>What the bakery still has of a paid order.</summary>
    public long KeptCents => Math.Max(0, TotalCents - RefundedCents);

    /// <summary>A paid order whose money all went back, because the customer's bank took it.</summary>
    [NotMapped]
    public bool IsMoneyGone => TotalCents > 0 && KeptCents == 0;

    /// <summary>The moment the sale counts from.</summary>
    [NotMapped]
    public DateTimeOffset SoldAt => PaidAt ?? CreatedAt;
}

/// <summary>What a customer wrote about some or all of one bake in their order.</summary>
/// <param name="Quantity">How many of it the note is for.</param>
public sealed record ItemNote(int Quantity, string Text)
{
    public const int MaxLength = 200;

    /// <summary>For one bake.</summary>
    public const int MaxNotes = 4;

    /// <summary>The notes without empty ones, and none for more than was ordered. No quantity means all of it.</summary>
    public static List<ItemNote> Clean(IEnumerable<ItemNote>? notes, int ordered) =>
        (notes ?? []).Where(n => !string.IsNullOrWhiteSpace(n.Text))
        .Take(MaxNotes)
        .Select(n => new ItemNote(
            n.Quantity < 1 ? ordered : Math.Min(n.Quantity, ordered),
            n.Text.Trim() is { Length: > MaxLength } text ? text[..MaxLength] : n.Text.Trim()))
        .ToList();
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

    public List<ItemNote> Notes { get; set; } = [];

    /// <summary>A charge, such as a service fee or a one-time item on a custom order, rather than something to bake.</summary>
    public bool IsFee { get; set; }

    public const string ServiceFeeName = "Private pickup service fee";

    /// <summary>One of <see cref="OfferCharges"/> on a charge that takes back some or all of an earlier offer. Null on anything else.</summary>
    [MaxLength(20)]
    public string? Charge { get; set; }

    /// <inheritdoc cref="Order.RewardChangeCents"/>
    [NotMapped]
    public bool IsRewardChange => Charge == OfferCharges.RewardMoved;

    [NotMapped]
    public bool IsRewardBack => Charge == OfferCharges.RewardBack;

    /// <summary>A charge that takes back some or all of an earlier offer, rather than a sale.</summary>
    [NotMapped]
    public bool IsOfferChange => Charge is not null;

    /// <summary>"4 × Classic Roll". A charge for a changed offer isn't something they get one of, so that is only its name.</summary>
    [NotMapped]
    public string Line => IsOfferChange ? ProductName : $"{Quantity} × {ProductName}";

    public long GetLineTotalCents() => LineTotalCents ?? (long)UnitPriceCents * Quantity;
}

/// <summary>Why an order pays back an earlier offer for its pickup date.</summary>
public static class OfferCharges
{
    /// <summary>The free bake moved to a cheaper one, so part of the reward goes back.</summary>
    public const string RewardMoved = "RewardMoved";

    /// <summary>The date's reward or promo was replaced by another offer.</summary>
    public const string RewardBack = "RewardBack";
    public const string PromoBack = "PromoBack";
}

public class StripeEvent
{
    public string Id { get; set; } = string.Empty;
}
