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

    /// <summary>What happens after the pay-by day. It follows the day itself, on every page and in every email.</summary>
    public const string IfNotPaid = "If it isn't paid by then, it cancels by itself.";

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

    /// <summary>The email that brought a <see cref="MadeByOwner"/> one, kept so a new price starts from the same words. Null is the usual ones.</summary>
    [MaxLength(EmailLimits.Subject)]
    public string? EmailSubject { get; set; }

    [MaxLength(EmailLimits.Headline)]
    public string? EmailHeadline { get; set; }

    [MaxLength(EmailLimits.Body)]
    public string? EmailBody { get; set; }

    /// <summary>What it says at the bottom, under the pay-by day and its button.</summary>
    [MaxLength(EmailLimits.Ending)]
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

/// <summary>A request in words: the list of bakes the site writes, and under it what the customer wrote.</summary>
public static class RequestWords
{
    /// <summary>In requests sent before 2027, when the customer wanted so many of a bake that was only in their note.</summary>
    public const string CustomBakeLine = "custom bake (see notes)";

    private const string BakesHeading = "Requested bakes:\n";
    private const string OldBakesHeading = "Requested flavors:\n"; // still in requests sent before 2027

    /// <summary>The most a customer can write. With the site's list of bakes it has to fit in <see cref="Order.MaxNotes"/>.</summary>
    public const int MaxNote = 3000;

    private const string CutShort = "\n… (the rest is in the request)";
    private const string NotesHeading = "\n\nNotes:\n";

    public static string Write(IEnumerable<(int Quantity, string Name)> bakes, string note)
    {
        List<string> asked = bakes.Select(x => $"- {x.Quantity} x {x.Name}").ToList();
        return asked.Count == 0 ? note : BakesHeading + string.Join("\n", asked) + (note.Length == 0 ? string.Empty : NotesHeading + note);
    }

    /// <summary>How much they can write with these bakes: <see cref="MaxNote"/>, or less when the list itself is very long.</summary>
    public static int RoomFor(IEnumerable<(int Quantity, string Name)> bakes) =>
        Math.Clamp(Order.MaxNotes - (Write(bakes, "x").Length - 1), 0, MaxNote);

    /// <summary>The request as its order's notes. One sent when more could be typed can be too long, and then it says so.</summary>
    public static string? ForOrder(string? description) =>
        description?.Length > Order.MaxNotes ? description[..(Order.MaxNotes - CutShort.Length)] + CutShort : description;

    /// <summary>The whole request to read, with the list's heading as it is called now.</summary>
    public static string Shown(string description)
    {
        string text = description.ReplaceLineEndings("\n");
        return text.StartsWith(OldBakesHeading, StringComparison.Ordinal) ? BakesHeading + text[OldBakesHeading.Length..] : description;
    }

    /// <summary>
    /// What the customer wrote themselves, and how many custom bakes the site's list asks for. The request must have its
    /// items loaded: without any, a note that only looks like the list is their own.
    /// </summary>
    public static (string Note, string? CustomBakes) Of(CustomRequest request) =>
        request.RequestedItems.Count > 0 || request.Description.Contains(CustomBakeLine) ? Split(request.Description) : (request.Description, null);

    /// <inheritdoc cref="Of"/>
    public static (string Note, string? CustomBakes) Split(string description)
    {
        string text = description.ReplaceLineEndings("\n");
        if (!text.StartsWith(BakesHeading, StringComparison.Ordinal) && !text.StartsWith(OldBakesHeading, StringComparison.Ordinal))
        {
            return (description, null);
        }

        int notes = text.IndexOf(NotesHeading, StringComparison.Ordinal);
        string list = notes < 0 ? text : text[..notes];
        string? custom = list.Split('\n').FirstOrDefault(l => l.EndsWith($" x {CustomBakeLine}", StringComparison.Ordinal));
        return (notes < 0 ? string.Empty : text[(notes + NotesHeading.Length)..], custom?[2..^$" x {CustomBakeLine}".Length]);
    }
}

/// <summary>What the email about a private pickup the owner made says until she changes it.</summary>
public static class PrivatePickupInvite
{
    public const string Subject = "A private pickup, just for you";
    public const string Headline = "A pickup just for you";
    public const string Message = "I set aside a private pickup for you. Take a look, and it's yours once you've paid.";
    public const string Ending = "I start on your order once you've paid.";
}

/// <summary>A bake from the catalog, and how many of it a request asks for.</summary>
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
