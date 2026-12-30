using System.Security.Cryptography;
using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Email;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Options;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.Core.Services;

/// <summary>
/// Messages between customers and the bakery. Each order and custom request has one conversation, so nobody has to
/// explain which one they mean, and whoever is being waited on is always known.
/// </summary>
public sealed class Conversations(
    StoreDbContext db,
    OrderCustomers customers,
    IEmailDelivery email,
    IOptions<EmailOptions> options,
    EmailBrand brand,
    PhoneNotices phones,
    TimeProvider clock,
    ILogger<Conversations> logger)
{
    public async Task<Conversation> StartAsync(
        string name, string address, string topic, string? customerId, CancellationToken cancellationToken = default) =>
        await AddAsync(new Conversation { Name = name, Email = address, Topic = topic, CustomerId = customerId }, cancellationToken);

    /// <summary>The conversation about an order. Null when there is no such order.</summary>
    public async Task<Conversation?> AboutOrderAsync(int orderId, CancellationToken cancellationToken = default)
    {
        if (await db.Orders.AsNoTracking().FirstOrDefaultAsync(o => o.Id == orderId, cancellationToken) is not { } order)
        {
            return null;
        }

        // A custom order keeps the conversation that began with its request.
        if (order.CustomRequestId is { } requestId && await AboutRequestAsync(requestId, cancellationToken) is { } earlier)
        {
            return earlier;
        }

        if (await db.Conversations.FirstOrDefaultAsync(c => c.OrderId == orderId, cancellationToken) is { } existing)
        {
            return existing;
        }

        OrderCustomer customer = (await customers.FindAsync([order], cancellationToken))[order.Id];
        return await AddAsync(new Conversation
        {
            OrderId = order.Id,
            CustomerId = string.IsNullOrEmpty(order.CustomerId) || order.IsGuest ? null : order.CustomerId,
            Name = customer.Label,
            Email = customer.Email ?? string.Empty,
            Topic = $"Order #{order.Id}"
        }, cancellationToken);
    }

    /// <summary>The conversation about a custom request, before and after it becomes an order. Null when there is no such request.</summary>
    public async Task<Conversation?> AboutRequestAsync(int requestId, CancellationToken cancellationToken = default)
    {
        if (await db.Conversations.FirstOrDefaultAsync(c => c.CustomRequestId == requestId, cancellationToken) is { } existing)
        {
            return existing;
        }

        CustomRequest? request = await db.CustomRequests.AsNoTracking().FirstOrDefaultAsync(r => r.Id == requestId, cancellationToken);
        return request is null
            ? null
            : await AddAsync(new Conversation
            {
                CustomRequestId = request.Id,
                CustomerId = request.CustomerId,
                Name = request.Name,
                Email = request.Email,
                Topic = request.MadeByOwner ? "Private pickup" : "Request"
            }, cancellationToken);
    }

    /// <summary>The conversation about one person's bake request. Null when there is no such request.</summary>
    public async Task<Conversation?> AboutBakeRequestAsync(int nextOrderRequestId, CancellationToken cancellationToken = default)
    {
        if (await db.NextOrderRequests.AsNoTracking().FirstOrDefaultAsync(r => r.Id == nextOrderRequestId, cancellationToken) is not { } wish)
        {
            return null;
        }

        // A typed idea was also saved as a custom request at the same moment, so both lists open one conversation.
        int? requestId = await db.CustomRequests
            .Where(r => r.Email == wish.Email && r.CustomerId == wish.CustomerId && r.CreatedAt == wish.CreatedAt)
            .Select(r => (int?)r.Id)
            .FirstOrDefaultAsync(cancellationToken);
        if (requestId is { } id)
        {
            return await AboutRequestAsync(id, cancellationToken);
        }

        string topic = $"Bake request #{wish.Id}";
        string before = $"Request #{wish.Id} for next order"; // what it was called when older conversations started
        return await db.Conversations.FirstOrDefaultAsync(
                   c => (c.Topic == topic || c.Topic == before) && c.Email == wish.Email && c.CustomerId == wish.CustomerId, cancellationToken)
               ?? await StartAsync(wish.Name, wish.Email, topic, wish.CustomerId, cancellationToken);
    }

    /// <summary>Adds the customer's message and lets the owner know, once, until they answer.</summary>
    public async Task FromCustomerAsync(Conversation conversation, string body, string ownerUrl, CancellationToken cancellationToken = default)
    {
        (ConversationMessage message, bool isNew) = await SaveAsync(conversation, body, false, cancellationToken);
        if (!isNew)
        {
            return;
        }

        cancellationToken = CancellationToken.None; // it's saved, so she hears about it even if they leave the page now

        // Set in the database rather than on the loaded copy: the owner may have answered in the meantime, and only
        // the message that starts the wait sends an email.
        await db.Conversations.Where(c => c.Id == conversation.Id && c.CustomerUnread)
            .ExecuteUpdateAsync(c => c.SetProperty(x => x.CustomerUnread, false), cancellationToken);
        bool startsWaiting = await db.Conversations.Where(c => c.Id == conversation.Id && !c.NeedsReply)
            .ExecuteUpdateAsync(c => c.SetProperty(x => x.NeedsReply, true), cancellationToken) > 0;
        // Unless the email about the message that did failed.
        bool stillToTell = !startsWaiting && await db.ConversationMessages.Where(m => m.ConversationId == conversation.Id && !m.FromBakery && m.EmailFailed)
            .ExecuteUpdateAsync(m => m.SetProperty(x => x.EmailFailed, false), cancellationToken) > 0;
        if (!startsWaiting && !stillToTell)
        {
            return;
        }

        int waiting = await db.Conversations.CountAsync(c => c.NeedsReply, cancellationToken);
        bool isFull = waiting == OwnerNotices.MostWaiting + 1; // the one that says it's getting quiet
        const string full = "Lots of messages are waiting";
        string fullText = $"More than {OwnerNotices.MostWaiting} customers are waiting for a reply, so you won't hear about each new message until you catch up.";
        if (startsWaiting && (isFull || waiting <= OwnerNotices.MostWaiting))
        {
            await phones.ToOwnerAsync(OwnerNotices.Message, isFull
                ? new PhoneNotice(full, fullText, "/Owner/Messages")
                : new PhoneNotice($"Message from {conversation.Name}", body, $"/Owner/Messages/{conversation.Id}"));
        }

        if (string.IsNullOrWhiteSpace(options.Value.Owner) || !(await phones.ChoiceAsync(OwnerNotices.Message, cancellationToken)).Email)
        {
            return;
        }

        bool sent = true;
        if (isFull)
        {
            sent = await SendAsync(
                OwnerEmails.Write(new OwnerNews(full, fullText, "/Owner/Messages", "Read them"), options.Value.Owner, ownerUrl, await brand.GetLookAsync(cancellationToken)),
                conversation, cancellationToken);
        }
        else if (waiting <= OwnerNotices.MostWaiting)
        {
            sent = await SendAsync(
                OwnerEmails.Write(OwnerEmails.MessageFrom(conversation, body.Trim()), options.Value.Owner, ownerUrl, await brand.GetLookAsync(cancellationToken)),
                conversation, cancellationToken);
        }

        if (!sent)
        {
            await db.ConversationMessages.Where(m => m.Id == message.Id)
                .ExecuteUpdateAsync(m => m.SetProperty(x => x.EmailFailed, true), cancellationToken);
        }
    }

    /// <summary>Adds the bakery's message and emails it to the customer. False when the email couldn't be sent.</summary>
    public async Task<bool> FromBakeryAsync(Conversation conversation, string body, string customerUrl, CancellationToken cancellationToken = default)
    {
        (ConversationMessage message, bool isNew) = await SaveAsync(conversation, body, true, cancellationToken);
        if (!isNew && !message.EmailFailed)
        {
            return true;
        }

        cancellationToken = CancellationToken.None;

        await db.Conversations.Where(c => c.Id == conversation.Id)
            .ExecuteUpdateAsync(c => c.SetProperty(x => x.NeedsReply, false).SetProperty(x => x.CustomerUnread, true), cancellationToken);
        if (isNew)
        {
            await phones.ToCustomerAsync(
                conversation.CustomerId, new PhoneNotice("Message from Airbase Bakery", body, $"/Messages/{conversation.Token}"));
        }

        bool sent = !string.IsNullOrWhiteSpace(conversation.Email) &&
                    await SendAsync(
                        CustomerEmails.MessageForCustomer(conversation, body.Trim(), customerUrl, await brand.GetLookAsync(cancellationToken)),
                        conversation, cancellationToken);
        if (sent == message.EmailFailed)
        {
            await db.ConversationMessages.Where(m => m.Id == message.Id)
                .ExecuteUpdateAsync(m => m.SetProperty(x => x.EmailFailed, !sent), cancellationToken);
        }

        return sent;
    }

    private async Task<Conversation> AddAsync(Conversation conversation, CancellationToken cancellationToken)
    {
        conversation.Token = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(24));
        db.Conversations.Add(conversation);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return conversation;
        }
        catch (DbUpdateException)
        {
            // Two clicks at once: the other one already started it.
            db.Entry(conversation).State = EntityState.Detached;
            return await db.Conversations.FirstOrDefaultAsync(
                       c => (conversation.OrderId != null && c.OrderId == conversation.OrderId) ||
                            (conversation.CustomRequestId != null && c.CustomRequestId == conversation.CustomRequestId),
                       cancellationToken)
                   ?? throw new InvalidOperationException("The conversation could not be started.");
        }
    }

    /// <summary>Not new when this is the same message again, from a second click on Send.</summary>
    private async Task<(ConversationMessage Message, bool IsNew)> SaveAsync(Conversation conversation, string body, bool fromBakery, CancellationToken cancellationToken)
    {
        body = body.Trim();
        DateTimeOffset now = clock.GetUtcNow();
        ConversationMessage? last = await db.ConversationMessages.AsNoTracking()
            .Where(m => m.ConversationId == conversation.Id)
            .OrderByDescending(m => m.Id)
            .FirstOrDefaultAsync(cancellationToken);
        if (last is not null && last.FromBakery == fromBakery && last.Body == body && now - last.SentAt < TimeSpan.FromMinutes(1))
        {
            return (last, false);
        }

        var message = new ConversationMessage
        {
            ConversationId = conversation.Id,
            FromBakery = fromBakery,
            Body = body,
            SentAt = now
        };
        db.ConversationMessages.Add(message);
        await db.SaveChangesAsync(cancellationToken);
        return (message, true);
    }

    private async Task<bool> SendAsync(EmailMessage message, Conversation conversation, CancellationToken cancellationToken)
    {
        try
        {
            await email.SendAsync(message, cancellationToken);
            return true;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not email about conversation {ConversationId}", conversation.Id);
            return false;
        }
    }
}
