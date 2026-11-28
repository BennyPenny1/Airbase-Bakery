using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Services;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.UI.Pages.Owner;

public class IndexModel(StoreDbContext db, StoreCalendar calendar, Microsoft.Extensions.Options.IOptions<Core.Options.StripeOptions> stripe) : PageModel
{
    public bool StripeConfigured => stripe.Value.IsConfigured;
    public bool StripeTestMode => stripe.Value.IsTestMode;
    public int OrdersToPrepare { get; private set; }
    public int NewRequests { get; private set; }
    public int VisibleBakes { get; private set; }
    public int NoticeDays { get; private set; }
    public int FailedNotifications { get; private set; }
    public List<Order> UpcomingPickups { get; private set; } = [];
    public bool HasProducts { get; private set; }
    public bool HasSlides { get; private set; }

    public async Task OnGetAsync()
    {
        var today = calendar.Today;
        var active = db.Orders.Where(o => o.PaymentStatus == PaymentStatuses.Paid && o.FulfillmentStatus != FulfillmentStatuses.Collected);
        OrdersToPrepare = await active.CountAsync();
        UpcomingPickups = await active.AsNoTracking().Include(o => o.Items)
            .Where(o => o.PickupDate >= today && o.PickupDate <= today.AddDays(14))
            .OrderBy(o => o.PickupDate).ThenBy(o => o.Id).ToListAsync();
        NewRequests = await db.CustomRequests.CountAsync(r => r.HandledAt == null);
        VisibleBakes = await db.Products.CountAsync(p => p.IsAvailable);
        HasProducts = await db.Products.AnyAsync();
        HasSlides = await db.GalleryImages.AnyAsync();
        FailedNotifications = await db.Orders.CountAsync(o => o.PaymentStatus == PaymentStatuses.Paid && o.NotificationSentAt == null && o.NotificationError != null);
        NoticeDays = await calendar.GetNoticeDaysAsync();
    }
}
