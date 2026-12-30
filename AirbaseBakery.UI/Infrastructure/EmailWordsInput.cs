using System.ComponentModel.DataAnnotations;
using AirbaseBakery.Core.Models;

namespace AirbaseBakery.UI.Infrastructure;

/// <summary>
/// The words of one email and its phone notification, the same on every page the owner writes one. <c>_EmailWords</c> shows the
/// boxes and <c>_EmailPreview</c> what they turn into; <c>&lt;message-editor&gt;</c> puts the two together.
/// </summary>
public class EmailWordsInput
{
    [StringLength(EmailLimits.Subject)]
    public string? Subject { get; set; }

    [Display(Name = "Big heading")]
    [StringLength(EmailLimits.Headline)]
    public string? Headline { get; set; }

    [Display(Name = "Message")]
    [StringLength(EmailLimits.Body)]
    public string? Body { get; set => field = Typed(value); }

    [Display(Name = "Message at the bottom")]
    [StringLength(EmailLimits.Ending)]
    public string? Ending { get; set => field = Typed(value); }

    [StringLength(PhoneNoticeLimits.Title)]
    public string? PhoneTitle { get; set; }

    [StringLength(PhoneNoticeLimits.Text)]
    public string? PhoneText { get; set => field = Typed(value); }

    public bool AlsoPhones { get; set; } = true;

    /// <summary>The box counts a line break as one.</summary>
    private static string? Typed(string? text) => text?.ReplaceLineEndings("\n");
}

/// <summary>What differs between the pages that use <c>&lt;message-editor&gt;</c>.</summary>
public sealed record EmailWordsOptions
{
    /// <summary>For an email that goes out by itself: its subject stays the site's, and it always goes to phones too.</summary>
    public bool IsAutomatic { get; init; }

    /// <summary>It can't go out without a subject and a message.</summary>
    public bool IsNeeded { get; init; }

    /// <summary>What it says where she leaves a box blank, shown in that box.</summary>
    public EmailWordsInput Usual { get; init; } = new();

    /// <summary>Words that follow the chosen pickup day, with {day} for the day.</summary>
    public (string Subject, string Headline)? FollowsDay { get; init; }

    /// <summary>The {{ }} parts that fill themselves in, and what each one is.</summary>
    public IReadOnlyList<(string Part, string? Meaning)> Parts { get; init; } = [];

    /// <summary>The same for the notification on a phone, when it has parts of its own.</summary>
    public IReadOnlyList<(string Part, string? Meaning)> PhoneParts { get; init; } = [];

    /// <summary>False for a message that only goes out by email.</summary>
    public bool HasPhone { get; init; } = true;

    /// <summary>When it goes to phones, if that isn't every time.</summary>
    public string? PhoneWhen { get; init; }

    /// <summary>Said in place of the box when the text on a phone isn't written here.</summary>
    public string? PhoneTextNote { get; init; }

    public static string InWords(IReadOnlyList<(string Part, string? Meaning)> parts) =>
        "These fill themselves in: " + string.Join(", ", parts.Select(p => $"{{{{{p.Part}}}}}{(p.Meaning is null ? null : $" ({p.Meaning})")}")) + ".";
}
