using System.Text.RegularExpressions;
using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.Core.Services;

/// <summary>A customer email that goes out by itself and its phone notification, with the words they say until the owner writes her own.</summary>
/// <param name="Key">Also its key in <see cref="EmailSamples"/>.</param>
/// <param name="Body">The friendly line under the greeting. What the email promises isn't in it: that stays, whatever she writes.</param>
/// <param name="Ending">Under everything else.</param>
/// <param name="Parts">What fills itself in, such as "Order" for {{Order}}.</param>
public sealed record AutomaticEmail(string Key, string Headline, string? Body = null, string? Ending = null, params IReadOnlyList<string> Parts)
{
    /// <summary>
    /// The title on a phone. Null when it only goes out by email. A phone is for news: something changed that they didn't just
    /// do themselves, or they need to do something. A receipt for what they just did is only emailed.
    /// </summary>
    public string? PhoneTitle { get; init; }

    /// <summary>The text on a phone. Null when it isn't hers to change here.</summary>
    public string? PhoneText { get; init; }

    /// <summary>When it goes to phones too, if that isn't every time.</summary>
    public string? PhoneWhen { get; init; }

    /// <summary>What fills itself in on a phone.</summary>
    public IReadOnlyList<string> PhoneParts { get; init; } = [];
}

/// <summary>
/// The emails about an order or a request, whose words the owner can change on Notifications. Every fact in them (when,
/// where, prices, rules, money back) is written by <see cref="CustomerEmails"/> and can't be edited away. <see cref="CustomerNotices"/> writes what a phone shows.
/// </summary>
public static partial class AutomaticEmails
{
    public static readonly AutomaticEmail Confirmed = new("order-confirmed", "Order #{{Order}} is confirmed", "Thank you for your order!", Parts: "Order");
    public static readonly AutomaticEmail Reminder = new("reminder", "Your pickup is {{When}}", "Here's what you need for order #{{Order}}.", Parts: ["When", "Order"])
    {
        PhoneTitle = "Your pickup is {{When}}", PhoneText = "Order #{{Order}}. Tap to see where and when.", PhoneParts = ["When", "Order", "Pickup"]
    };
    public static readonly AutomaticEmail PickupChanged = new(
        "pickup-changed", "Your pickup details have changed", "Here are the new ones.", "If this doesn't work for you, reply to this email and I'll help.", "Order")
    {
        PhoneTitle = "Your pickup details changed", PhoneText = "{{Pickup}}. Tap to see the new details.", PhoneParts = ["Pickup"]
    };
    public static readonly AutomaticEmail Message = new(
        "message", "You have a message", "I wrote to you about: {{Topic}}", "Use the button to answer, so everything stays in one place.", "Topic")
    {
        PhoneTitle = "Message from Airbase Bakery", PhoneParts = ["Topic"]
    };
    public static readonly AutomaticEmail RequestReceived = new("request-received", "Request received", "Thank you!");
    public static readonly AutomaticEmail RequestApproved = new(
        "custom-approved", "Your request is approved", "Great news — your {{Request}} has been approved!", PrivatePickupInvite.Ending, "Request")
    {
        PhoneTitle = "Your request has a price", PhoneText = "Pickup {{Pickup}}. Tap to see it and pay.", PhoneParts = ["Pickup"]
    };
    public static readonly AutomaticEmail RequestDeclined = new(
        "custom-declined", "About your request", "Thank you so much for reaching out!", "I'd love to bake for you on one of my upcoming scheduled pickup dates!")
    {
        PhoneTitle = "About your request", PhoneText = "Sorry, I can't make this one. Your email says more."
    };
    private const string WhenSheCancels = "Only when you cancel the order, not when they do.";

    public static readonly AutomaticEmail Refunded = new("refund", "Your refund is on its way", Parts: "Order")
    {
        PhoneTitle = "Your order is cancelled", PhoneText = "Order #{{Order}} for {{Pickup}}. {{Amount}} is on its way back to you.", PhoneParts = ["Order", "Pickup", "Amount"],
        PhoneWhen = WhenSheCancels
    };
    public static readonly AutomaticEmail CancelledFree = new("cancelled-free", "Your order is cancelled", Parts: "Order")
    {
        PhoneTitle = "Your order is cancelled", PhoneText = "Order #{{Order}} was free, so there's nothing to pay back.", PhoneParts = ["Order"],
        PhoneWhen = WhenSheCancels
    };
    public static readonly AutomaticEmail CancelledByBank = new("cancelled", "Your order is cancelled", Parts: "Order")
    {
        PhoneTitle = "Your order is cancelled", PhoneText = "Your bank already gave you the money back for order #{{Order}}.", PhoneParts = ["Order"],
        PhoneWhen = WhenSheCancels
    };
    public static readonly AutomaticEmail RefundRefused = new(
        "refund-refused", "Your refund didn't go through", "I know about it and will sort it out with you.", Parts: "Order")
    {
        PhoneTitle = "Your refund didn't go through", PhoneText = "Order #{{Order}} still stands for now. Your email says more.", PhoneParts = ["Order"]
    };

    public static readonly IReadOnlyList<AutomaticEmail> All =
        [Confirmed, Reminder, PickupChanged, Message, RequestReceived, RequestApproved, RequestDeclined, Refunded, CancelledFree, CancelledByBank, RefundRefused];

    /// <summary>Which one goes out when an order is cancelled.</summary>
    /// <param name="sentBack">In cents. 0 when the order was free, or the bank already gave the money back.</param>
    public static AutomaticEmail AboutCancelling(Order order, long sentBack) =>
        sentBack != 0 ? Refunded : order.TotalCents == 0 ? CancelledFree : CancelledByBank;

    public static AutomaticEmail? Find(string? key) => All.FirstOrDefault(e => e.Key == key);

    /// <summary>The first {{ }} in her words that can't be filled in, or null.</summary>
    /// <param name="parts"><see cref="AutomaticEmail.Parts"/> or <see cref="AutomaticEmail.PhoneParts"/>.</param>
    public static string? UnknownPart(IReadOnlyList<string> parts, string? words) => Part().Matches(words ?? string.Empty)
        .FirstOrDefault(m => !parts.Contains(m.Groups[1].Value, StringComparer.OrdinalIgnoreCase))?.Value;

    /// <summary>Fills in the {{ }} parts, all at once, so one that turns up inside a customer's own words stays as they typed it.</summary>
    internal static string Fill(string words, IReadOnlyDictionary<string, string> parts) => Part().Replace(
        words, m => parts.FirstOrDefault(p => p.Key.Equals(m.Groups[1].Value, StringComparison.OrdinalIgnoreCase)).Value ?? m.Value);

    /// <summary>Saves her words. The usual ones stay the site's, so they can still be improved.</summary>
    public static async Task SaveAsync(StoreDbContext db, AutomaticEmail email, EmailWords words, CancellationToken cancellationToken = default)
    {
        static string? Own(string? text, string? usual) => text.TrimToNull() is { } own && own.ReplaceLineEndings("\n") != usual ? own : null;
        EmailWords? saved = await db.EmailWords.SingleOrDefaultAsync(w => w.EmailKey == email.Key, cancellationToken);
        bool isFirst = saved is null;
        if (saved is null)
        {
            db.EmailWords.Add(saved = new EmailWords { EmailKey = email.Key });
        }

        (saved.Headline, saved.Body, saved.Ending) = (Own(words.Headline, email.Headline), Own(words.Body, email.Body), Own(words.Ending, email.Ending));
        saved.PhoneTitle = email.PhoneTitle is null ? null : Own(words.PhoneTitle, email.PhoneTitle);
        saved.PhoneText = email.PhoneText is null ? null : Own(words.PhoneText, email.PhoneText);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException) when (isFirst && db.EmailWords.AsNoTracking().Any(w => w.EmailKey == email.Key))
        {
            db.Entry(saved).State = EntityState.Detached; // two clicks at once: the other one made the row
            await SaveAsync(db, email, words, cancellationToken);
        }
    }

    [GeneratedRegex(@"\{\{\s*(\w+)\s*\}\}")]
    private static partial Regex Part();
}
