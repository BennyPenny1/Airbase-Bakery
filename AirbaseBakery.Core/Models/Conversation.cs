using System.ComponentModel.DataAnnotations;

namespace AirbaseBakery.Core.Models;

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
