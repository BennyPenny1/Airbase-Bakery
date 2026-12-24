using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Services;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.UI.Pages.Owner;

public class IndexModel(
    StoreDbContext db,
    StoreCalendar calendar,
    PickupScheduleService schedule,
    Microsoft.AspNetCore.Identity.UserManager<Microsoft.AspNetCore.Identity.IdentityUser> users,
    Microsoft.Extensions.Options.IOptions<Core.Options.StripeOptions> stripe) : PageModel
{
    public bool StripeConfigured => stripe.Value.IsConfigured;
    public bool StripeTestMode => stripe.Value.IsTestMode;
    public bool TwoStepOff { get; private set; }
    public int OrdersToPrepare { get; private set; }
    public int NewRequests { get; private set; }
    public int UnreadMessages { get; private set; }
    public int VisibleBakes { get; private set; }
    public int TotalBakes { get; private set; }
    public int SubscriberCount { get; private set; }
    public int FailedNotifications { get; private set; }
    public bool HasProducts { get; private set; }
    public long Revenue30Days { get; private set; }
    public long AllTimeRevenue { get; private set; }
    public List<PickupDaySnapshot> UpcomingPickups { get; private set; } = [];

    public async Task OnGetAsync()
    {
        TwoStepOff = await users.GetUserAsync(User) is { TwoFactorEnabled: false };
        DateOnly today = calendar.Today;
        IQueryable<Order> active = db.Orders.Where(o =>
            o.PaymentStatus == PaymentStatuses.Paid && o.FulfillmentStatus != FulfillmentStatuses.Collected);
        OrdersToPrepare = await active.CountAsync();
        NewRequests = await db.CustomRequests.CountAsync(r => r.Status == CustomRequestStatuses.New || (r.Status == string.Empty && r.HandledAt == null));
        UnreadMessages = await db.ContactMessages.CountAsync(m => m.HandledAt == null);
        VisibleBakes = await db.Products.CountAsync(p => p.IsAvailable);
        TotalBakes = await db.Products.CountAsync();
        SubscriberCount = await db.PickupSubscribers.CountAsync(s => s.IsSubscribed);
        HasProducts = TotalBakes > 0;
        FailedNotifications = await db.Orders.CountAsync(o =>
            o.PaymentStatus == PaymentStatuses.Paid && o.NotificationSentAt == null && o.NotificationError != null);

        UpcomingPickups = (await schedule.GetUpcomingPickupDaysAsync(includeUnpublished: true)).Take(4).ToList();

        DateOnly firstDay = today.AddDays(-29);
        DateTimeOffset start = new(firstDay.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        DateTimeOffset end = new(today.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        var onlineLines = await db.OrderItems.AsNoTracking()
            .Where(i => i.Order.PaymentStatus == PaymentStatuses.Paid)
            .Select(i => new { i.Order.CreatedAt, i.Quantity, i.UnitPriceCents, i.LineTotalCents, })
            .ToListAsync();
        var manualAmounts = await db.ManualPayments.AsNoTracking()
            .Select(p => new { p.Date, p.AmountCents })
            .ToListAsync();

        Revenue30Days = onlineLines.Where(i => i.CreatedAt >= start && i.CreatedAt < end)
                            .Sum(i => i.LineTotalCents ?? (long)i.Quantity * i.UnitPriceCents) +
                        manualAmounts.Where(p => p.Date >= firstDay && p.Date <= today).Sum(p => p.AmountCents);
        AllTimeRevenue = onlineLines.Sum(i => i.LineTotalCents ?? (long)i.Quantity * i.UnitPriceCents) +
                         manualAmounts.Sum(p => p.AmountCents);
    }
}
