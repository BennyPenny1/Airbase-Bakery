using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Options;
using AirbaseBakery.Core.Services;
using AirbaseBakery.UI.Infrastructure;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AirbaseBakery.UI.Pages.Owner;

public class IndexModel(
    StoreDbContext db,
    StoreCalendar calendar,
    PickupScheduleService schedule,
    UserManager<IdentityUser> users,
    Attention attention,
    IOptions<StripeOptions> stripe) : PageModel
{
    /// <summary>Something to do once before the shop is ready.</summary>
    public sealed record SetupStep(bool Done, string Title, string Why, string Url);

    /// <summary>Something waiting on the owner, with the button that deals with it.</summary>
    public sealed record NeedsYou(int Count, string One, string Many, string Action, string Url);

    /// <summary>The nearest pickup date and what has been ordered for it so far.</summary>
    public sealed record NextBakeSummary(
        PickupDaySnapshot Day,
        int DaysAway,
        string ToBake,
        IReadOnlyList<(string Name, int Rolls)> Flavors,
        int OrderCount,
        int CollectedCount,
        int NoteCount)
    {
        public string When => DaysAway switch { 0 => "Today", 1 => "Tomorrow", _ => $"In {DaysAway} days" };
    }

    public bool StripeTestMode => stripe.Value.IsConfigured && stripe.Value.IsTestMode;
    public int OrdersToPrepare { get; private set; }
    public int SubscriberCount { get; private set; }
    public IReadOnlyList<NeedsYou> Waiting { get; private set; } = [];
    public long Revenue30Days { get; private set; }
    public List<PickupDaySnapshot> UpcomingPickups { get; private set; } = [];
    public NextBakeSummary? NextBake { get; private set; }
    public IReadOnlyList<SetupStep> Setup { get; private set; } = [];

    public PickupDateStatus Status { get; private set; } = null!;

    public async Task OnGetAsync()
    {
        Status = await PickupDateStatus.LoadAsync(calendar);
        OrdersToPrepare = (await Handover.DatesAsync(db.Orders.Where(o =>
            o.PaymentStatus == PaymentStatuses.Paid && FulfillmentStatuses.Open.Contains(o.FulfillmentStatus)))).Count;
        SubscriberCount = await db.PickupSubscribers.CountAsync(s => s.IsSubscribed);
        Waiting = await GetWaitingAsync();
        Revenue30Days = await GetRecentSalesAsync();
        UpcomingPickups = (await schedule.GetUpcomingPickupDaysAsync(includeUnpublished: true)).Take(4).ToList();
        NextBake = await GetNextBakeAsync();
        Setup = await GetSetupAsync();
    }

    private async Task<IReadOnlyList<NeedsYou>> GetWaitingAsync()
    {
        Attention.Counts counts = await attention.GetAsync();
        DateOnly today = calendar.Today;
        int overdue = (await Handover.DatesAsync(db.Orders.Where(o =>
            o.PaymentStatus == PaymentStatuses.Paid && FulfillmentStatuses.Open.Contains(o.FulfillmentStatus) && o.PickupDate < today))).Count;
        DateOnly tomorrow = today.AddDays(1);
        List<DateOnly> soon = await Handover.DatesAsync(db.Orders
            .Where(o => o.PaymentStatus == PaymentStatuses.Paid && FulfillmentStatuses.Open.Contains(o.FulfillmentStatus) &&
                        (o.PickupDate == today || o.PickupDate == tomorrow)));
        int ideas = await db.NextOrderRequests.CountAsync(r => r.ArchivedAt == null);
        NeedsYou[] all =
        [
            On(today, "order to hand over today", "orders to hand over today"),
            On(tomorrow, "order to make for tomorrow", "orders to make for tomorrow"),
            new(counts.Messages, "customer is waiting for a reply", "customers are waiting for a reply", "Reply", "/Owner/Messages"),
            new(counts.Requests, "request needs a price", "requests need a price", "Set a price", "/Owner/CustomRequests"),
            new(counts.FailedEmails, "customer didn't get their order email", "customers didn't get their order email", "Send it", "/Owner/Orders?tab=email"),
            new(counts.Reviews, "review is waiting for you to approve it", "reviews are waiting for you to approve them", "Read it", "/Owner/SiteContent#testimonials"),
            new(overdue, "order from a past day isn't marked picked up", "orders from past days aren't marked picked up", "Check", "/Owner/Orders?tab=late"),
            new(ideas, "person asked for flavors", "people asked for flavors", "See what they want", "/Owner/CustomRequests?tab=tally")
        ];
        return all.Where(n => n.Count > 0).ToList();

        NeedsYou On(DateOnly day, string one, string many) =>
            new(soon.Count(d => d == day), one, many, "See orders", $"/Owner/Orders?pickupDate={Format.Iso(day)}");
    }

    /// <summary>What customers actually paid, after discounts, so it agrees with Financials.</summary>
    private async Task<long> GetRecentSalesAsync()
    {
        DateOnly firstDay = calendar.Today.AddDays(-29);
        DateTimeOffset start = calendar.StartOf(firstDay);
        // SQLite can't compare these times itself, so the recent orders are picked out here before their items are read.
        var recentIds = (await db.Orders
                .Where(o => o.PaymentStatus == PaymentStatuses.Paid)
                .Select(o => new { o.Id, o.CreatedAt, o.PaidAt })
                .ToListAsync())
            .Where(o => (o.PaidAt ?? o.CreatedAt) >= start)
            .Select(o => o.Id)
            .ToList();
        List<Order> paid = await db.Orders.AsNoTracking()
            .Include(o => o.Items)
            .Where(o => recentIds.Contains(o.Id))
            .ToListAsync();
        long recorded = await db.ManualPayments
            .Where(p => p.Date >= firstDay && p.Date <= calendar.Today)
            .SumAsync(p => (long)p.AmountCents);
        return paid.Sum(o => o.KeptCents) + recorded;
    }

    private async Task<NextBakeSummary?> GetNextBakeAsync()
    {
        PickupDaySnapshot? day = UpcomingPickups.FirstOrDefault(d => d.PickupDay.IsPublished);
        DateOnly today = calendar.Today;
        DateOnly? nextOrder = await db.Orders
            .Where(o => o.PaymentStatus == PaymentStatuses.Paid && FulfillmentStatuses.Open.Contains(o.FulfillmentStatus) && o.PickupDate >= today)
            .MinAsync(o => (DateOnly?)o.PickupDate);
        if (nextOrder is { } date && (day is null || date < day.PickupDay.Date))
        {
            // A custom order can come before the next open day, or without one.
            day = UpcomingPickups.FirstOrDefault(d => d.PickupDay.Date == date) ?? PickupDaySnapshot.Private(date);
        }

        if (day is null)
        {
            return null;
        }

        List<Order> orders = await db.Orders.AsNoTracking()
            .Include(o => o.Items)
            .Where(o => o.PickupDate == day.PickupDay.Date && o.PaymentStatus == PaymentStatuses.Paid)
            .ToListAsync();
        List<(string, int)> flavors = orders
            .SelectMany(o => o.Bakes)
            .GroupBy(i => i.ProductName, StringComparer.OrdinalIgnoreCase)
            .Select(g => (g.First().ProductName, g.Sum(i => i.Quantity)))
            .OrderByDescending(f => f.Item2)
            .ToList();
        Dictionary<int, ProductType> types = await db.Products.AsNoTracking().ToDictionaryAsync(p => p.Id, p => p.Type);
        return new NextBakeSummary(
            day,
            day.PickupDay.Date.DayNumber - calendar.Today.DayNumber,
            BakeCount.OfOrdered(orders.SelectMany(o => o.Bakes), types),
            flavors,
            Handover.Group(orders).Count,
            Handover.Group(orders.Where(o => o.FulfillmentStatus == FulfillmentStatuses.Collected)).Count,
            Handover.Group(orders.Where(o => o.AllNotes is not null)).Count);
    }

    private async Task<IReadOnlyList<SetupStep>> GetSetupAsync()
    {
        SiteCopy? copy = await db.SiteCopy.AsNoTracking().OrderBy(c => c.Id).FirstOrDefaultAsync();
        bool twoStepOn = await users.GetUserAsync(User) is { TwoFactorEnabled: true };
        return
        [
            new(await db.Products.AnyAsync(), "Add your first bake", "Its name, photo, price and allergens.", "/Owner/ProductEdit"),
            new(await db.PickupDays.AnyAsync(), "Schedule a pickup date",
                "Customers can only order for a date you've opened.", "/Owner/PickupDateWizard"),
            new(!string.IsNullOrWhiteSpace(copy?.HeroPhotoPath), "Choose the homepage photo",
                "It's the first thing people see, and shows when the site is shared.", "/Owner/SiteContent#site-photos"),
            new(twoStepOn, "Protect your account", "Add a phone code, so a stolen password isn't enough.",
                "/Identity/Account/Manage/TwoStep"),
            new(stripe.Value.IsConfigured, "Connect card payments",
                "Until then, customers can fill a cart but can't check out. Whoever looks after the site adds the Stripe keys.", "/Owner/Settings")
        ];
    }
}
