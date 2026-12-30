using System.ComponentModel.DataAnnotations;

namespace AirbaseBakery.Core.Models;

/// <summary>How long the owner's words in an email can be, wherever she writes one.</summary>
public static class EmailLimits
{
    public const int Subject = 200;
    public const int Headline = 200;
    public const int Body = 4000;
    public const int Ending = 1000;
}

/// <summary>The owner's own words in an email that goes out by itself, and on phones. What is null follows <see cref="Services.AutomaticEmails"/>.</summary>
public class EmailWords
{
    /// <summary>The key of one of <see cref="Services.AutomaticEmails.All"/>.</summary>
    [Key]
    [MaxLength(40)]
    public string EmailKey { get; set; } = string.Empty;

    [MaxLength(EmailLimits.Headline)]
    public string? Headline { get; set; }

    [MaxLength(EmailLimits.Body)]
    public string? Body { get; set; }

    [MaxLength(EmailLimits.Ending)]
    public string? Ending { get; set; }

    [MaxLength(PhoneNoticeLimits.Title)]
    public string? PhoneTitle { get; set; }

    [MaxLength(PhoneNoticeLimits.Text)]
    public string? PhoneText { get; set; }
}
