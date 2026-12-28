using System.Globalization;
using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Options;
using AirbaseBakery.Core.Services;
using AirbaseBakery.UI.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AirbaseBakery.UI.Pages.Owner;

/// <summary>
/// Online orders to make, and payments recorded by hand.
/// </summary>
public class OrdersModel(
    StoreDbContext db,
    OrderNotifications notifications,
    StripeRefunds stripeRefunds,
    StoreCalendar calendar,
    OrderCustomers orderCustomers,
    OrderProgress progress,
    PickupRuns runs,
    IOptions<StripeOptions> site) : PageModel
{
    public const string ToPrepare = "prepare";
    public const string Untold = "email";
    public const string Late = "late";
    public const string All = "all";

    /// <summary>Paid orders with a bake that has no cost yet.</summary>
    public const string NoCost = "cost";

    /// <summary>Product name stored for payments that weren't for a bake on the menu.</summary>
    public const string CustomOrder = "Custom bake";

    /// <summary>
    /// Which list is showing; null means "To make". Nullable on purpose: a non-nullable bound property is
    /// implicitly required, which rejected forms that don't send it (e.g. the dashboard's payment form).
    /// </summary>
    [BindProperty(SupportsGet = true)]
    public string? Tab { get; set; }

    [BindProperty(SupportsGet = true)]
    public DateOnly? PickupDate { get; set; }

    /// <summary>An order number, or part of a name or email, to look for in every order.</summary>
    [BindProperty(Name = "q", SupportsGet = true)]
    public string? Search { get; set; }

    /// <summary>The most orders the full history shows at once.</summary>
    public const int HistoryLimit = 200;

    /// <summary>There are older orders than the ones listed.</summary>
    public bool HasOlder { get; private set; }

    /// <summary>The scheduled pickup day behind <see cref="PickupDate"/>, when there is one.</summary>
    public int? PickupDayId { get; private set; }

    public List<Order> Orders { get; private set; } = [];

    /// <summary>"Private pickup" or "Custom bake", for each order that began as a request.</summary>
    public Dictionary<int, string> RequestKinds { get; private set; } = [];

    /// <summary>The list: one row for all that a customer picks up at once, however many times they paid. First order first.</summary>
    public List<List<Order>> Rows { get; private set; } = [];

    /// <summary>The pickup dates to choose from, with none chosen when every order shows.</summary>
    public PickupRun? Dates { get; private set; }

    /// <summary>The pickup date the list is for, when it's for one.</summary>
    public PickupRun? Run { get; private set; }

    public HashSet<int> UntoldIds { get; private set; } = [];
    public DateOnly Today => calendar.Today;

    public Dictionary<int, OrderCustomer> Customers { get; private set; } = [];

    /// <summary>Where an order's status sorts: what still has to be handed over first, then what is done, then what was paid back.</summary>
    public static int StatusPlace(Order order) => order.PaymentStatus switch
    {
        PaymentStatuses.Refunding => 3,
        PaymentStatuses.Refunded => 4,
        _ => order.FulfillmentStatus switch { FulfillmentStatuses.Collected => 1, FulfillmentStatuses.NoShow => 2, _ => 0 }
    };

    public async Task<IActionResult> OnGetAsync()
    {
        UntoldIds = [.. await progress.UntoldAsync()];

        // Where recorded payments used to be
        if (Tab == "payments")
        {
            return RedirectToPage("/Owner/Financials", null, null, "ledger");
        }

        // The list is always for one pickup date, unless one of the others was asked for.
        if (PickupDate is not null || Tab is not (All or Late or NoCost or Untold))
        {
            Dates = Run = await runs.LoadAsync(PickupDate, PickupStep.Orders);
            PickupDate = Run.Date?.Date;
            if (PickupDate is null)
            {
                return Page();
            }
        }

        if (Tab == All && Run is null)
        {
            Dates = await runs.LoadAsync(null, PickupStep.Orders) with { Date = null };
        }

        IQueryable<Order> query = db.Orders.AsNoTracking().Include(x => x.Items).AsQueryable();
        if (PickupDate is { } pickupDate)
        {
            query = query.Where(x => x.PaymentStatus == PaymentStatuses.Paid && x.PickupDate == pickupDate)
                .OrderBy(x => x.Id);
            PickupDayId = await db.PickupDays.Where(d => d.Date == pickupDate).Select(d => (int?)d.Id).SingleOrDefaultAsync();
        }
        else
        {
            query = Tab switch
            {
                // A checkout nobody paid for isn't an order.
                All => Matching(query.Where(x => x.PaymentStatus == PaymentStatuses.Paid || x.PaymentStatus == PaymentStatuses.Refunding || x.PaymentStatus == PaymentStatuses.Refunded)).OrderByDescending(x => x.Id),
                Late => query.Where(x => x.PaymentStatus == PaymentStatuses.Paid &&
                                         FulfillmentStatuses.Open.Contains(x.FulfillmentStatus) && x.PickupDate < Today)
                    .OrderBy(x => x.PickupDate).ThenBy(x => x.Id),
                NoCost => query.Where(x => x.PaymentStatus == PaymentStatuses.Paid && x.Items.Any(i => !i.IsFee && i.UnitCostCents == null))
                    .OrderByDescending(x => x.Id),
                _ => query.Where(x => UntoldIds.Contains(x.Id)).OrderBy(x => x.PickupDate).ThenBy(x => x.Id)
            };
        }

        // Only the full history is cut short: the baking totals must count every order.
        bool isHistory = Tab is All or NoCost && PickupDate is null;
        Orders = await (isHistory ? query.Take(HistoryLimit + 1) : query).ToListAsync();
        if (isHistory && Orders.Count > HistoryLimit)
        {
            HasOlder = true;
            Orders.RemoveAt(HistoryLimit);
        }

        if (Tab != NoCost || PickupDate is not null)
        {
            await AddTheRestAsync();
        }

        Customers = await orderCustomers.FindAsync(Orders);
        RequestKinds = await RequestNames.OfAsync(db, Orders);
        if (PickupDate is not null)
        {
            // In the same order as the box labels, with the finished ones last.
            Orders = Orders.OrderBy(o => !FulfillmentStatuses.Open.Contains(o.FulfillmentStatus))
                .ThenBy(o => Customers[o.Id].Label, StringComparer.OrdinalIgnoreCase)
                .ThenBy(o => o.Id)
                .ToList();
        }

        Dictionary<int, List<Order>> together = Tab == NoCost && PickupDate is null
            ? [] // each one there is a cost to fill in
            : Handover.Group(Orders.Where(o => o.PaymentStatus == PaymentStatuses.Paid)).SelectMany(g => g.Select(o => (o.Id, Group: g))).ToDictionary(x => x.Id, x => x.Group);
        Rows = Orders.Select(o => together.GetValueOrDefault(o.Id) ?? [o]).DistinctBy(row => row[0].Id).ToList();
        return Page();
    }

    /// <summary>A search or a cut-off list can find only part of what is picked up together. This adds the other part.</summary>
    private async Task AddTheRestAsync()
    {
        List<Order> paid = Orders.Where(o => o is { PaymentStatus: PaymentStatuses.Paid, IsCustomOrder: false } && o.CustomerId.Length > 0).ToList();
        if (paid.Count == 0)
        {
            return;
        }

        HashSet<int> have = Orders.Select(o => o.Id).ToHashSet();
        List<string> customers = paid.Select(o => o.CustomerId).Distinct().ToList();
        List<DateOnly> days = paid.Select(o => o.PickupDate).Distinct().ToList();
        List<Order> near = await db.Orders.AsNoTracking().Include(o => o.Items)
            .Where(o => o.PaymentStatus == PaymentStatuses.Paid && !o.IsCustomOrder && customers.Contains(o.CustomerId) && days.Contains(o.PickupDate))
            .ToListAsync();
        Orders.AddRange(Handover.Group(paid.Concat(near.Where(o => !have.Contains(o.Id))))
            .Where(g => g.Any(o => have.Contains(o.Id)))
            .SelectMany(g => g)
            .Where(o => !have.Contains(o.Id)));
    }

    private IQueryable<Order> Matching(IQueryable<Order> orders)
    {
        string text = (Search ?? string.Empty).Trim().TrimStart('#').ToUpperInvariant();
        if (text.Length == 0)
        {
            return orders;
        }

        if (int.TryParse(text, out int number))
        {
            return orders.Where(o => o.Id == number);
        }

        return orders.Where(o =>
            db.Users.Any(u => u.Id == o.CustomerId && u.NormalizedEmail!.Contains(text)) ||
            db.CustomerProfiles.Any(p => p.UserId == o.CustomerId && p.FullName.ToUpper().Contains(text)) ||
            o.GuestName!.ToUpper().Contains(text) || o.GuestEmail!.ToUpper().Contains(text) ||
            db.CustomRequests.Any(c => c.Id == o.CustomRequestId &&
                                       (c.Name.ToUpper().Contains(text) || c.Email.ToUpper().Contains(text))));
    }

    public async Task<IActionResult> OnPostStatusAsync(int id, string status)
    {
        if (!FulfillmentStatuses.All.Contains(status))
        {
            return BadRequest();
        }

        if (!await db.Orders.AnyAsync(x => x.Id == id && x.PaymentStatus == PaymentStatuses.Paid))
        {
            return NotFound();
        }

        await progress.SetAsync(id, status);
        TempData.Success(status switch
        {
            FulfillmentStatuses.Collected => $"Order #{id} is picked up. All done!",
            FulfillmentStatuses.NoShow => $"Order #{id} is marked as not picked up. You can still refund it if you like.",
            _ => $"Order #{id} is back on the list to make."
        });

        return BackToList();
    }

    /// <summary>Clears a whole day in one go.</summary>
    public async Task<IActionResult> OnPostDayCollectedAsync(DateOnly day)
    {
        if (await progress.SetDayCollectedAsync(day) > 0)
        {
            TempData.Success($"{Format.MonthDay(day)} is all done.");
        }

        return BackToList();
    }

    /// <summary>Sends the confirmation the customer never got.</summary>
    public async Task<IActionResult> OnPostTellAsync(int id)
    {
        Order? order = await db.Orders.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.PaymentStatus == PaymentStatuses.Paid);
        if (order is null)
        {
            return NotFound();
        }

        if (order.CustomerConfirmationSentAt is not null)
        {
            TempData.Success($"The customer for order #{id} already knows.");
            return BackToList();
        }

        if (await notifications.SendCustomerOrderConfirmationAsync(id, site.Value.PublicOrigin))
        {
            TempData.Success($"Sent. The customer for order #{id} knows now.");
        }
        else
        {
            TempData.Error("The email still didn't send. Message them another way for now.");
        }

        return BackToList();
    }

    private RedirectToPageResult BackToList() =>
        RedirectToPage(new { tab = Tab, q = Search, pickupDate = PickupDate is { } date ? Format.Iso(date) : null, });

    public async Task<IActionResult> OnPostRefundAsync(int id, string? reason)
    {
        RefundResult result = await stripeRefunds.RefundOrderAsync(id, StripeRefunds.ByOwner, reason);
        if (result.Succeeded)
        {
            TempData.Success(result.Message);
        }
        else
        {
            TempData.Error(result.Message);
            (TempData["RefundOrder"], TempData["RefundReason"]) = (id, reason); // so it needn't be typed again
        }

        return BackToList();
    }

    public async Task<IActionResult> OnPostRetryAsync(int id)
    {
        if (!await db.Orders.AnyAsync(x => x.Id == id && x.PaymentStatus == PaymentStatuses.Paid))
        {
            return NotFound();
        }

        await notifications.SendAsync(id);
        bool sent = await db.Orders.AnyAsync(x => x.Id == id && x.NotificationSentAt != null);
        if (sent)
        {
            TempData.Success($"Notification for order #{id} sent.");
        }
        else
        {
            TempData.Error($"Notification for order #{id} still couldn't be sent. Check the email settings.");
        }

        return BackToList();
    }

    /// <param name="costs">What each bake in the order cost to make, by order line. Blank means unknown.</param>
    public async Task<IActionResult> OnPostOrderCostAsync(int id, Dictionary<int, string?> costs)
    {
        List<OrderItem> items = await db.OrderItems
            .Where(i => i.OrderId == id && !i.IsFee && i.Order.PaymentStatus == PaymentStatuses.Paid)
            .ToListAsync();
        if (items.Count == 0 || costs.Count == 0)
        {
            return NotFound();
        }

        foreach (OrderItem item in items.Where(i => costs.ContainsKey(i.Id)))
        {
            string? typed = costs[item.Id].TrimToNull();
            decimal cost = 0;
            if (typed is not null &&
                (!decimal.TryParse(typed, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out cost) || cost > 100000))
            {
                TempData.Error("Enter a cost between $0 and $100,000, or leave it blank if unknown.");
                return BackToList();
            }

            item.UnitCostCents = typed is null ? null : (int)Math.Round(cost * 100m, MidpointRounding.AwayFromZero);
        }

        await db.SaveChangesAsync();
        TempData.Success(items.Count == 1 ? "Order cost saved." : "Order costs saved.");
        return BackToList();
    }

    /// <summary>Every bake (shown or hidden), by name.</summary>
    public static async Task<List<(int Id, string Name)>> ProductChoicesAsync(StoreDbContext db) =>
        (await db.Products.AsNoTracking().OrderBy(p => p.Name).Select(p => new { p.Id, p.Name, }).ToListAsync())
        .Select(p => (p.Id, p.Name))
        .ToList();
}
