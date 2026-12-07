using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Services;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.UI.Pages.Owner;

public class IndexModel(
    StoreDbContext db,
    StoreCalendar calendar,
    Microsoft.Extensions.Options.IOptions<Core.Options.StripeOptions> stripe) : PageModel
{
    public bool StripeConfigured => stripe.Value.IsConfigured;
    public bool StripeTestMode => stripe.Value.IsTestMode;
    public int OrdersToPrepare { get; private set; }
    public int NewRequests { get; private set; }
    public int VisibleBakes { get; private set; }
    public int NoticeDays { get; private set; }
    public int FailedNotifications { get; private set; }
    public bool HasProducts { get; private set; }
    public bool HasSlides { get; private set; }
    public long Revenue30Days { get; private set; }

    public async Task OnGetAsync()
    {
        DateOnly today = calendar.Today;
        IQueryable<Order> active = db.Orders.Where(o =>
            o.PaymentStatus == PaymentStatuses.Paid && o.FulfillmentStatus != FulfillmentStatuses.Collected);
        OrdersToPrepare = await active.CountAsync();
        NewRequests = await db.CustomRequests.CountAsync(r => r.HandledAt == null);
        VisibleBakes = await db.Products.CountAsync(p => p.IsAvailable);
        HasProducts = await db.Products.AnyAsync();
        HasSlides = await db.GalleryImages.AnyAsync();
        FailedNotifications = await db.Orders.CountAsync(o =>
            o.PaymentStatus == PaymentStatuses.Paid && o.NotificationSentAt == null && o.NotificationError != null);
        NoticeDays = await calendar.GetNoticeDaysAsync();
        DateOnly firstDay = today.AddDays(-29);
        DateTimeOffset start = new(firstDay.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        DateTimeOffset end = new(today.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        var onlineLines = await db.OrderItems.AsNoTracking()
            .Where(i => i.Order.PaymentStatus == PaymentStatuses.Paid)
            .Select(i => new { i.Order.CreatedAt, i.Quantity, i.UnitPriceCents, })
            .ToListAsync();
        List<long> manualAmounts = await db.ManualPayments.AsNoTracking()
            .Where(p => p.Date >= firstDay && p.Date <= today)
            .Select(p => p.AmountCents)
            .ToListAsync();
        Revenue30Days = onlineLines.Where(i => i.CreatedAt >= start && i.CreatedAt < end)
                            .Sum(i => (long)i.Quantity * i.UnitPriceCents) +
                        manualAmounts.Sum();
    }
}