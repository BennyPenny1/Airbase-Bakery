using System.Security.Claims;
using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Security;
using AirbaseBakery.Core.Services;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.UI.Infrastructure;

/// <summary>
/// What is waiting on the person looking at the page. The menu, header and dashboard all read it from here, so
/// their numbers always agree.
/// </summary>
public sealed class Attention(StoreDbContext db, OrderProgress progress, IHttpContextAccessor http)
{
    public sealed record Counts(int Messages, int Requests, int FailedEmails, int Reviews)
    {
        public static readonly Counts None = new(0, 0, 0, 0);
        public int Total => Messages + Requests + FailedEmails + Reviews;
    }

    /// <summary>The newest message from the bakery that a customer hasn't opened.</summary>
    /// <param name="Id">The message's, so a newer one is shown even when this one was closed.</param>
    public sealed record Reply(int Id, string Token, string Topic, string Body);

    private Counts? cached;

    private ClaimsPrincipal? User => http.HttpContext?.User;

    private bool IsOwner => User?.IsInRole(Roles.Owner) == true;

    public async Task<Counts> GetAsync()
    {
        if (cached is not null)
        {
            return cached;
        }

        if (User?.FindFirstValue(ClaimTypes.NameIdentifier) is not { } userId)
        {
            return cached = Counts.None;
        }

        return cached = IsOwner
            ? new Counts(
                await db.Conversations.CountAsync(c => c.NeedsReply),
                await db.CustomRequests.CountAsync(r => r.Status == CustomRequestStatuses.New),
                (await progress.UntoldAsync()).Count,
                await db.Testimonials.CountAsync(t => !t.IsApproved))
            : new Counts(await db.Conversations.CountAsync(c => c.CustomerId == userId && c.CustomerUnread), 0, 0, 0);
    }

    public async Task<Reply?> UnreadReplyAsync() =>
        IsOwner || User?.FindFirstValue(ClaimTypes.NameIdentifier) is not { } userId
            ? null
            : await db.ConversationMessages
                .Where(m => m.FromBakery && m.Conversation.CustomerId == userId && m.Conversation.CustomerUnread)
                .OrderByDescending(m => m.Id)
                .Select(m => new Reply(m.Id, m.Conversation.Token, m.Conversation.Topic, m.Body))
                .FirstOrDefaultAsync();
}
