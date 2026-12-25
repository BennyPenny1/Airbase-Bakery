using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Options;
using AirbaseBakery.Core.Services;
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
    IOptions<StripeOptions> stripe) : PageModel
{
    /// <summary>Something to do once before the shop is ready.</summary>
    public sealed record SetupStep(bool Done, string Title, string Why, string Url);

    /// <summary>The nearest pickup date and what has been ordered for it so far.</summary>
    public sealed record NextBakeSummary(
        PickupDaySnapshot Day,
        int DaysAway,
        IReadOnlyList<(string Name, int Rolls)> Flavors,
        int OrderCount,
        int ReadyCount,
        int CollectedCount,
        int NoteCount)
    {
        public int Rolls => Flavors.Sum(f => f.Rolls);
        public string When => DaysAway switch { 0 => "Today", 1 => "Tomorrow", _ => $"In {DaysAway} days" };
    }

    public bool StripeTestMode => stripe.Value.IsConfigured && stripe.Value.IsTestMode;
    public int OrdersToPrepare { get; private set; }
    public int NewRequests { get; private set; }
    public int SubscriberCount { get; private set; }
    public int FailedNotifications { get; private set; }
    public long Revenue30Days { get; private set; }
    public List<PickupDaySnapshot> UpcomingPickups { get; private set; } = [];
    public NextBakeSummary? NextBake { get; private set; }
    public IReadOnlyList<SetupStep> Setup { get; private set; } = [];

    public async Task OnGetAsync()
    {
        OrdersToPrepare = await db.Orders.CountAsync(o =>
            o.PaymentStatus == PaymentStatuses.Paid && o.FulfillmentStatus != FulfillmentStatuses.Collected);
        NewRequests = await db.CustomRequests.CountAsync(r =>
            r.Status == CustomRequestStatuses.New || (r.Status == string.Empty && r.HandledAt == null));
        SubscriberCount = await db.PickupSubscribers.CountAsync(s => s.IsSubscribed);
        FailedNotifications = await db.Orders.CountAsync(o =>
            o.PaymentStatus == PaymentStatuses.Paid && o.NotificationSentAt == null && o.NotificationError != null);
        Revenue30Days = await GetRecentSalesAsync();
        UpcomingPickups = (await schedule.GetUpcomingPickupDaysAsync(includeUnpublished: true)).Take(4).ToList();
        NextBake = await GetNextBakeAsync();
        Setup = await GetSetupAsync();
    }

    /// <summary>What customers actually paid, after discounts, so it agrees with Financials.</summary>
    private async Task<long> GetRecentSalesAsync()
    {
        DateOnly firstDay = calendar.Today.AddDays(-29);
        DateTimeOffset start = calendar.StartOf(firstDay);
        // SQLite can't compare these times itself, so the recent orders are picked out here before their items are read.
        var recentIds = (await db.Orders
                .Where(o => o.PaymentStatus == PaymentStatuses.Paid)
                .Select(o => new { o.Id, o.CreatedAt })
                .ToListAsync())
            .Where(o => o.CreatedAt >= start)
            .Select(o => o.Id)
            .ToList();
        List<Order> paid = await db.Orders.AsNoTracking()
            .Include(o => o.Items)
            .Where(o => recentIds.Contains(o.Id))
            .ToListAsync();
        long recorded = await db.ManualPayments
            .Where(p => p.Date >= firstDay && p.Date <= calendar.Today)
            .SumAsync(p => (long)p.AmountCents);
        return paid.Sum(o => o.TotalCents) + recorded;
    }

    private async Task<NextBakeSummary?> GetNextBakeAsync()
    {
        if (UpcomingPickups.FirstOrDefault(d => d.PickupDay.IsPublished) is not { } day)
        {
            return null;
        }

        List<Order> orders = await db.Orders.AsNoTracking()
            .Include(o => o.Items)
            .Where(o => o.PickupDate == day.PickupDay.Date && o.PaymentStatus == PaymentStatuses.Paid)
            .ToListAsync();
        List<(string, int)> flavors = orders
            .SelectMany(o => o.Items)
            .GroupBy(i => i.ProductName, StringComparer.OrdinalIgnoreCase)
            .Select(g => (g.First().ProductName, g.Sum(i => i.Quantity)))
            .OrderByDescending(f => f.Item2)
            .ToList();
        return new NextBakeSummary(
            day,
            day.PickupDay.Date.DayNumber - calendar.Today.DayNumber,
            flavors,
            orders.Count,
            orders.Count(o => o.FulfillmentStatus == FulfillmentStatuses.Ready),
            orders.Count(o => o.FulfillmentStatus == FulfillmentStatuses.Collected),
            orders.Count(o => !string.IsNullOrWhiteSpace(o.CustomerNotes)));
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
                "It's the first thing people see, and shows when the site is shared.", "/Owner/SiteContent"),
            new(!string.IsNullOrWhiteSpace(copy?.PickupInstructions), "Write your pickup instructions",
                "Where to park and which door to knock on. Shown in the cart and with every order.", "/Owner/SiteContent"),
            new(twoStepOn, "Protect your account", "Add a phone code, so a stolen password isn't enough.",
                "/Identity/Account/Manage/TwoStep"),
            new(stripe.Value.IsConfigured, "Connect card payments",
                "Until then, customers can fill a cart but can't check out. Whoever looks after the site adds the Stripe keys.", "/Owner/Settings")
        ];
    }
}
