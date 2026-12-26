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
    IOptions<StripeOptions> site) : PageModel
{
    public const string ToPrepare = "prepare";
    public const string Waiting = "ready";
    public const string Untold = "email";
    public const string Late = "late";
    public const string All = "all";
    public const string Payments = "payments";

    /// <summary>Paid orders with a bake that has no cost yet.</summary>
    public const string NoCost = "cost";

    /// <summary>Product name stored for payments that weren't for a bake on the menu.</summary>
    public const string CustomOrder = "Custom order";

    /// <summary>The "Record a payment" form.</summary>
    [BindProperty]
    public PaymentInput Input { get; set; } = new();

    public List<ManualPayment> RecordedPayments { get; private set; } = [];
    public long Payments30DaysCents { get; private set; }
    public long PaymentsAllTimeCents { get; private set; }

    /// <summary>
    /// Which list is showing; null means "To prepare". Nullable on purpose: a non-nullable bound property is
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
    public List<(string ProductName, int TotalQuantity)> PrepSummary { get; private set; } = [];

    /// <summary>"30 rolls and 12 cookies".</summary>
    public string ToBake { get; private set; } = string.Empty;

    /// <summary>Counts shown on the filter tabs.</summary>
    public int ToPrepareCount { get; private set; }
    public int WaitingCount { get; private set; }
    public HashSet<int> UntoldIds { get; private set; } = [];
    public DateOnly Today => calendar.Today;

    public Dictionary<int, OrderCustomer> Customers { get; private set; } = [];

    public async Task<IActionResult> OnGetAsync()
    {
        ToPrepareCount = await db.Orders.CountAsync(x =>
            x.PaymentStatus == PaymentStatuses.Paid && x.FulfillmentStatus == FulfillmentStatuses.Pending);
        WaitingCount = await db.Orders.CountAsync(x =>
            x.PaymentStatus == PaymentStatuses.Paid && x.FulfillmentStatus == FulfillmentStatuses.Ready);
        UntoldIds = [.. await progress.UntoldAsync()];

        if (Tab == Payments)
        {
            Input.Date = calendar.Today;
            await LoadPaymentsAsync();
            return Page();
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
            string stage = Tab == Waiting ? FulfillmentStatuses.Ready : FulfillmentStatuses.Pending;
            query = Tab switch
            {
                All => Matching(query).OrderByDescending(x => x.Id),
                Late => query.Where(x => x.PaymentStatus == PaymentStatuses.Paid &&
                                         FulfillmentStatuses.Open.Contains(x.FulfillmentStatus) && x.PickupDate < Today)
                    .OrderBy(x => x.PickupDate).ThenBy(x => x.Id),
                NoCost => query.Where(x => x.PaymentStatus == PaymentStatuses.Paid && x.Items.Any(i => !i.IsFee && i.UnitCostCents == null))
                    .OrderByDescending(x => x.Id),
                Untold => query.Where(x => UntoldIds.Contains(x.Id)).OrderBy(x => x.PickupDate).ThenBy(x => x.Id),
                _ => query.Where(x => x.PaymentStatus == PaymentStatuses.Paid && x.FulfillmentStatus == stage)
                    .OrderBy(x => x.PickupDate)
                    .ThenBy(x => x.Id)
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

        if (PickupDate is not null || Tab is not (All or NoCost or Waiting or Untold or Late))
        {
            Dictionary<int, ProductType> types = await db.Products.ToDictionaryAsync(p => p.Id, p => p.Type);
            ToBake = BakeCount.OfOrdered(Orders.Where(o => o.PaymentStatus == PaymentStatuses.Paid).SelectMany(o => o.Bakes), types);
            PrepSummary = Orders
                .Where(o => o.PaymentStatus == PaymentStatuses.Paid)
                .SelectMany(o => o.Bakes)
                .GroupBy(i => i.ProductName, StringComparer.OrdinalIgnoreCase)
                .Select(g => (ProductName: g.First().ProductName, TotalQuantity: g.Sum(i => i.Quantity)))
                .OrderByDescending(x => x.TotalQuantity)
                .ThenBy(x => x.ProductName, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        Customers = await orderCustomers.FindAsync(Orders);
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

        OrderProgress.Result result = await progress.SetAsync(id, status);
        if (result.NotTold.Count > 0)
        {
            TempData.Error($"Order #{id} is ready, but the email to the customer didn't send. Try \"Tell them it's ready\" or message them.");
        }
        else
        {
            TempData.Success(status switch
            {
                FulfillmentStatuses.Ready => $"Order #{id} is ready, and the customer knows.",
                FulfillmentStatuses.Collected => $"Order #{id} is picked up. All done!",
                FulfillmentStatuses.NoShow => $"Order #{id} is marked as not picked up. You can still refund it if you like.",
                _ => $"Order #{id} is back on the list to make."
            });
        }

        return BackToList();
    }

    /// <summary>Marks a whole day's bake as ready in one go.</summary>
    public async Task<IActionResult> OnPostDayReadyAsync(DateOnly day)
    {
        OrderProgress.Result result = await progress.SetDayReadyAsync(day);
        if (result.Changed == 0)
        {
            return BackToList(); // a second click: the first one did it
        }

        string orders = result.Changed == 1 ? "1 order is" : $"{result.Changed} orders are";
        if (result.NotTold.Count > 0)
        {
            TempData.Error($"{orders} ready, but {result.NotTold.Count} email{(result.NotTold.Count == 1 ? "" : "s")} didn't send: {string.Join(", ", result.NotTold.Select(n => "#" + n))}.");
        }
        else
        {
            TempData.Success($"{orders} ready, and every customer knows.");
        }

        return BackToList();
    }

    /// <summary>Clears a day that has passed in one go.</summary>
    public async Task<IActionResult> OnPostDayCollectedAsync(DateOnly day)
    {
        OrderProgress.Result result = await progress.SetDayCollectedAsync(day);
        if (result.Changed > 0)
        {
            TempData.Success($"{Format.MonthDay(day)} is all done.");
        }

        return BackToList();
    }

    /// <summary>Sends whichever customer email is missing.</summary>
    public async Task<IActionResult> OnPostTellAsync(int id)
    {
        Order? order = await db.Orders.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.PaymentStatus == PaymentStatuses.Paid);
        if (order is null)
        {
            return NotFound();
        }

        bool readyMissing = order is { FulfillmentStatus: FulfillmentStatuses.Ready, ReadyEmailSentAt: null };
        if (!readyMissing && order.CustomerConfirmationSentAt is not null)
        {
            TempData.Success($"The customer for order #{id} already knows.");
            return BackToList();
        }

        bool sent = readyMissing
            ? await notifications.SendReadyForPickupAsync(id)
            : await notifications.SendCustomerOrderConfirmationAsync(id, site.Value.PublicOrigin);
        if (sent)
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
            ModelState.AddModelError("Input.Note", "Describe the custom order in the note.");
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