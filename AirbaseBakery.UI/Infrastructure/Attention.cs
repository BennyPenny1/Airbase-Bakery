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
public sealed class Attention(StoreDbContext db, OrderProgress progress, StoreCalendar calendar, IHttpContextAccessor http)
{
    public sealed record Counts(int Messages, int Requests, int FailedEmails, int Reviews)
    {
        public static readonly Counts None = new(0, 0, 0, 0);
        public int Total => Messages + Requests + FailedEmails + Reviews;
    }

    /// <summary>The newest message from the bakery that a customer hasn't opened.</summary>
    /// <param name="Id">The message's, so a newer one is shown even when this one was closed.</param>
    public sealed record Reply(int Id, string Token, string Topic, string Body);

    /// <summary>A price the customer can pay and hasn't looked at yet.</summary>
    public sealed record Approval(string Token, string RequestType, DateOnly Pickup, DateOnly? PayBy)
    {
        public string Title => RequestType switch
        {
            CustomRequestTypes.CustomDate => "Your private pickup is approved",
            CustomRequestTypes.CatalogRequest => "Your bake request is approved",
            _ => "Your custom bake is approved"
        };
    }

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

    /// <summary>
    /// The approved request to pay first. Matched by account only: an email address isn't confirmed, so it doesn't prove who someone is.
    /// </summary>
    public async Task<Approval?> UnseenApprovalAsync()
    {
        if (IsOwner || User?.FindFirstValue(ClaimTypes.NameIdentifier) is not { } userId)
        {
            return null;
        }

        DateOnly today = calendar.Today;
        return await db.CustomRequests
            .Where(r => r.CustomerId == userId && r.Status == CustomRequestStatuses.Quoted &&
                        r.QuoteToken != null && (r.SeenQuoteToken == null || r.SeenQuoteToken != r.QuoteToken) &&
                        r.Order != null && r.Order.PaymentStatus == PaymentStatuses.Pending &&
                        (r.PaymentCutoffDate == null || r.PaymentCutoffDate >= today))
            .OrderBy(r => r.PaymentCutoffDate == null).ThenBy(r => r.PaymentCutoffDate).ThenBy(r => r.Id)
            .Select(r => new Approval(r.QuoteToken!, r.RequestType, r.Order!.PickupDate, r.PaymentCutoffDate))
            .FirstOrDefaultAsync();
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
