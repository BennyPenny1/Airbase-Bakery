using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Images;
using AirbaseBakery.Core.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.Core.Services;

/// <summary>What a customer's account holds about them: a copy to take away, and removing it for good.</summary>
public class AccountData(StoreDbContext db, UserManager<IdentityUser> users, StoreCalendar calendar, ImageUploads images)
{
    public sealed record OrderCopy(int Number, DateOnly PickupDate, string Payment, decimal Total, IReadOnlyList<string> Items);

    public sealed record Copy(string? Name, string? Email, string? Phone, bool PickupAlerts, IReadOnlyList<OrderCopy> Orders, IReadOnlyList<string> Messages);

    public async Task<Copy> CopyAsync(IdentityUser user, CancellationToken cancellationToken = default)
    {
        string? name = await db.CustomerProfiles.Where(p => p.UserId == user.Id).Select(p => p.FullName).FirstOrDefaultAsync(cancellationToken);
        bool alerts = await db.PickupSubscribers.AnyAsync(s => s.UserId == user.Id && s.IsSubscribed, cancellationToken);
        List<Order> orders = await db.Orders.AsNoTracking()
            .Include(o => o.Items)
            .Where(o => o.CustomerId == user.Id)
            .OrderBy(o => o.Id)
            .ToListAsync(cancellationToken);
        List<ConversationMessage> messages = await db.ConversationMessages.AsNoTracking()
            .Where(m => m.Conversation.CustomerId == user.Id)
            .OrderBy(m => m.Id)
            .ToListAsync(cancellationToken);
        return new Copy(
            name,
            user.Email,
            user.PhoneNumber,
            alerts,
            orders.Select(o => new OrderCopy(
                o.Id,
                o.PickupDate,
                o.PaymentStatus,
                o.TotalCents / 100m,
                o.Items.Select(i => $"{i.Quantity} × {i.ProductName}").ToList())).ToList(),
            messages.Select(m => $"{(m.FromBakery ? "Bakery" : "You")}, {m.SentAt:yyyy-MM-dd}: {m.Body}").ToList());
    }

    /// <summary>Paid orders the customer hasn't picked up yet, so they aren't surprised after deleting.</summary>
    public Task<int> UpcomingOrdersAsync(IdentityUser user, CancellationToken cancellationToken = default)
    {
        DateOnly today = calendar.Today;
        return db.Orders.CountAsync(
            o => o.CustomerId == user.Id && o.PaymentStatus == PaymentStatuses.Paid && o.PickupDate >= today,
            cancellationToken);
    }

    /// <summary>Removes the sign-in, name, messages, pickup alerts and requests that never became an order. Order records stay, because tax rules require them.</summary>
    public async Task<IdentityResult> DeleteAsync(IdentityUser user, CancellationToken cancellationToken = default)
    {
        db.CustomerProfiles.RemoveRange(await db.CustomerProfiles.Where(p => p.UserId == user.Id).ToListAsync(cancellationToken));
        db.PickupSubscribers.RemoveRange(await db.PickupSubscribers.Where(s => s.UserId == user.Id).ToListAsync(cancellationToken));
        db.Conversations.RemoveRange(await db.Conversations.Where(c => c.CustomerId == user.Id).ToListAsync(cancellationToken));
        db.NextOrderRequests.RemoveRange(await db.NextOrderRequests.Where(r => r.CustomerId == user.Id).ToListAsync(cancellationToken));
        List<CustomRequest> requests = await db.CustomRequests.Where(r => r.CustomerId == user.Id && r.OrderId == null).ToListAsync(cancellationToken);
        List<int> requestIds = requests.Select(r => r.Id).ToList();
        List<string> photos = await db.CustomRequestImages.Where(i => requestIds.Contains(i.CustomRequestId)).Select(i => i.ImagePath).ToListAsync(cancellationToken);
        db.CustomRequests.RemoveRange(requests);

        IdentityResult deleted = await users.DeleteAsync(user); // saves everything above in the same step
        if (deleted.Succeeded)
        {
            foreach (string photo in photos)
            {
                await images.DeleteAsync(photo, cancellationToken);
            }
        }

        return deleted;
    }

    /// <summary>Changes the address the customer signs in with, and sends their pickup alerts there too.</summary>
    public async Task<IdentityResult> ChangeEmailAsync(
        IdentityUser user, string email, string token, CancellationToken cancellationToken = default)
    {
        IdentityResult changed = await users.ChangeEmailAsync(user, email, token);
        if (!changed.Succeeded)
        {
            return changed;
        }

        changed = await users.SetUserNameAsync(user, email);
        await db.Conversations.Where(c => c.CustomerId == user.Id)
            .ExecuteUpdateAsync(c => c.SetProperty(x => x.Email, email), cancellationToken);
        string normalized = PickupBroadcastService.NormalizeEmail(email);
        if (!await db.PickupSubscribers.AnyAsync(s => s.Email == normalized, cancellationToken) &&
            await db.PickupSubscribers.FirstOrDefaultAsync(s => s.UserId == user.Id, cancellationToken) is { } alerts)
        {
            alerts.Email = normalized;
            await db.SaveChangesAsync(cancellationToken);
        }

        return changed;
    }
}
