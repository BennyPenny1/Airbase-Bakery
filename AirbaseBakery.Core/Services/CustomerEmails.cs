using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using AirbaseBakery.Core.Email;
using AirbaseBakery.Core.Models;

namespace AirbaseBakery.Core.Services;

/// <summary>
/// Writes the emails customers get about their orders, offers and accounts. Nothing here reads the database or sends,
/// so the real emails and the owner's samples come from the same code.
/// </summary>
public static partial class CustomerEmails
{
    /// <param name="addedTo">The order this was added to, whose code picks up both.</param>
    public static EmailMessage OrderConfirmed(
        Order order,
        string to,
        string? customerName,
        string code,
        string? confirmationUrl,
        PickupPlace place,
        EmailLook look,
        string? earned = null,
        int? addedTo = null)
    {
        string? together = addedTo is { } earlier ? $"It's added to your order #{earlier}. The same confirmation code is for everything." : null;
        (string heading, string? body, string? ending) = look.Say(AutomaticEmails.Confirmed, OrderPart(order));
        string? free = order.TotalCents == 0 ? "It's free, so there was nothing to pay." : null;

        var text = new List<string>
        {
            OpeningText(customerName, body, free),
            $"Your Airbase Bakery order #{order.Id} is confirmed.",
            $"CONFIRMATION CODE: {code}\n(Save this email and show your confirmation code at pickup as proof of purchase.)",
            PickupText(order, place),
            PricedItems(order)
        };
        if (together is not null)
        {
            text.Insert(2, together);
        }

        if (order.GiftName is not null)
        {
            text.Add($"Free gift: {order.GiftName}");
        }

        if (order.DiscountCents > 0)
        {
            text.Add($"{order.PromoLabel}: -{Format.Money(order.DiscountCents)}");
        }

        text.Add($"Total paid: {Format.Money(order.TotalCents)}");
        string html = Opening(customerName, body, free) +
                      (together is null ? null : EmailLayout.Paragraph(together)) +
                      PickupBlock("Pickup", order, place) +
                      EmailLayout.Table(OrderRows(order), ("Total paid", Format.Money(order.TotalCents))) +
                      EmailLayout.Highlight("Confirmation code", code, "Save this email and show the code at pickup as proof of purchase.",
                          confirmationUrl.TrimToNull(), "Show my confirmation code", isCode: true);
        AddInstructions(text, place);
        if (place.CancelRule is { } cancelRule)
        {
            text.Add(cancelRule);
            html += EmailLayout.Paragraph(cancelRule);
        }

        if (earned is not null)
        {
            string points = $"You earned {earned} with this order. They're ready to use after your pickup.";
            text.Add(points);
            html += EmailLayout.Paragraph(points);
        }

        if (!string.IsNullOrWhiteSpace(confirmationUrl))
        {
            text.Add($"View your pickup confirmation pass (with QR code) anytime:\n{confirmationUrl}");
        }

        html += Ending(text, ending);
        return Message(to, $"Order #{order.Id} confirmed — code {code}", text, heading, html, look);
    }

    public static EmailMessage MessageForCustomer(Conversation conversation, string body, string url, EmailLook look)
    {
        (string heading, string? intro, string? ending) = look.Say(AutomaticEmails.Message, ("Topic", conversation.Topic));
        var text = new List<string> { OpeningText(conversation.Name, intro), body, $"Read and reply:\n{url}" };
        string html = Opening(conversation.Name, intro) +
                      EmailLayout.Quote(FromBakery, body) +
                      EmailLayout.Button(url, "Read and reply") +
                      Ending(text, ending);
        return Message(conversation.Email, $"New message from Airbase Bakery: {conversation.Topic}", text, heading, html, look);
    }

    /// <summary>What her words are headed with in every email.</summary>
    private const string FromBakery = "From Airbase Bakery";

    public static EmailMessage Refunded(Order order, long sentBack, string to, string? name, EmailLook look)
    {
        // Customers who cancelled know why.
        string? note = order.RefundedBy == StripeRefunds.ByCustomer ? null : order.RefundReason.TrimToNull();
        if (sentBack == 0)
        {
            (string gone, string? words, string? end) = look.Say(AutomaticEmails.AboutCancelling(order, sentBack), OrderPart(order));
            string why = order.TotalCents == 0 ? "It was free, so there is nothing to pay back." : "Your bank already gave you the money back.";
            string cancelled = $"Your Airbase Bakery order #{order.Id} for {Format.LongDate(order.PickupDate)} is cancelled. {why}";
            List<string> said = [OpeningText(name, words, cancelled)];
            if (note is not null)
            {
                said.Add($"Note: {note}");
            }

            return Message(to, $"Airbase Bakery order #{order.Id} is cancelled", said, gone,
                Opening(name, words, why) + DayBlock(order, $"Cancelled order #{order.Id}") + (note is null ? null : EmailLayout.Quote(FromBakery, note)) + Ending(said, end), look);
        }

        (string heading, string? body, string? ending) = look.Say(AutomaticEmails.Refunded, OrderPart(order));
        const string timing = "Funds typically appear back on your original payment method within 5–10 business days.";
        var text = new List<string>
        {
            OpeningText(name, body, $"Your Airbase Bakery order #{order.Id} for {Format.LongDate(order.PickupDate)} has been refunded."),
            $"Refund amount: {Format.Money(sentBack)}",
            timing
        };
        List<(string, string)> rows = OrderRows(order);
        if (sentBack != order.TotalCents)
        {
            rows.Add(("Total paid", Format.Money(order.TotalCents)));
        }

        string html = Opening(name, body, timing) +
                      DayBlock(order) +
                      EmailLayout.Table(rows, ("Refunded", Format.Money(sentBack)));
        if (note is not null)
        {
            text.Add($"Note: {note}");
            html += EmailLayout.Quote(FromBakery, note);
        }

        html += Ending(text, ending);
        return Message(to, $"Refund confirmation for Airbase Bakery order #{order.Id}", text, heading, html, look);
    }

    public static EmailMessage RefundRefused(Order order, string to, string? name, EmailLook look)
    {
        const string stands = "Nothing has been sent back to your card yet, so your order still stands for now.";
        (string heading, string? body, string? ending) = look.Say(AutomaticEmails.RefundRefused, OrderPart(order));
        var text = new List<string>
        {
            OpeningText(name, body, $"You cancelled your Airbase Bakery order #{order.Id} for {Format.LongDate(order.PickupDate)}, but your refund didn't go through. {stands}")
        };
        string html = Opening(name, body, $"You cancelled order #{order.Id}. {stands}") + DayBlock(order) + Ending(text, ending);
        return Message(to, $"Your refund for Airbase Bakery order #{order.Id} didn't go through", text, heading, html, look);
    }

    /// <summary>Leaves out the name that was typed: anyone can put any address in the form, and any words in the name.</summary>
    public static EmailMessage RequestReceived(string to, string url, EmailLook look)
    {
        const string next = "Nothing is booked or charged yet. I'll look at it and email you a price or a question.";
        (string heading, string? body, string? ending) = look.Say(AutomaticEmails.RequestReceived);
        var text = new List<string> { OpeningText(null, body, next), $"Add something or ask a question:\n{url}" };
        string html = Opening(null, body, next) +
                      EmailLayout.Button(url, "Add or ask something") +
                      Ending(text, ending);
        return Message(to, "I got your request", text, heading, html, look);
    }

    /// <summary>The request must have its order and items loaded.</summary>
    public static EmailMessage CustomOrderApproved(CustomRequest request, Order order, string quoteUrl, PickupPlace place, EmailLook look)
    {
        string kind = request.RequestType switch
        {
            CustomRequestTypes.CustomDate => "private pickup",
            CustomRequestTypes.CatalogRequest => "bake",
            _ => "custom bake"
        };
        bool invited = request.MadeByOwner; // they never asked, so it can't say their request is approved
        (string heading, string? body, string? ending) = invited
            ? (request.EmailHeadline ?? PrivatePickupInvite.Headline, request.EmailBody ?? PrivatePickupInvite.Message, request.EmailEnding ?? PrivatePickupInvite.Ending)
            : look.Say(AutomaticEmails.RequestApproved, ("Request", $"{kind} request"));
        var text = new List<string>
        {
            OpeningText(request.Name, body),
            PickupText(order, place),
            $"{PricedItems(order)}\nTotal: {Format.Money(order.TotalCents)}"
        };
        string html = Opening(request.Name, body) +
                      PickupBlock("Pickup", order, place) +
                      EmailLayout.Table(OrderRows(order), ("Total", Format.Money(order.TotalCents)));
        AddInstructions(text, place);
        if (!string.IsNullOrWhiteSpace(request.OwnerResponse))
        {
            text.Add($"Note from Airbase Bakery:\n{request.OwnerResponse}");
            html += EmailLayout.Quote(FromBakery, request.OwnerResponse);
        }

        string pay = EmailLayout.Button(quoteUrl, "Review & pay");
        if (request.PaymentCutoffDate is { } cutoff)
        {
            text.Add($"Payment cutoff date: {Format.LongDate(cutoff)}. {CustomRequest.IfNotPaid}");
            pay = EmailLayout.Highlight("Pay by", Format.LongDate(cutoff), CustomRequest.IfNotPaid, quoteUrl, "Review & pay");
        }

        text.Add($"Please review and pay (or decline) here:\n{quoteUrl}");
        html += pay + Ending(text, ending);
        return Message(
            request.Email,
            invited ? request.EmailSubject ?? PrivatePickupInvite.Subject : "Your Airbase Bakery request is approved — ready to pay!",
            text,
            heading,
            html,
            look);
    }

    public static EmailMessage CustomOrderDeclined(CustomRequest request, string? catalogUrl, EmailLook look)
    {
        const string sorry = "Unfortunately, I can't make this one.";
        (string heading, string? body, string? ending) = look.Say(AutomaticEmails.RequestDeclined);
        var text = new List<string> { OpeningText(request.Name, body, sorry) };
        string html = Opening(request.Name, body, sorry);
        if (!string.IsNullOrWhiteSpace(request.OwnerResponse))
        {
            text.Add($"Message from Airbase Bakery:\n{request.OwnerResponse}");
            html += EmailLayout.Quote(FromBakery, request.OwnerResponse);
        }

        if (catalogUrl is not null)
        {
            text.Add($"See the pickup dates:\n{catalogUrl}");
            html += EmailLayout.Button(catalogUrl, "See the pickup dates");
        }

        html += Ending(text, ending);
        return Message(request.Email, "Update on your Airbase Bakery request", text, heading, html, look);
    }

    /// <summary>The offer in a few words, for a notification.</summary>
    public static string PromoSummary(PromoCode promo, IReadOnlyCollection<Product> bakes) =>
        $"{promo.OfferFor(bakes)} with code {promo.Code}" + (promo.ExpiresOn is { } date ? $", until {Format.MonthDay(date)}." : ".") + (promo.MoreSteps.Count == 0 ? null : $" Spend {OfferRules.Dollars(promo.Steps.First().SpendCents)} or more.");

    /// <summary>What goes under a code: its steps, how often and until when.</summary>
    public static string PromoRules(PromoCode promo, IReadOnlyCollection<Product> bakes)
    {
        List<string> names = bakes.Where(b => promo.BakeIds.Contains(b.Id)).Select(b => b.Name).ToList();
        return string.Join(" ",
    [
        .. promo.MoreSteps.Count == 0 ? [] : promo.Steps.Select(s => s.InWords),
        .. promo.Kind == PromoKinds.BuyGet ? [$"The cheapest {(promo.FreeQuantity is > 1 ? "ones are" : "one is")} free{(promo.MaxFree is { } most ? $", up to {most} per order" : null)}."] : Array.Empty<string>(),
        .. promo.Kind != PromoKinds.Gift && names.Count > 3 ? [$"Works on {string.Join(", ", names)}."] : Array.Empty<string>(),
        .. promo is { Kind: PromoKinds.Gift, GiftProductId: not null } ? ["Add it to your cart to get it free."] : Array.Empty<string>(),
        .. promo.IsRestrictedToRecipients ? ["Sign in to use it."] : Array.Empty<string>(),
        .. promo.OncePerCustomer ? ["Once per customer."] : Array.Empty<string>(),
        promo.ExpiresOn is { } date ? $"Valid through {Format.FullDate(date)}." : "No expiration date."
    ]);
    }

    public const string UsualPromoHeading = "A special offer for you";

    /// <summary>The big heading of a promo's email, which is also the title on a phone.</summary>
    public static string PromoHeading(PromoCode promo, IReadOnlyCollection<Product> bakes, string name = "friend") =>
        FillPromo(promo.EmailHeadline ?? UsualPromoHeading, promo, bakes, name);

    /// <summary>Fills in {{Name}}, {{Code}}, {{Discount}} and {{Expiry}} in the owner's own words for a promo.</summary>
    public static string FillPromo(string template, PromoCode promo, IReadOnlyCollection<Product> bakes, string name = "friend") => template
        .Replace("{{Name}}", name, StringComparison.OrdinalIgnoreCase)
        .Replace("{{Code}}", promo.Code, StringComparison.OrdinalIgnoreCase)
        .Replace("{{Discount}}", promo.OfferFor(bakes), StringComparison.OrdinalIgnoreCase)
        .Replace("{{Expiry}}", promo.ExpiresOn is { } date ? Format.FullDate(date) : "no expiration date", StringComparison.OrdinalIgnoreCase);

    /// <summary>A code to use, and where. The same in a promo's email and in a season's.</summary>
    public static string PromoBlock(PromoCode promo, IReadOnlyCollection<Product> bakes, string url, string button) =>
        EmailLayout.Highlight($"Promo code · {promo.OfferFor(bakes)}", promo.Code, PromoRules(promo, bakes), url, button, isCode: true);

    public static EmailMessage Promo(
        PromoCode promo,
        IReadOnlyCollection<Product> bakes,
        PromoEmailRecipient recipient,
        string subject,
        string body,
        string origin,
        EmailLook look)
    {
        string name = string.IsNullOrWhiteSpace(recipient.Name) ? "friend" : FirstName(recipient.Name);
        string Fill(string template) => FillPromo(template, promo, bakes, name);

        string why = promo.IsRestrictedToRecipients ? "I picked you for this offer." : "You're receiving this email because you signed up for news and offers from Airbase Bakery.";
        const string replyToStop = "Don't want offers like this? Just reply and let me know.";
        string? unsubscribeUrl = string.IsNullOrWhiteSpace(recipient.UnsubscribeToken)
            ? null
            : $"{origin}/Unsubscribe?token={Uri.EscapeDataString(recipient.UnsubscribeToken)}";
        string shopUrl = $"{origin}/Catalog";
        string message = Fill(body);
        string? ending = promo.EmailEnding is { } own ? Fill(own) : null;
        string html = EmailLayout.Paragraph(message) +
                      PromoBlock(promo, bakes, shopUrl, "Shop the pickup lineup") +
                      (ending is null ? null : EmailLayout.Paragraph(ending));
        return new EmailMessage(
            recipient.Email,
            Fill(subject),
            $"{message}\n\nCode: {promo.Code}\n{PromoRules(promo, bakes)}\nShop: {shopUrl}\n\n{(ending is null ? null : $"{ending}\n\n")}{why}\n" +
            (unsubscribeUrl is null ? replyToStop : $"Unsubscribe: {unsubscribeUrl}"),
            EmailLayout.Render(
                look,
                PromoHeading(promo, bakes, name),
                html,
                EmailLayout.Encode(why) + "<br/>" + (unsubscribeUrl is null ? EmailLayout.Encode(replyToStop) : EmailLayout.Link(unsubscribeUrl, "Unsubscribe"))));
    }

    /// <summary>An account email, such as a password reset. <paramref name="bodyHtml"/> is finished HTML.</summary>
    public static EmailMessage Account(string to, string subject, string bodyHtml, EmailLook look) =>
        new(
            to,
            "Airbase Bakery: " + subject,
            WebUtility.HtmlDecode(HtmlTags().Replace(LineEnds().Replace(bodyHtml, "\n"), string.Empty)).Trim(),
            EmailLayout.Render(
                look,
                subject,
                bodyHtml,
                EmailLayout.Encode("If you didn't request this email, you can safely ignore it.")));

    public const string PasswordResetSubject = "Reset your password";

    public static string PasswordResetBody(string resetUrl) =>
        EmailLayout.Paragraph("Use the button below to reset your Airbase Bakery password:") +
        ButtonAndLink(resetUrl, "Reset password");

    public const string ConfirmEmailSubject = "Confirm your email";

    public static string ConfirmEmailBody(string confirmUrl) =>
        EmailLayout.Paragraph("Someone made an Airbase Bakery account with this email address. If it was you, use the button below within a day to confirm it's yours. If it wasn't you, ignore this.") +
        ButtonAndLink(confirmUrl, "Confirm my email");

    public const string EmailChangeSubject = "Confirm your new email";

    public static string EmailChangeBody(string confirmUrl) =>
        EmailLayout.Paragraph("Use the button below to start signing in to Airbase Bakery with this email address:") +
        ButtonAndLink(confirmUrl, "Use this email");

    public const string BackOnListSubject = "Want my news and offers?";

    public static string BackOnListBody(string confirmUrl) =>
        EmailLayout.Paragraph("Someone signed this address up for news and offers from Airbase Bakery. I'm asking first, so they're off until you say yes. If it wasn't you, ignore this and nothing changes.") +
        ButtonAndLink(confirmUrl, "Yes, email me again");

    /// <summary>These links are used once and matter, so there is a way in when a mail app breaks the button.</summary>
    private static string ButtonAndLink(string url, string label) =>
        EmailLayout.Button(url, label) +
        $"""<p style="margin:0 0 16px;font-size:13px;">Button not working? Paste this into your browser:<br/><span style="word-break:break-all;">{EmailLayout.Encode(url)}</span></p>""";

    private static EmailMessage Message(string to, string subject, IEnumerable<string> text, string heading, string bodyHtml, EmailLook look) =>
        new(to, subject, string.Join("\n\n", text), EmailLayout.Render(look, heading, bodyHtml));

    private static (string, string) OrderPart(Order order) => ("Order", order.Id.ToString(CultureInfo.InvariantCulture));

    /// <summary>How an email opens: the owner's line under the greeting, then what has to be said whatever she wrote.</summary>
    private static string[] Start(string? name, string? words, string? fact = null) =>
        words is null ? [Greet(name, fact ?? string.Empty)] : fact is null ? [Greet(name, words)] : [Greet(name, words), fact];

    private static string Opening(string? name, string? words, string? fact = null) =>
        string.Concat(Start(name, words, fact).Select(EmailLayout.Paragraph));

    private static string OpeningText(string? name, string? words, string? fact = null) => string.Join("\n\n", Start(name, words, fact));

    /// <summary>What she says at the bottom, which goes in both versions of an email.</summary>
    private static string? Ending(List<string> text, string? words)
    {
        if (words is null)
        {
            return null;
        }

        text.Add(words);
        return EmailLayout.Paragraph(words);
    }

    /// <summary>
    /// How every email to a customer starts: "Hi Jordan," and the line under it. Without a name, or when the owner's own
    /// words already say hello, it is only the line.
    /// </summary>
    private static string Greet(string? name, string line) =>
        string.IsNullOrWhiteSpace(name) || SaysHello().IsMatch(line) ? line : $"Hi {FirstName(name)},\n{line}";

    /// <summary>"Jordan" from "Jordan Park". "Mrs. Park" stays whole.</summary>
    private static string FirstName(string name)
    {
        string whole = name.Trim();
        string first = whole.Split((char[]?)null, 2)[0];
        return first.EndsWith('.') ? whole : first;
    }

    [GeneratedRegex(@"^\s*(hi|hello|hey|dear|good (morning|afternoon|evening))\b", RegexOptions.IgnoreCase)]
    private static partial Regex SaysHello();

    /// <summary>Tells someone who already paid that the hours, place or instructions for their day are different now.</summary>
    public static EmailMessage PickupChanged(Order order, string to, string? name, PickupPlace place, EmailLook look)
    {
        (string heading, string? body, string? ending) = look.Say(AutomaticEmails.PickupChanged, OrderPart(order));
        var text = new List<string>
        {
            OpeningText(name, "The pickup details for your order have changed.", body), $"Order #{order.Id}", PickupText(order, place)
        };
        AddInstructions(text, place);
        string html = Opening(name, body) + PickupBlock($"New pickup details for order #{order.Id}", order, place) + Ending(text, ending);
        return Message(to, $"New pickup details for {Format.LongDate(order.PickupDate)}", text, heading, html, look);
    }

    /// <summary>Where a customer changes when reminders come.</summary>
    public const string ReminderSettingsPath = "/Identity/Account/Manage/Notifications";

    /// <summary>The subject of a reminder, and its title on a phone.</summary>
    public static string ReminderTitle(Order order, int daysBefore) => $"Your pickup is {WhenIsIt(order, daysBefore)}";

    internal static string WhenIsIt(Order order, int daysBefore) => daysBefore switch
    {
        0 => "today",
        1 => "tomorrow",
        _ => $"on {Format.Weekday(order.PickupDate)}"
    };

    public static EmailMessage PickupReminder(Order order, string to, string? name, int daysBefore, string? orderUrl, string? settingsUrl, PickupPlace place, EmailLook look)
    {
        (string heading, string? body, string? ending) = look.Say(AutomaticEmails.Reminder, OrderPart(order), ("When", WhenIsIt(order, daysBefore)));
        var text = new List<string>
        {
            OpeningText(name, body),
            PickupText(order, place),
            "Items:\n" + string.Join("\n", order.Items.Where(x => !x.IsOfferChange).Select(x => $"- {x.Quantity} x {x.ProductName}"))
        };
        string html = Opening(name, body) +
                      PickupBlock("Pickup", order, place) +
                      EmailLayout.Table(order.Items.Where(x => !x.IsOfferChange).Select(x => (x.ProductName, $"× {x.Quantity}")));
        AddInstructions(text, place);
        if (orderUrl is not null)
        {
            text.Add($"Your confirmation code:\n{orderUrl}");
            html += EmailLayout.Button(orderUrl, "Show my confirmation code");
        }

        html += Ending(text, ending);
        if (settingsUrl is not null)
        {
            text.Add($"Change when I remind you: {settingsUrl}");
        }

        return new EmailMessage(to, ReminderTitle(order, daysBefore), string.Join("\n\n", text),
            EmailLayout.Render(look, heading, html, settingsUrl is null ? null : EmailLayout.Link(settingsUrl, "Change when I remind you")));
    }

    private static string When(Order order, PickupPlace place) =>
        string.Join("\n", new[] { Format.LongDate(order.PickupDate), place.Hours, place.Where }.Where(line => line is not null));

    private static string PickupText(Order order, PickupPlace place) =>
        $"Pickup: {When(order, place)}" + (PickupPlace.MapUrl(place.Where) is { } map ? $"\nOpen in Maps: {map}" : null);

    /// <summary>When, where and how, in one block.</summary>
    private static string PickupBlock(string label, Order order, PickupPlace place) =>
        EmailLayout.Pickup(label, Format.LongDate(order.PickupDate), place.Hours, place.Where, PickupPlace.MapUrl(place.Where), place.Instructions);

    /// <summary>In the plain text they come after the items. In the email itself they are part of the pickup block.</summary>
    private static void AddInstructions(List<string> text, PickupPlace place)
    {
        if (!string.IsNullOrWhiteSpace(place.Instructions))
        {
            text.Add($"Pickup instructions:\n{place.Instructions}");
        }
    }

    private static string PricedItems(Order order) =>
        "Items:\n" + string.Join("\n", order.Items.Select(x => $"- {(x.IsOfferChange ? x.ProductName : $"{x.Quantity} x {x.ProductName}")} — {Format.Money(x.GetLineTotalCents())}"));

    /// <summary>The day alone, for an order whose time and place no longer matter.</summary>
    private static string DayBlock(Order order, string? label = null) => EmailLayout.Pickup(label ?? $"Order #{order.Id}", Format.LongDate(order.PickupDate));

    /// <summary>Everything that adds up to an order's total, for <see cref="EmailLayout.Table"/>.</summary>
    internal static List<(string Label, string Value)> OrderRows(Order order)
    {
        List<(string, string)> rows = order.Items.Select(x => (x.Line, Format.Money(x.GetLineTotalCents()))).ToList();
        if (order.GiftName is not null)
        {
            rows.Add(($"Free gift: {order.GiftName}", "Free"));
        }

        if (order.DiscountCents > 0)
        {
            rows.Add((order.PromoLabel, $"-{Format.Money(order.DiscountCents)}"));
        }

        return rows;
    }

    [GeneratedRegex("</p>|<br ?/?>", RegexOptions.IgnoreCase)]
    private static partial Regex LineEnds();

    [GeneratedRegex("<[^>]+>")]
    private static partial Regex HtmlTags();
}
