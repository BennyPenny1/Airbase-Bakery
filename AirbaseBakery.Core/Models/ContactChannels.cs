using System.ComponentModel.DataAnnotations;

namespace AirbaseBakery.Core.Models;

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
