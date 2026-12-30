using AirbaseBakery.Core.Email;
using AirbaseBakery.Core.Models;

namespace AirbaseBakery.Core.Services;

/// <summary>Something the owner should know, as an email. Everything but the subject and one line is optional.</summary>
/// <param name="Message">What happened, in a line or two.</param>
/// <param name="Path">The page its button opens.</param>
public sealed record OwnerNews(string Subject, string Message, string Path, string Button)
{
    /// <summary>The owner's orders, showing only this one.</summary>
    public static string OrderPath(int orderId) => $"/Owner/Orders?tab=all&q={orderId}";

    /// <summary>The big heading, when the subject is too long for one.</summary>
    public string? Heading { get; init; }

    /// <summary>The pickup day it is about, and what to call it.</summary>
    public (string Label, DateOnly Date)? Day { get; init; }

    public IReadOnlyList<OwnerList> Lists { get; init; } = [];

    /// <summary>What the customer wrote.</summary>
    public (string From, string Words)? Quote { get; init; }

    /// <summary>What a phone shows, when the email leaves some of it to the rest of its blocks.</summary>
    public string? PhoneText { get; init; }

    /// <summary>The whole link, when whoever tells it already has it.</summary>
    public string? Url { get; init; }
}

/// <summary>Bakes with their counts or prices.</summary>
public sealed record OwnerList(string? Title, IReadOnlyList<(string Label, string Value)> Rows, (string Label, string Value)? Total = null);

/// <summary>Writes every email the owner gets, in the same look as the ones customers get.</summary>
public static class OwnerEmails
{
    public static EmailMessage Write(OwnerNews news, string to, string? url, EmailLook look)
    {
        var text = new List<string> { news.Message };
        string html = EmailLayout.Paragraph(news.Message);
        if (news.Day is var (label, date))
        {
            text.Add($"{label}: {Format.LongDate(date)}");
            html += EmailLayout.Pickup(label, Format.LongDate(date));
        }

        foreach (OwnerList list in news.Lists)
        {
            IEnumerable<string> lines = list.Rows.Select(r => $"- {r.Label.Replace('×', 'x')}: {r.Value.Replace("× ", string.Empty)}");
            text.Add((list.Title is null ? null : $"{list.Title}:\n") + string.Join("\n", lines) + (list.Total is var (name, sum) ? $"\n{name}: {sum}" : null));
            html += (list.Title is null ? null : EmailLayout.Subheading(list.Title)) + EmailLayout.Table(list.Rows, list.Total);
        }

        if (news.Quote is var (from, words))
        {
            text.Add($"{from}:\n{words}");
            html += EmailLayout.Quote(from, words);
        }

        if (url is not null)
        {
            text.Add($"{news.Button}:\n{url}");
            html += EmailLayout.Button(url, news.Button);
        }

        return new EmailMessage(to, news.Subject, string.Join("\n\n", text), EmailLayout.Render(look, news.Heading ?? news.Subject, html));
    }

    /// <param name="customer">Who paid, when that is known.</param>
    public static OwnerNews Paid(Order order, string? customer) => new(
        order.IsCustomOrder ? $"Request paid: order #{order.Id} — ready to bake!" : $"Paid pickup order #{order.Id}",
        customer is null ? "It's paid." : $"{customer} has paid.",
        OwnerNews.OrderPath(order.Id),
        "Open the order")
    {
        Heading = order.IsCustomOrder ? $"Request paid: order #{order.Id}" : $"New order #{order.Id}",
        Day = ("Pickup", order.PickupDate),
        Lists = [new OwnerList(null, CustomerEmails.OrderRows(order), ("Total", Format.Money(order.TotalCents)))],
        Quote = order.AllNotes is { } notes ? ("Customer notes", notes) : null
    };

    /// <param name="request">With its bakes loaded.</param>
    /// <param name="kind">What it is called, such as "bake request".</param>
    public static OwnerNews Asked(CustomRequest request, string kind)
    {
        (string note, string? customBakes) = RequestWords.Of(request);
        var rows = new List<(string, string)>();
        long total = 0;
        foreach (CustomRequestItem item in request.RequestedItems)
        {
            long cents = PickupDayItemSnapshot.OnMenu(item.Product).CalculateLineTotalCents(item.Quantity);
            total += cents;
            rows.Add(($"{item.Quantity} × {item.Product.Name}", Format.Money(cents)));
        }

        // Bakes that aren't on the menu have no price yet, so the total says it is without them.
        bool hasCustom = customBakes is not null || (request.RequestType == CustomRequestTypes.CustomBake && note.Length > 0);
        if (hasCustom && (rows.Count > 0 || customBakes is not null))
        {
            rows.Add((customBakes is null ? "Custom bake" : $"{customBakes} × custom bake", "No price yet"));
        }

        return new OwnerNews(
            $"New {kind} from {request.Name}",
            $"From {request.Name} ({request.Email})." + (request.ApproximateDate is null ? " Requested date: flexible." : null),
            "/Owner/CustomRequests",
            "Set a price or ask a question")
        {
            Heading = $"New {kind}",
            Day = request.ApproximateDate is { } wanted ? ("Requested date", wanted) : null,
            Lists = rows.Count == 0 ? [] : [new OwnerList(null, rows, total == 0 ? null : (hasCustom ? "Menu bakes only" : "Total at menu prices", Format.Money(total)))],
            Quote = string.IsNullOrWhiteSpace(note) ? null : (request.Name, note)
        };
    }

    public static OwnerNews MessageFrom(Conversation conversation, string body) => new(
        $"{conversation.Name} sent a message: {conversation.Topic}",
        $"{conversation.Name} ({conversation.Email}) wrote about: {conversation.Topic}",
        $"/Owner/Messages/{conversation.Id}",
        "Reply")
    {
        Heading = "A customer is waiting for you",
        Quote = (conversation.Name, body)
    };
}
