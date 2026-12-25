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
            CustomerId = string.IsNullOrEmpty(order.CustomerId) ? null : order.CustomerId,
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
                Topic = "Custom request"
            }, cancellationToken);
    }

    /// <summary>Adds the customer's message and lets the owner know, once, until they answer.</summary>
    public async Task FromCustomerAsync(Conversation conversation, string body, string ownerUrl, CancellationToken cancellationToken = default)
    {
        bool alreadyWaiting = conversation.NeedsReply;
        conversation.NeedsReply = true;
        conversation.CustomerUnread = false;
        await SaveAsync(conversation, body, false, cancellationToken);
        if (!alreadyWaiting && !string.IsNullOrWhiteSpace(options.Value.Owner))
        {
            await SendAsync(
                CustomerEmails.MessageForOwner(conversation, body.Trim(), options.Value.Owner, ownerUrl, await brand.GetLookAsync(cancellationToken)),
                conversation, cancellationToken);
        }
    }

    /// <summary>Adds the bakery's message and emails it to the customer. False when the email couldn't be sent.</summary>
    public async Task<bool> FromBakeryAsync(Conversation conversation, string body, string customerUrl, CancellationToken cancellationToken = default)
    {
        conversation.NeedsReply = false;
        conversation.CustomerUnread = true;
        await SaveAsync(conversation, body, true, cancellationToken);
        return !string.IsNullOrWhiteSpace(conversation.Email) &&
               await SendAsync(
                   CustomerEmails.MessageForCustomer(conversation, body.Trim(), customerUrl, await brand.GetLookAsync(cancellationToken)),
                   conversation, cancellationToken);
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

    private async Task SaveAsync(Conversation conversation, string body, bool fromBakery, CancellationToken cancellationToken)
    {
        db.ConversationMessages.Add(new ConversationMessage
        {
            ConversationId = conversation.Id,
            FromBakery = fromBakery,
            Body = body.Trim(),
            SentAt = clock.GetUtcNow()
        });
        await db.SaveChangesAsync(cancellationToken);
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
