using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Images;
using AirbaseBakery.Core.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.Core.Services;

/// <summary>What a customer's account holds about them: a copy to take away, and removing it for good.</summary>
public class AccountData(StoreDbContext db, UserManager<IdentityUser> users, StoreCalendar calendar, ImageUploads images, CustomRequestExpiry quotes, CheckoutHolds holds, PickupBroadcastService broadcast, TimeProvider clock)
{
    public sealed record OrderCopy(int Number, DateOnly PickupDate, string Payment, decimal Total, IReadOnlyList<string> Items, string? Notes);

    public sealed record Copy(string? Name, string? Email, string? Phone, bool PickupAlerts, bool NewsOnPhones, string PickupReminders, string RemindersBy, IReadOnlyList<string> Notifications, IReadOnlyList<OrderCopy> Orders, IReadOnlyList<string> Requests, IReadOnlyList<string> Messages, IReadOnlyList<string> Reviews, IReadOnlyList<string> UnusedRewards, IReadOnlyList<string> RewardPoints);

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
        List<string> requests =
        [
            .. (await db.CustomRequests.AsNoTracking().Where(r => r.CustomerId == user.Id).OrderBy(r => r.Id).ToListAsync(cancellationToken))
                .Select(r => $"{r.CreatedAt:yyyy-MM-dd}: {r.Description}"),
            .. (await db.NextOrderRequests.AsNoTracking().Include(r => r.Items).ThenInclude(i => i.Product)
                    .Where(r => r.CustomerId == user.Id).OrderBy(r => r.Id).ToListAsync(cancellationToken))
                .Select(r => $"{r.CreatedAt:yyyy-MM-dd}: {string.Join(", ", r.Items.Select(i => $"{i.Quantity} × {i.Product.Name}"))}")
        ];
        PickupReminderChoice choice = await db.PickupReminderChoices.AsNoTracking().FirstOrDefaultAsync(c => c.UserId == user.Id, cancellationToken) ?? new PickupReminderChoice();
        return new Copy(
            name,
            user.Email,
            user.PhoneNumber,
            alerts,
            choice.NewsByPhone,
            PickupReminders.Describe(choice) ?? "off",
            (choice.ByEmail, choice.ByPhone) switch { (true, true) => "email and phone", (true, _) => "email", (_, true) => "phone", _ => "off" },
            (await db.PushDevices.AsNoTracking().Where(d => d.UserId == user.Id).OrderBy(d => d.Id).ToListAsync(cancellationToken))
                .Select(d => $"{d.Name}, since {d.CreatedAt:yyyy-MM-dd}").ToList(),
            orders.Select(o => new OrderCopy(
                o.Id,
                o.PickupDate,
                o.PaymentStatus,
                o.TotalCents / 100m,
                o.Items.Select(i => $"{i.Quantity} × {i.ProductName}").ToList(),
                o.AllNotes)).ToList(),
            requests,
            messages.Select(m => $"{(m.FromBakery ? "Bakery" : "You")}, {m.SentAt:yyyy-MM-dd}: {m.Body}").ToList(),
            (await ReviewsBy(user.Id).AsNoTracking().OrderBy(t => t.Id).ToListAsync(cancellationToken))
                .Select(t => $"Order {t.OrderId}, {(t.IsApproved ? "on the site" : "not on the site")}: {t.Quote} ({t.Attribution ?? "no name"})").ToList(),
            (await db.PromoCodes.AsNoTracking().Where(p => p.RewardId != null && p.TimesUsed == 0 && p.Recipients.Any(r => r.UserId == user.Id)).OrderBy(p => p.Id).ToListAsync(cancellationToken))
                .Select(p => $"{p.CreatedAt:yyyy-MM-dd}: {p.DisplayName}, not used").ToList(),
            (await db.LoyaltyEntries.AsNoTracking().Where(e => e.UserId == user.Id && e.Points != 0).OrderBy(e => e.Id).ToListAsync(cancellationToken))
                .Select(e => $"{e.At:yyyy-MM-dd}: {e.Points:+0;-0} {e.Note}").ToList());
    }

    private IQueryable<Testimonial> ReviewsBy(string userId) =>
        db.Testimonials.Where(t => db.Orders.Any(o => o.Id == t.OrderId && o.CustomerId == userId));

    /// <summary>Paid orders the customer hasn't picked up yet, so they aren't surprised after deleting.</summary>
    public async Task<int> UpcomingOrdersAsync(IdentityUser user, CancellationToken cancellationToken = default)
    {
        DateOnly today = calendar.Today;
        return (await Handover.DatesAsync(
            db.Orders.ToHandOver().Where(o => o.CustomerId == user.Id && o.PickupDate >= today),
            cancellationToken)).Count;
    }

    public const string StillPaying = "StillPaying";

    /// <summary>Removes the sign-in, name, messages, reviews, pickup alerts and requests that never became an order. Order records stay, because tax rules require them.</summary>
    public async Task<IdentityResult> DeleteAsync(IdentityUser user, CancellationToken cancellationToken = default)
    {
        // Nothing may still be payable afterwards, because there would be nobody left to email about it.
        await holds.ReleaseForCustomerAsync(user.Id, cancellationToken);
        // A price they haven't paid goes too, so the link in their email can't be paid afterwards.
        foreach (CustomRequest quoted in await db.CustomRequests.AsNoTracking().Include(r => r.Order)
                     .Where(r => r.CustomerId == user.Id && r.Status == CustomRequestStatuses.Quoted).ToListAsync(cancellationToken))
        {
            await quotes.CancelUnpaidAsync(quoted, CustomRequestStatuses.Expired, cancellationToken);
        }

        if (await db.Orders.AnyAsync(
                o => o.PaymentStatus == PaymentStatuses.Pending &&
                     (o.CustomerId == user.Id || db.CustomRequests.Any(r => r.OrderId == o.Id && r.CustomerId == user.Id)),
                cancellationToken))
        {
            return IdentityResult.Failed(new IdentityError { Code = StillPaying, Description = "A payment is still going through. Try again in a few minutes." });
        }

        string email = PickupBroadcastService.NormalizeEmail(user.Email ?? string.Empty);
        db.LoyaltyEntries.RemoveRange(await db.LoyaltyEntries.Where(e => e.UserId == user.Id).ToListAsync(cancellationToken));
        db.PromoCodes.RemoveRange(await db.PromoCodes.Where(p => p.RewardId != null && p.Recipients.Any(r => r.UserId == user.Id)).ToListAsync(cancellationToken));
        db.PromoCodeRecipients.RemoveRange(await db.PromoCodeRecipients.Where(p => p.UserId == user.Id || p.Email.ToLower() == email).ToListAsync(cancellationToken));
        db.Set<PromoEmailDelivery>().RemoveRange(await db.Set<PromoEmailDelivery>().Where(d => d.Email.ToLower() == email).ToListAsync(cancellationToken));
        db.Set<EmailCampaignDelivery>().RemoveRange(await db.Set<EmailCampaignDelivery>().Where(d => d.Email.ToLower() == email).ToListAsync(cancellationToken));
        db.Testimonials.RemoveRange(await ReviewsBy(user.Id).ToListAsync(cancellationToken));
        db.CustomerProfiles.RemoveRange(await db.CustomerProfiles.Where(p => p.UserId == user.Id).ToListAsync(cancellationToken));
        db.PickupSubscribers.RemoveRange(await db.PickupSubscribers.Where(s => s.UserId == user.Id || (user.EmailConfirmed && s.Email == email)).ToListAsync(cancellationToken));
        db.Conversations.RemoveRange(await db.Conversations.Where(c => c.CustomerId == user.Id).ToListAsync(cancellationToken));
        db.NextOrderRequests.RemoveRange(await db.NextOrderRequests.Where(r => r.CustomerId == user.Id).ToListAsync(cancellationToken));
        List<string> photos = await RemoveRequestsAsync(
            await NeverPaid().Where(r => r.CustomerId == user.Id).ToListAsync(cancellationToken), cancellationToken);

        IdentityResult deleted = await users.DeleteAsync(user); // saves everything above in the same step
        if (deleted.Succeeded)
        {
            await DeletePhotosAsync(photos, cancellationToken);
            // The private link to an order from before they had an account.
            await db.Orders.Where(o => o.CustomerId == user.Id && o.GuestKey != null)
                .ExecuteUpdateAsync(s => s.SetProperty(o => o.GuestKey, (string?)null), cancellationToken);
            // And the one to a custom order they paid for.
            await db.CustomRequests.Where(r => r.CustomerId == user.Id && r.QuoteToken != null)
                .ExecuteUpdateAsync(s => s.SetProperty(r => r.QuoteToken, (string?)null), cancellationToken);
        }

        return deleted;
    }

    /// <summary>The privacy page promises that requests which never became an order are gone after a year.</summary>
    public async Task RemoveOldRequestsAsync(CancellationToken cancellationToken = default)
    {
        DateTimeOffset oldest = clock.GetUtcNow().AddMonths(-12);
        var unordered = await NeverPaid().AsNoTracking().Select(r => new { r.Id, r.CreatedAt }).ToListAsync(cancellationToken);
        List<int> old = unordered.Where(r => r.CreatedAt < oldest).Select(r => r.Id).ToList(); // compared here: SQLite can't compare these times
        var bakeRequests = await db.NextOrderRequests.AsNoTracking().Select(r => new { r.Id, r.CreatedAt }).ToListAsync(cancellationToken);
        List<int> oldBakeRequests = bakeRequests.Where(r => r.CreatedAt < oldest).Select(r => r.Id).ToList();
        if (old.Count + oldBakeRequests.Count == 0)
        {
            return;
        }

        List<string> photos = await RemoveRequestsAsync(await db.CustomRequests.Where(r => old.Contains(r.Id)).ToListAsync(cancellationToken), cancellationToken);
        db.NextOrderRequests.RemoveRange(await db.NextOrderRequests.Where(r => oldBakeRequests.Contains(r.Id)).ToListAsync(cancellationToken));
        await db.SaveChangesAsync(cancellationToken);
        await DeletePhotosAsync(photos, cancellationToken);
    }

    private IQueryable<CustomRequest> NeverPaid() =>
        db.CustomRequests.Where(r => r.OrderId == null || r.Order!.PaymentStatus == PaymentStatuses.Expired);

    /// <returns>The photos to delete once the change is saved.</returns>
    private async Task<List<string>> RemoveRequestsAsync(List<CustomRequest> requests, CancellationToken cancellationToken)
    {
        List<int> ids = requests.Select(r => r.Id).ToList();
        db.CustomRequests.RemoveRange(requests);
        db.Conversations.RemoveRange(await db.Conversations
            .Where(c => c.OrderId == null && c.CustomRequestId != null && ids.Contains(c.CustomRequestId.Value)).ToListAsync(cancellationToken));
        // The prices they never paid keep only what they were for.
        await db.Orders.Where(o => o.CustomRequestId != null && ids.Contains(o.CustomRequestId.Value) && o.PaymentStatus == PaymentStatuses.Expired)
            .ExecuteUpdateAsync(s => s.SetProperty(o => o.CustomerId, "removed").SetProperty(o => o.CustomerNotes, (string?)null), cancellationToken);
        return await db.CustomRequestImages.Where(i => ids.Contains(i.CustomRequestId)).Select(i => i.ImagePath).ToListAsync(cancellationToken);
    }

    private async Task DeletePhotosAsync(List<string> photos, CancellationToken cancellationToken)
    {
        foreach (string photo in photos)
        {
            await images.DeleteAsync(photo, cancellationToken);
        }
    }

    /// <summary>They pressed the button behind the link sent to their address, so it is theirs.</summary>
    public async Task<IdentityResult> ConfirmEmailAsync(IdentityUser user, string token, CancellationToken cancellationToken = default)
    {
        IdentityResult confirmed = await users.ConfirmEmailAsync(user, token);
        if (confirmed.Succeeded)
        {
            await ApplyNewsChoiceAsync(user, cancellationToken);
        }

        return confirmed;
    }

    /// <summary>They used another link that only went to their address, such as the one for a new password.</summary>
    public async Task EmailProvenAsync(IdentityUser user, CancellationToken cancellationToken = default)
    {
        if (!user.EmailConfirmed)
        {
            user.EmailConfirmed = true;
            await users.UpdateAsync(user);
            await ApplyNewsChoiceAsync(user, cancellationToken);
        }
    }

    private async Task ApplyNewsChoiceAsync(IdentityUser user, CancellationToken cancellationToken)
    {
        if (await db.PickupReminderChoices.Where(c => c.UserId == user.Id).Select(c => c.NewsOnceConfirmed).FirstOrDefaultAsync(cancellationToken) is { } wanted)
        {
            await broadcast.SetUserSubscriptionAsync(user, wanted, cancellationToken);
        }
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
        await db.CustomRequests.Where(r => r.CustomerId == user.Id)
            .ExecuteUpdateAsync(r => r.SetProperty(x => x.Email, email), cancellationToken);
        await db.NextOrderRequests.Where(r => r.CustomerId == user.Id)
            .ExecuteUpdateAsync(r => r.SetProperty(x => x.Email, email), cancellationToken);
        await db.PromoCodeRecipients.Where(r => r.UserId == user.Id)
            .ExecuteUpdateAsync(r => r.SetProperty(x => x.Email, email), cancellationToken);
        string normalized = PickupBroadcastService.NormalizeEmail(email);
        PickupSubscriber? old = await db.PickupSubscribers.FirstOrDefaultAsync(s => s.UserId == user.Id && s.Email != normalized, cancellationToken);
        PickupSubscriber? already = await db.PickupSubscribers.FirstOrDefaultAsync(s => s.Email == normalized, cancellationToken);
        if (already is not null)
        {
            // They signed this address up before. One of the two goes, or the old address would keep getting everything.
            already.UserId = user.Id;
            if (old is not null)
            {
                db.PickupSubscribers.Remove(old);
            }
        }
        else if (old is not null)
        {
            old.Email = normalized;
        }

        await db.SaveChangesAsync(cancellationToken);
        await ApplyNewsChoiceAsync(user, cancellationToken); // the link proved the new address is theirs

        return changed;
    }
}
