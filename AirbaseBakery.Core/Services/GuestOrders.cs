using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.Core.Services;

public static class GuestOrders
{
    /// <summary>
    /// Puts a guest's order in their account, with its messages and points. Only for someone who opened their own link and is
    /// signed in with the address it was sent to: the address alone isn't enough, because addresses aren't confirmed when an account is made.
    /// </summary>
    public static async Task JoinAsync(StoreDbContext db, Order order, CustomRequest? request, string account, DateTimeOffset now, CancellationToken cancellationToken)
    {
        bool joinsRequest = request is not null && string.IsNullOrWhiteSpace(request.CustomerId);
        if (!order.IsGuest && !joinsRequest)
        {
            return;
        }

        if (order.IsGuest)
        {
            order.CustomerId = account;
            order.GuestName = order.GuestEmail = null; // from now on the account says who they are
        }

        if (joinsRequest)
        {
            request!.CustomerId = account;
        }

        await db.SaveChangesAsync(cancellationToken);
        int? requestId = request?.Id;
        await db.Conversations.Where(c => c.CustomerId == null && (c.OrderId == order.Id || requestId != null && c.CustomRequestId == requestId))
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.CustomerId, account), cancellationToken);
        await Loyalty.SyncOrderAsync(db, order.Id, now, cancellationToken);
    }
}
