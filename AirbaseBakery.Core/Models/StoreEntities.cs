using System.ComponentModel.DataAnnotations.Schema;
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
    /// <summary>Blank until the owner saves one in Settings: the configured zone is used.</summary>
    public string TimeZoneId { get; set; } = string.Empty;

    /// <summary>Secret token in the owner's calendar subscription URL (.ics). Regenerate to revoke.</summary>
    [MaxLength(64)]
    public string? CalendarFeedToken { get; set; }

    /// <summary>Secret in the link that lets someone past the closed sign. Null when no link is in use; clearing it shuts out everyone who used it.</summary>
    [MaxLength(64)]
    public string? VisitorPassToken { get; set; }

    /// <summary>When true, customers cannot place new online orders.</summary>
    public bool OrdersPaused { get; set; }

    [MaxLength(400)]
    public string? OrdersPausedMessage { get; set; }

    /// <summary>Fewest bakes, all kinds together, someone can ask for on a private pickup date. Null when any amount is fine.</summary>
    public int? PrivatePickupMinimum { get; set; }

    /// <summary>Whether the storefront shows seasonal banners and effects at all.</summary>
    public bool SeasonalThemeEnabled { get; set; } = true;

    /// <summary>Keys of <see cref="Seasons"/> whose banner and effect the owner turned off.</summary>
    public List<string> DisabledSeasonKeys { get; set; } = [];

    /// <summary>Keys of the OwnerNotices that are emailed to the owner. Null until they choose: each has its own starting point.</summary>
    public List<string>? OwnerEmailNotices { get; set; }

    /// <summary>The same for the owner's phone.</summary>
    public List<string>? OwnerPhoneNotices { get; set; }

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

    /// <summary>What to know when baking it: the note from checkout, or the whole request for a custom order.</summary>
    [MaxLength(4000)]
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

    /// <summary>True when created from an approved custom bake or custom date request (fixed price, notifies owner when paid).</summary>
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

public class PromoCode : OfferRules
{
    public int Id { get; set; }

    /// <summary>Optional bigger steps for dollars off. An order gets the highest one it reaches, and never more than one.</summary>
    public List<PromoStep> MoreSteps { get; set; } = [];

    /// <summary>Every step of dollars off, smallest first.</summary>
    [NotMapped]
    public IEnumerable<PromoStep> Steps => MoreSteps.Prepend(new PromoStep(MinimumCents ?? 0, AmountOffCents ?? 0)).OrderBy(s => s.SpendCents);

    [NotMapped]
    public override string Offer => MoreSteps.Count > 0 ? $"Up to {Dollars(Steps.Max(s => s.OffCents))} off" : base.Offer;

    [NotMapped]
    public override string OfferInFull => MoreSteps.Count > 0 ? Offer : base.OfferInFull;

    [Required]
    [MaxLength(40)]
    public string Code { get; set; } = string.Empty;

    public DateOnly? ExpiresOn { get; set; }
    public int? MaxUses { get; set; }
    public int TimesUsed { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>When true, only users listed in <see cref="Recipients"/> may redeem this promo code.</summary>
    public bool IsRestrictedToRecipients { get; set; }

    public List<PromoCodeRecipient> Recipients { get; set; } = [];

    /// <summary>The email that announced it, kept so it can still go to people it didn't reach.</summary>
    [MaxLength(200)]
    public string? EmailSubject { get; set; }

    [MaxLength(4000)]
    public string? EmailBody { get; set; }

    public int EmailsUnsent { get; set; }

    /// <summary>When the last batch started, while the email is going out. Old means it was cut short.</summary>
    public DateTimeOffset? EmailSendingAt { get; set; }
    public List<PromoEmailDelivery> EmailDeliveries { get; set; } = [];

    /// <summary>The first day it works. Null means right away.</summary>
    public DateOnly? StartsOn { get; set; }

    /// <summary>
    /// Key of the <see cref="Seasons"/> it was made for, or null. Its first and last day are that season's next run, so it
    /// doesn't come back by itself a year later.
    /// </summary>
    [MaxLength(40)]
    public string? SeasonKey { get; set; }

    [NotMapped]
    public Season? Season => Seasons.Find(SeasonKey);

    /// <summary>The main promo: the banner shows it with its code. Never two on the same day.</summary>
    public bool IsAnnounced { get; set; }

    /// <summary>The day its email goes out by itself, or null when there is none waiting.</summary>
    public DateOnly? EmailOn { get; set; }

    public bool OncePerCustomer { get; set; }

    /// <summary>The loyalty reward this came from, or null for a promo the owner made.</summary>
    public int? RewardId { get; set; }

    /// <summary>What they paid for it in points.</summary>
    public int? RewardPoints { get; set; }
}

public class StripeEvent
{
    public string Id { get; set; } = string.Empty;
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

/// <summary>Someone who already got the email about a promo code.</summary>
public class PromoEmailDelivery
{
    public int Id { get; set; }
    public int PromoCodeId { get; set; }

    [Required]
    [MaxLength(256)]
    public string Email { get; set; } = string.Empty;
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

/// <summary>Inspiration photo attached to a custom request. Only the owner can view these.</summary>
public class CustomRequestImage
{
    public int Id { get; set; }
    public int CustomRequestId { get; set; }

    [Required]
    [MaxLength(64)]
    public string ImagePath { get; set; } = string.Empty;
}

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

/// <summary>A phone or computer that shows notifications for one account. Goes with the account when it is deleted.</summary>
public class PushDevice
{
    public int Id { get; set; }

    [MaxLength(450)]
    public string UserId { get; set; } = string.Empty;

    /// <summary>The account's stamp when the phone was last signed in. A new password makes a new one, which silences other phones.</summary>
    [MaxLength(256)]
    public string SecurityStamp { get; set; } = string.Empty;

    /// <summary>Where the browser's maker takes notifications for this phone.</summary>
    [MaxLength(2000)]
    public string Endpoint { get; set; } = string.Empty;

    /// <summary>Finds the phone by its address, which is too long for an index.</summary>
    [MaxLength(64)]
    public string EndpointHash { get; set; } = string.Empty;

    /// <summary>With <see cref="Secret"/>, encrypts notifications so only this phone can read them.</summary>
    [MaxLength(100)]
    public string PublicKey { get; set; } = string.Empty;

    [MaxLength(100)]
    public string Secret { get; set; } = string.Empty;

    /// <summary>What kind of device it is, so its owner can tell them apart: "iPhone".</summary>
    [MaxLength(40)]
    public string Name { get; set; } = string.Empty;

    /// <summary>Also show new pickup dates and offers, not only the customer's own orders and messages.</summary>
    public bool WantsNews { get; set; } = true;

    public DateTimeOffset CreatedAt { get; set; }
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

    /// <summary>Everyone who signed up or has an account, except people who unsubscribed. For season messages.</summary>
    public const string Everyone = "Everyone";

    /// <summary>The ones the owner can write to from the studio.</summary>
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

    /// <summary>The <see cref="Seasons"/> key of a season's message, whose drawing is across the top.</summary>
    [MaxLength(40)]
    public string? SeasonKey { get; set; }

    /// <summary>The code in it, if any.</summary>
    [MaxLength(40)]
    public string? PromoCode { get; set; }

    [MaxLength(64)]
    public string? HeroImagePath { get; set; }

    [MaxLength(100)]
    public string? CtaLabel { get; set; }

    public bool IncludeMenu { get; set; } = true;
    public bool IncludePickupInfo { get; set; } = true;
    public int RecipientCount { get; set; }
    public int SentCount { get; set; }
    public int FailedCount { get; set; }

    /// <summary>How many people got it as a notification on their phone. Null when it was only emailed.</summary>
    public int? PhoneCount { get; set; }

    [Required]
    [MaxLength(32)]
    public string Status { get; set; } = CampaignStatuses.Draft;

    [MaxLength(1000)]
    public string? ErrorSummary { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? SentAt { get; set; }

    /// <summary>Who already got it, so the rest can be emailed later without anyone getting it twice.</summary>
    public List<EmailCampaignDelivery> Deliveries { get; set; } = [];
}

/// <summary>The message customers get when a season starts, as the owner set it up.</summary>
public class SeasonMessage
{
    /// <summary>One of the <see cref="Seasons"/>.</summary>
    [Key]
    [MaxLength(40)]
    public string SeasonKey { get; set; } = string.Empty;

    public bool IsOn { get; set; }

    /// <summary>Null while it is the built-in one.</summary>
    [MaxLength(200)]
    public string? Subject { get; set; }

    [MaxLength(4000)]
    public string? Body { get; set; }

    /// <summary>The first day of the run it last went out for, so each run gets it once.</summary>
    public DateOnly? SentForRun { get; set; }
}

/// <summary>One address an <see cref="EmailCampaign"/> reached.</summary>
public class EmailCampaignDelivery
{
    public int Id { get; set; }
    public int EmailCampaignId { get; set; }

    [Required]
    [MaxLength(254)]
    public string Email { get; set; } = string.Empty;
}

/// <summary>
/// Everything a customer and the bakery have said to each other about one order, one custom request, or one question.
/// </summary>
public class Conversation
{
    public int Id { get; set; }

    /// <summary>The unguessable part of the link that lets a guest read and answer without an account.</summary>
    [MaxLength(64)]
    public string Token { get; set; } = string.Empty;

    [MaxLength(450)]
    public string? CustomerId { get; set; }

    [MaxLength(200)]
    public string Name { get; set; } = string.Empty;

    [MaxLength(254)]
    public string Email { get; set; } = string.Empty;

    [MaxLength(120)]
    public string Topic { get; set; } = string.Empty;

    public int? OrderId { get; set; }
    public Order? Order { get; set; }
    public int? CustomRequestId { get; set; }
    public CustomRequest? CustomRequest { get; set; }

    /// <summary>The customer spoke last and the owner hasn't answered or put it aside.</summary>
    public bool NeedsReply { get; set; }

    /// <summary>The bakery wrote something the customer hasn't opened yet.</summary>
    public bool CustomerUnread { get; set; }

    public List<ConversationMessage> Messages { get; set; } = [];
}

public class ConversationMessage
{
    public const int MaxLength = 4000;

    public int Id { get; set; }
    public int ConversationId { get; set; }
    public Conversation Conversation { get; set; } = null!;
    public bool FromBakery { get; set; }

    [MaxLength(MaxLength)]
    public string Body { get; set; } = string.Empty;

    public DateTimeOffset SentAt { get; set; }

    /// <summary>The email about it didn't go out, so sending the same words again must try once more.</summary>
    public bool EmailFailed { get; set; }
}

/// <summary>
/// The owner's three colors and logos, always a single row (Id = 1). Blank colors fall back to <see cref="SitePalette.Default"/>.
/// </summary>
public class SiteTheme
{
    public const int SettingsId = 1;

    public int Id { get; set; } = SettingsId;

    [MaxLength(7)] public string? PrimaryColor { get; set; }
    [MaxLength(7)] public string? SurfaceColor { get; set; }
    [MaxLength(7)] public string? AccentColor { get; set; }

    /// <summary>Main logo, shown in a circle.</summary>
    [MaxLength(64)] public string? LogoImagePath { get; set; }

    /// <summary>Wide logo for the footer, sign-in and photo-less spots. Blank uses the main logo.</summary>
    [MaxLength(64)] public string? WideLogoImagePath { get; set; }

    /// <summary>Browser tab and phone home screen icon. Blank uses the main logo.</summary>
    [MaxLength(64)] public string? FaviconImagePath { get; set; }

    /// <summary>The colors in use, including while no theme has been saved.</summary>
    public static SitePalette PaletteOf(SiteTheme? theme)
    {
        static string Pick(string? saved, string fallback) => SitePalette.IsHex(saved) ? saved! : fallback;
        return new SitePalette(
            string.Empty,
            string.Empty,
            Pick(theme?.PrimaryColor, SitePalette.Default.Primary),
            Pick(theme?.SurfaceColor, SitePalette.Default.Surface),
            Pick(theme?.AccentColor, SitePalette.Default.Accent));
    }
}

/// <summary>Three colors the owner named and kept, listed beside <see cref="SitePalette.BuiltIn"/>.</summary>
public class SavedThemePalette
{
    public int Id { get; set; }

    [Required]
    [MaxLength(80)]
    public string Name { get; set; } = string.Empty;

    [Required, MaxLength(7)] public string PrimaryColor { get; set; } = string.Empty;
    [Required, MaxLength(7)] public string SurfaceColor { get; set; } = string.Empty;
    [Required, MaxLength(7)] public string AccentColor { get; set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; set; }

    public SitePalette ToPalette() => new($"saved-{Id}", Name, PrimaryColor, SurfaceColor, AccentColor);
}
