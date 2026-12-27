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
    TimeProvider clock,
    OrderCustomers orderCustomers,
    OrderProgress progress,
    PickupRuns runs,
    IOptions<StripeOptions> site) : PageModel
{
    public const string ToPrepare = "prepare";
    public const string Untold = "email";
    public const string Late = "late";
    public const string All = "all";
    public const string Payments = "payments";

    /// <summary>Paid orders with a bake that has no cost yet.</summary>
    public const string NoCost = "cost";

    /// <summary>Product name stored for payments that weren't for a bake on the menu.</summary>
    public const string CustomOrder = "Custom bake";

    /// <summary>The "Record a payment" form.</summary>
    [BindProperty]
    public PaymentInput Input { get; set; } = new();

    public List<ManualPayment> RecordedPayments { get; private set; } = [];
    public long Payments30DaysCents { get; private set; }
    public long PaymentsAllTimeCents { get; private set; }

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

    /// <summary>Bought later by the same customer for the same date: the order it is handed over with.</summary>
    public Dictionary<int, int> AddedTo { get; private set; } = [];

    /// <summary>The bar with the date and its steps, when the list is for one pickup date.</summary>
    public PickupRun? Run { get; private set; }

    public HashSet<int> UntoldIds { get; private set; } = [];
    public DateOnly Today => calendar.Today;

    public Dictionary<int, OrderCustomer> Customers { get; private set; } = [];

    public async Task<IActionResult> OnGetAsync()
    {
        UntoldIds = [.. await progress.UntoldAsync()];

        if (Tab == Payments)
        {
            Input.Date = calendar.Today;
            await LoadPaymentsAsync();
            return Page();
        }

        // The list is always for one pickup date, unless one of the others was asked for.
        if (PickupDate is not null || Tab is not (All or Late or NoCost or Untold))
        {
            Run = await runs.LoadAsync(PickupDate, PickupStep.Orders);
            PickupDate = Run.Date?.Date;
            if (PickupDate is null)
            {
                return Page();
            }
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
                All => Matching(query).OrderByDescending(x => x.Id),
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

        Customers = await orderCustomers.FindAsync(Orders);
        RequestKinds = await RequestNames.OfAsync(db, Orders);
        AddedTo = Handover.Group(Orders.Where(o => o.PaymentStatus == PaymentStatuses.Paid)).SelectMany(g => g.Skip(1).Select(o => (o.Id, First: g[0].Id))).ToDictionary(x => x.Id, x => x.First);
        if (PickupDate is not null)
        {
            // In the same order as the box labels, with the finished ones last.
            Orders = Orders.OrderBy(o => !FulfillmentStatuses.Open.Contains(o.FulfillmentStatus))
                .ThenBy(o => Customers[o.Id].Label, StringComparer.OrdinalIgnoreCase)
                .ThenBy(o => o.Id)
                .ToList();
        }

        return Page();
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

    public async Task<IActionResult> OnPostAddPaymentAsync(string? returnUrl = null)
    {
        Tab = Payments;
        Product? product = null;
        if (Input.ProductId is { } productId)
        {
            product = await db.Products.AsNoTracking().FirstOrDefaultAsync(p => p.Id == productId);
            if (product is null)
            {
                ModelState.AddModelError("Input.ProductId", "That bake no longer exists. Choose another.");
            }
        }
        else if (string.IsNullOrWhiteSpace(Input.Note))
        {
            ModelState.AddModelError("Input.Note", "Describe the custom bake in the note.");
        }

        if (Input.Date is { } date && date > calendar.Today)
        {
            ModelState.AddModelError("Input.Date", "The date can't be in the future.");
        }

        if (!ModelState.IsValid)
        {
            await LoadPaymentsAsync();
            return Page();
        }

        long cents = (long)Math.Round(Input.Amount!.Value * 100m, MidpointRounding.AwayFromZero);
        db.ManualPayments.Add(
            new ManualPayment
            {
                Date = Input.Date!.Value,
                AmountCents = cents,
                ProductId = Input.ProductId,
                ProductName = product?.Name ?? CustomOrder,
                Quantity = Input.Quantity!.Value,
                UnitCostCents = product?.UnitCostCents,
                Customer = Input.Customer.TrimToNull(),
                Note = Input.Note.TrimToNull(),
                CreatedAt = clock.GetUtcNow()
            });
        await db.SaveChangesAsync();

        TempData.Success($"Recorded {Format.Money(cents)} for {Input.Quantity} × {product?.Name ?? CustomOrder}.");
        return Url.IsLocalUrl(returnUrl) ? LocalRedirect(returnUrl) : RedirectToPage(new { tab = Payments, });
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

    public async Task<IActionResult> OnPostPaymentCostAsync(int id, decimal? unitCost)
    {
        ManualPayment? payment = await db.ManualPayments.FindAsync(id);
        if (payment is null)
        {
            return NotFound();
        }

        if (TryReadCost(unitCost, out int? cents))
        {
            payment.UnitCostCents = cents;
            await db.SaveChangesAsync();
            TempData.Success("Payment cost saved.");
        }

        return RedirectToPage(new { tab = Payments, });
    }

    private bool TryReadCost(decimal? unitCost, out int? cents)
    {
        cents = null;
        if (!ModelState.TryGetValue(nameof(unitCost), out ModelStateEntry? entry) ||
            entry.Errors.Count > 0 ||
            unitCost is < 0 or > 100000)
        {
            TempData.Error("Enter a cost between $0 and $100,000, or leave it blank if unknown.");
            return false;
        }

        cents = unitCost is { } cost ? (int)Math.Round(cost * 100m, MidpointRounding.AwayFromZero) : null;
        return true;
    }

    public async Task<IActionResult> OnPostDeletePaymentAsync(int id, string? returnUrl = null)
    {
        ManualPayment? payment = await db.ManualPayments.FindAsync(id);
        if (payment is not null)
        {
            db.ManualPayments.Remove(payment);
            await db.SaveChangesAsync();
            TempData.Success("Payment deleted.");
        }

        return Url.IsLocalUrl(returnUrl) ? LocalRedirect(returnUrl) : RedirectToPage(new { tab = Payments, });
    }

    /// <summary>Every bake (shown or hidden), by name, for the "What they ordered" dropdown.</summary>
    public static async Task<List<(int Id, string Name)>> ProductChoicesAsync(StoreDbContext db) =>
        (await db.Products.AsNoTracking().OrderBy(p => p.Name).Select(p => new { p.Id, p.Name, }).ToListAsync())
        .Select(p => (p.Id, p.Name))
        .ToList();

    private async Task LoadPaymentsAsync()
    {
        Input.ProductChoices = await ProductChoicesAsync(db);
        RecordedPayments = await db.ManualPayments.AsNoTracking()
            .OrderBy(p => p.UnitCostCents != null) // the ones that need something come first
            .ThenByDescending(p => p.Date)
            .ThenByDescending(p => p.Id)
            .Take(500)
            .ToListAsync();
        // Summed in memory: a home bakery records a handful of these, and SQLite can't SUM a long through EF reliably.
        var all = await db.ManualPayments.AsNoTracking().Select(p => new { p.Date, p.AmountCents, }).ToListAsync();
        DateOnly since = calendar.Today.AddDays(-30);
        PaymentsAllTimeCents = all.Sum(p => p.AmountCents);
        Payments30DaysCents = all.Where(p => p.Date > since).Sum(p => p.AmountCents);
    }
}