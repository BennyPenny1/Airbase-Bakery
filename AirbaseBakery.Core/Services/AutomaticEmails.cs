using System.Text.RegularExpressions;
using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.Core.Services;

/// <summary>A customer email that goes out by itself, with the words it says until the owner writes her own.</summary>
/// <param name="Key">Also its key in <see cref="EmailSamples"/>.</param>
/// <param name="Body">The friendly line under the greeting. What the email promises isn't in it: that stays, whatever she writes.</param>
/// <param name="Ending">Under everything else.</param>
/// <param name="Parts">What fills itself in, such as "Order" for {{Order}}.</param>
public sealed record AutomaticEmail(string Key, string Headline, string? Body = null, string? Ending = null, params IReadOnlyList<string> Parts);

/// <summary>
/// The emails about an order or a request, whose words the owner can change on Notifications. Every fact in them (when,
/// where, prices, rules, money back) is written by <see cref="CustomerEmails"/> and can't be edited away.
/// </summary>
public static partial class AutomaticEmails
{
    public static readonly AutomaticEmail Confirmed = new("order-confirmed", "Order #{{Order}} is confirmed", "Thank you for your order!", Parts: "Order");
    public static readonly AutomaticEmail Reminder = new("reminder", "Your pickup is {{When}}", "Here's what you need for order #{{Order}}.", Parts: ["When", "Order"]);
    public static readonly AutomaticEmail PickupChanged = new(
        "pickup-changed", "Your pickup details have changed", "Here are the new ones.", "If this doesn't work for you, reply to this email and I'll help.", "Order");
    public static readonly AutomaticEmail Message = new(
        "message", "You have a message", "I wrote to you about: {{Topic}}", "Use the button to answer, so everything stays in one place.", "Topic");
    public static readonly AutomaticEmail RequestReceived = new("request-received", "Request received", "Thank you!");
    public static readonly AutomaticEmail RequestApproved = new(
        "custom-approved", "Your request is approved", "Great news — your {{Request}} has been approved!", "I start on your order once you've paid.", "Request");
    public static readonly AutomaticEmail RequestDeclined = new(
        "custom-declined", "About your request", "Thank you so much for reaching out!", "We'd love to bake for you on one of our upcoming scheduled pickup dates!");
    public static readonly AutomaticEmail Refunded = new("refund", "Your refund is on its way", Parts: "Order");
    public static readonly AutomaticEmail Cancelled = new("cancelled", "Your order is cancelled", Parts: "Order");
    public static readonly AutomaticEmail RefundRefused = new(
        "refund-refused", "Your refund didn't go through", "I know about it and will sort it out with you.", Parts: "Order");

    public static readonly IReadOnlyList<AutomaticEmail> All =
        [Confirmed, Reminder, PickupChanged, Message, RequestReceived, RequestApproved, RequestDeclined, Refunded, Cancelled, RefundRefused];

    public static AutomaticEmail? Find(string? key) => All.FirstOrDefault(e => e.Key == key);

    /// <summary>The first {{ }} in her words that this email can't fill in, or null.</summary>
    public static string? UnknownPart(AutomaticEmail email, string? words) => Part().Matches(words ?? string.Empty)
        .FirstOrDefault(m => !email.Parts.Contains(m.Groups[1].Value, StringComparer.OrdinalIgnoreCase))?.Value;

    /// <summary>Fills in the {{ }} parts, all at once, so one that turns up inside a customer's own words stays as they typed it.</summary>
    internal static string Fill(string words, IReadOnlyDictionary<string, string> parts) => Part().Replace(
        words, m => parts.FirstOrDefault(p => p.Key.Equals(m.Groups[1].Value, StringComparison.OrdinalIgnoreCase)).Value ?? m.Value);

    /// <summary>Saves her words. The usual ones stay the site's, so they can still be improved.</summary>
    public static async Task SaveAsync(StoreDbContext db, AutomaticEmail email, EmailWords words, CancellationToken cancellationToken = default)
    {
        static string? Own(string? text, string? usual) => text.TrimToNull() is { } own && own.ReplaceLineEndings("\n") != usual ? own : null;
        EmailWords? saved = await db.EmailWords.SingleOrDefaultAsync(w => w.EmailKey == email.Key, cancellationToken);
        if (saved is null)
        {
            db.EmailWords.Add(saved = new EmailWords { EmailKey = email.Key });
        }

        (saved.Headline, saved.Body, saved.Ending) = (Own(words.Headline, email.Headline), Own(words.Body, email.Body), Own(words.Ending, email.Ending));
        await db.SaveChangesAsync(cancellationToken);
    }

    [GeneratedRegex(@"\{\{\s*(\w+)\s*\}\}")]
    private static partial Regex Part();
}
