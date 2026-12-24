using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Images;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Services;
using AirbaseBakery.UI.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.UI.Pages.Owner;

/// <summary>
/// Online order fulfillment, custom requests, and payments recorded by hand.
/// </summary>
public class OrdersModel(
    StoreDbContext db,
    OrderNotifications notifications,
    StripeRefunds stripeRefunds,
    StoreCalendar calendar,
    ImageUploads images,
    TimeProvider clock) : PageModel
{
    public const string ToPrepare = "prepare";
    public const string All = "all";
    public const string Payments = "payments";
    public const string Requests = "requests";
    public const string HandledRequests = "handled";
    public const string Messages = "messages";
    public const string HandledMessages = "handled-messages";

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

    public List<Order> Orders { get; private set; } = [];
    public List<CustomRequest> CustomRequests { get; private set; } = [];
    public List<ContactMessage> ContactMessages { get; private set; } = [];
    public List<(string ProductName, int TotalQuantity)> PrepSummary { get; private set; } = [];

    /// <summary>Counts shown on the filter tabs.</summary>
    public int ToPrepareCount { get; private set; }

    public int NewRequestCount { get; private set; }
    public int UnreadMessageCount { get; private set; }
    public Dictionary<string, string?> CustomerEmails { get; private set; } = [];

    public async Task OnGetAsync()
    {
        ToPrepareCount = await db.Orders.CountAsync(x =>
            x.PaymentStatus == PaymentStatuses.Paid && x.FulfillmentStatus != FulfillmentStatuses.Collected);
        NewRequestCount = await db.CustomRequests.CountAsync(x => x.HandledAt == null);
        UnreadMessageCount = await db.ContactMessages.CountAsync(x => x.HandledAt == null);

        if (Tab == Payments)
        {
            Input.Date = calendar.Today;
            await LoadPaymentsAsync();
            return;
        }

        if (Tab is Requests or HandledRequests)
        {
            IQueryable<CustomRequest> requests = db.CustomRequests.AsNoTracking().Include(x => x.Images);
            CustomRequests = Tab == HandledRequests
                ? await requests.Where(x => x.HandledAt != null).OrderByDescending(x => x.Id).Take(200).ToListAsync()
                : await requests.Where(x => x.HandledAt == null).OrderBy(x => x.Id).ToListAsync();
            return;
        }

        if (Tab is Messages or HandledMessages)
        {
            IQueryable<ContactMessage> messages = db.ContactMessages.AsNoTracking();
            ContactMessages = Tab == HandledMessages
                ? await messages.Where(x => x.HandledAt != null).OrderByDescending(x => x.Id).Take(200).ToListAsync()
                : await messages.Where(x => x.HandledAt == null).OrderByDescending(x => x.Id).ToListAsync();
            return;
        }

        IQueryable<Order> query = db.Orders.AsNoTracking().Include(x => x.Items).AsQueryable();
        if (PickupDate is { } pickupDate)
        {
            query = query.Where(x => x.PaymentStatus == PaymentStatuses.Paid && x.PickupDate == pickupDate)
                .OrderBy(x => x.Id);
        }
        else
        {
            query = Tab == All
                ? query.OrderByDescending(x => x.Id)
                : query.Where(x =>
                        x.PaymentStatus == PaymentStatuses.Paid && x.FulfillmentStatus != FulfillmentStatuses.Collected)
                    .OrderBy(x => x.PickupDate)
                    .ThenBy(x => x.Id);
        }

        Orders = await query.Take(200).ToListAsync();
        if (PickupDate is not null || Tab != All)
        {
            PrepSummary = Orders
                .Where(o => o.PaymentStatus == PaymentStatuses.Paid)
                .SelectMany(o => o.Items)
                .GroupBy(i => i.ProductName, StringComparer.OrdinalIgnoreCase)
                .Select(g => (ProductName: g.First().ProductName, TotalQuantity: g.Sum(i => i.Quantity)))
                .OrderByDescending(x => x.TotalQuantity)
                .ThenBy(x => x.ProductName, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        var ids = Orders.Select(x => x.CustomerId).Distinct().ToList();
        CustomerEmails = await db.Users.Where(x => ids.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.Email);
    }

    public async Task<IActionResult> OnPostStatusAsync(int id, string status)
    {
        if (!FulfillmentStatuses.All.Contains(status))
        {
            return BadRequest();
        }

        Order? order = await db.Orders.FirstOrDefaultAsync(x => x.Id == id && x.PaymentStatus == PaymentStatuses.Paid);
        if (order is null)
        {
            return NotFound();
        }

        bool becameReady = status == FulfillmentStatuses.Ready && order.FulfillmentStatus != FulfillmentStatuses.Ready;
        order.FulfillmentStatus = status;
        await db.SaveChangesAsync();

        if (becameReady && await notifications.SendReadyForPickupAsync(order.Id))
        {
            TempData.Success($"Order #{id} marked as ready and pickup email sent to the customer.");
        }
        else
        {
            TempData.Success($"Order #{id} marked as {status.ToLowerInvariant()}.");
        }

        return RedirectToPage(new { tab = Tab, pickupDate = PickupDate is { } date ? Format.Iso(date) : null, });
    }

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
        }

        return RedirectToPage(new { tab = Tab, pickupDate = PickupDate is { } date ? Format.Iso(date) : null });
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

        return RedirectToPage(new { tab = Tab, pickupDate = PickupDate is { } date ? Format.Iso(date) : null, });
    }

    public async Task<IActionResult> OnPostHandleRequestAsync(int id, bool handled = true)
    {
        CustomRequest? request = await db.CustomRequests.FindAsync(id);
        if (request is null)
        {
            return NotFound();
        }

        request.HandledAt = handled ? clock.GetUtcNow() : null;
        await db.SaveChangesAsync();
        TempData.Success(
            handled
                ? $"Request from {request.Name} marked as handled."
                : $"Request from {request.Name} moved back to new.");
        return RedirectToPage(new { tab = handled ? Requests : HandledRequests, });
    }

    public async Task<IActionResult> OnPostDeleteRequestAsync(int id, string? tab = null)
    {
        CustomRequest? request = await db.CustomRequests.Include(x => x.Images)
            .FirstOrDefaultAsync(x => x.Id == id);
        if (request is null)
        {
            return NotFound();
        }

        List<string> imagePaths = request.Images.Select(x => x.ImagePath).ToList();
        db.CustomRequests.Remove(request);
        await db.SaveChangesAsync();

        foreach (string path in imagePaths)
        {
            await images.DeleteAsync(path);
        }

        TempData.Success($"Request from {request.Name} deleted.");
        return RedirectToPage(new { tab = tab is Requests or HandledRequests ? tab : Requests, });
    }

    public async Task<IActionResult> OnPostHandleMessageAsync(int id, bool handled = true)
    {
        ContactMessage? msg = await db.ContactMessages.FindAsync(id);
        if (msg is null)
        {
            return NotFound();
        }

        msg.HandledAt = handled ? clock.GetUtcNow() : null;
        await db.SaveChangesAsync();
        TempData.Success(handled ? $"Message from {msg.Name} marked handled." : $"Message from {msg.Name} moved back to new.");
        return RedirectToPage(new { tab = handled ? Messages : HandledMessages });
    }

    public async Task<IActionResult> OnPostDeleteMessageAsync(int id, string? tab = null)
    {
        ContactMessage? msg = await db.ContactMessages.FindAsync(id);
        if (msg is null)
        {
            return NotFound();
        }

        db.ContactMessages.Remove(msg);
        await db.SaveChangesAsync();
        TempData.Success($"Deleted message from {msg.Name}.");
        return RedirectToPage(new { tab = tab is Messages or HandledMessages ? tab : Messages });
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
                Customer = Clean(Input.Customer),
                Note = Clean(Input.Note),
                CreatedAt = clock.GetUtcNow()
            });
        await db.SaveChangesAsync();

        TempData.Success($"Recorded {Format.Money(cents)} for {Input.Quantity} × {product?.Name ?? CustomOrder}.");
        return Url.IsLocalUrl(returnUrl) ? LocalRedirect(returnUrl) : RedirectToPage(new { tab = Payments, });
    }

    public async Task<IActionResult> OnPostOrderCostAsync(int itemId, decimal? unitCost)
    {
        OrderItem? item = await db.OrderItems.FirstOrDefaultAsync(i =>
            i.Id == itemId && i.Order.PaymentStatus == PaymentStatuses.Paid);
        if (item is null)
        {
            return NotFound();
        }

        if (TryReadCost(unitCost, out int? cents))
        {
            item.UnitCostCents = cents;
            await db.SaveChangesAsync();
            TempData.Success("Order cost saved.");
        }

        return RedirectToPage(new { tab = Tab, pickupDate = PickupDate is { } date ? Format.Iso(date) : null, });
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

    public async Task<IActionResult> OnPostDeletePaymentAsync(int id)
    {
        ManualPayment? payment = await db.ManualPayments.FindAsync(id);
        if (payment is not null)
        {
            db.ManualPayments.Remove(payment);
            await db.SaveChangesAsync();
            TempData.Success("Payment deleted.");
        }

        return RedirectToPage(new { tab = Payments, });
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
            .OrderByDescending(p => p.Date)
            .ThenByDescending(p => p.Id)
            .Take(500)
            .ToListAsync();
        // Summed in memory: a home bakery records a handful of these, and SQLite can't SUM a long through EF reliably.
        var all = await db.ManualPayments.AsNoTracking().Select(p => new { p.Date, p.AmountCents, }).ToListAsync();
        DateOnly since = calendar.Today.AddDays(-30);
        PaymentsAllTimeCents = all.Sum(p => p.AmountCents);
        Payments30DaysCents = all.Where(p => p.Date > since).Sum(p => p.AmountCents);
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}