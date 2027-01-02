using System.ComponentModel.DataAnnotations;

namespace AirbaseBakery.Core.Models;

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

/// <summary>An account that closed the "Add it to your phone" bar or tapped Add, so it is never offered again.</summary>
public class PhoneOfferAnswer
{
    [Key]
    [MaxLength(450)]
    public string UserId { get; set; } = string.Empty;

    public DateTimeOffset AnsweredAt { get; set; }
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

    /// <summary>Signed in with a password that has since changed, so nothing is shown there. Filled in for the list of phones.</summary>
    [System.ComponentModel.DataAnnotations.Schema.NotMapped]
    public bool IsSignedOut { get; set; }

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
