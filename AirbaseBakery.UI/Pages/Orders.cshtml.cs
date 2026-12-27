using System.Security.Claims;
using AirbaseBakery.Core.Cart;
using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Services;
using AirbaseBakery.UI.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.UI.Pages;

[Authorize]
public class OrdersModel(
    StoreDbContext db,
    StoreCalendar calendar,
    OrderNotifications notifications,
    TimeProvider clock,
    StripeRefunds stripeRefunds,
    StripePaymentIntents stripe,
    OrderConfirmationService confirmations,
    PickupScheduleService schedule,
    CartCookie cart,
    PickupReminders reminders) : PageModel
{
    public List<Order> Orders { get; private set; } = [];
    public Dictionary<int, (bool CanSelfRefund, DateOnly? Deadline)> RefundEligibility { get; private set; } = [];
    public Dictionary<int, string> ConfirmationCodes { get; private set; } = [];
    /// <summary>Bought later for the same date: the order it is picked up with.</summary>
    public Dictionary<int, int> AddedTo { get; } = [];

    /// <summary>Orders they already left a review for.</summary>
    public HashSet<int> Reviewed { get; private set; } = [];

    /// <summary>"Private pickup" or "Custom bake", for each order that began as a request.</summary>
    public Dictionary<int, string> RequestKinds { get; private set; } = [];

    /// <summary>Links to pay, for custom orders with a price.</summary>
    public Dictionary<int, string> QuoteTokens { get; private set; } = [];

    /// <summary>Custom requests still waiting for a price.</summary>
    public List<CustomRequest> OpenRequests { get; private set; } = [];
    public bool HasOpenPickupDate { get; private set; }

    /// <summary>When reminders come for their next pickup. Null when they're off.</summary>
    public string? ReminderTimes { get; private set; }

    /// <summary>They have a paid order still to pick up.</summary>
    public bool HasPickup { get; private set; }

    private static bool Upcoming(Order order) =>
        order.PaymentStatus is PaymentStatuses.Paid or PaymentStatuses.Pending && FulfillmentStatuses.Open.Contains(order.FulfillmentStatus);

    public async Task OnGetAsync(CancellationToken cancellationToken = default)
    {
        string? customerId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(customerId))
        {
            return;
        }

        await CustomRequestExpiry.ExpirePastDueQuotesAsync(db, calendar, stripe, notifications, clock, cancellationToken);

        Orders = (await db.Orders
                .Include(o => o.Items)
                // Checkouts that were never paid for aren't orders.
                .Where(o => o.CustomerId == customerId && (o.PaymentStatus != PaymentStatuses.Expired || o.IsCustomOrder))
                .OrderByDescending(o => o.Id)
                .Take(50)
                .ToListAsync(cancellationToken))
            // The next pickup first, then the ones that are over, newest first.
            .OrderBy(o => Upcoming(o) ? o.PickupDate.DayNumber : int.MaxValue)
            .ThenByDescending(o => o.CreatedAt)
            .ThenByDescending(o => o.Id)
            .ToList();

        // Looked up once for the whole list, not once per order.
        var dates = Orders.Select(o => o.PickupDate).Distinct().ToList();
        Dictionary<DateOnly, DateOnly?> deadlines = await db.PickupDays.AsNoTracking()
            .Where(d => dates.Contains(d.Date))
            .ToDictionaryAsync(d => d.Date, d => d.FreeRefundDeadlineDate, cancellationToken);
        foreach (List<Order> together in Handover.Group(Orders.Where(o => o.PaymentStatus == PaymentStatuses.Paid)))
        {
            foreach (Order later in together.Skip(1))
            {
                AddedTo[later.Id] = together[0].Id;
            }
        }

        foreach (Order order in Orders)
        {
            RefundEligibility[order.Id] = await stripeRefunds.GetSelfRefundEligibilityAsync(order, cancellationToken, deadlines);
            if (order.PaymentStatus is PaymentStatuses.Paid or PaymentStatuses.Refunded)
            {
                ConfirmationCodes[order.Id] = await confirmations.EnsureConfirmationCodeAsync(
                    AddedTo.TryGetValue(order.Id, out int firstId) ? Orders.First(o => o.Id == firstId) : order, cancellationToken);
            }
        }

        List<int> ids = Orders.Select(o => o.Id).ToList();
        RequestKinds = await RequestNames.OfAsync(db, Orders, cancellationToken);
        Reviewed = (await db.Testimonials.Where(t => t.OrderId != null && ids.Contains(t.OrderId.Value)).Select(t => t.OrderId!.Value).ToListAsync(cancellationToken)).ToHashSet();
        QuoteTokens = await db.CustomRequests.AsNoTracking()
            .Where(r => r.Status == CustomRequestStatuses.Quoted && r.OrderId != null && r.QuoteToken != null && r.Order!.CustomerId == customerId)
            .ToDictionaryAsync(r => r.OrderId!.Value, r => r.QuoteToken!, cancellationToken);
        OpenRequests = await db.CustomRequests.AsNoTracking()
            .Where(r => r.Status == CustomRequestStatuses.New && r.CustomerId == customerId)
            .OrderBy(r => r.Id)
            .ToListAsync(cancellationToken);

        HasPickup = Orders.Any(o => o.PaymentStatus == PaymentStatuses.Paid && FulfillmentStatuses.Open.Contains(o.FulfillmentStatus) && o.PickupDate >= calendar.Today);
        ReminderTimes = HasPickup ? PickupReminders.Describe(await reminders.ChoiceAsync(customerId, cancellationToken)) : null;
        HasOpenPickupDate = Orders.Count > 0 && await NextOpenDateAsync(cancellationToken) is not null;
    }

    private async Task<PickupDaySnapshot?> NextOpenDateAsync(CancellationToken cancellationToken) =>
        (await schedule.GetUpcomingPickupDaysAsync(includeUnpublished: false, cancellationToken: cancellationToken))
        .FirstOrDefault(d => d.IsOrderable);

    /// <summary>Puts a past order's flavors in the cart for the next open pickup date, as far as they're available.</summary>
    public async Task<IActionResult> OnPostOrderAgainAsync(int id, CancellationToken cancellationToken = default)
    {
        string? customerId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        Order? order = await db.Orders.AsNoTracking()
            .Include(o => o.Items)
            .FirstOrDefaultAsync(o => o.Id == id && o.CustomerId == customerId && !o.IsCustomOrder, cancellationToken);
        if (order is null)
        {
            return NotFound();
        }

        schedule.CurrentCustomerId = customerId;
        if (await NextOpenDateAsync(cancellationToken) is not { } day)
        {
            TempData.Error("No pickup date is open right now. You can request a custom bake instead.");
            return RedirectToPage();
        }

        var missing = new List<string>();
        bool added = false;
        foreach (OrderItem wanted in order.Items)
        {
            PickupDayItemSnapshot? item = day.Items.FirstOrDefault(i => i.Product.Id == wanted.ProductId);
            int inCart = cart.Read(day.PickupDay.Date).GetValueOrDefault(item?.Product.Id ?? 0);
            int quantity = item is null || item.IsSoldOut ? 0 : Math.Min(CartLimits.RoundUp(inCart + wanted.Quantity, item.Product.QuantityStep), item.MaxOrderableQuantity) - inCart;
            if (quantity > 0)
            {
                cart.Set(day.PickupDay.Date, item!.Product.Id, inCart + quantity);
                added = true;
            }

            if (quantity < wanted.Quantity)
            {
                missing.Add(wanted.ProductName);
            }
        }

        if (!added)
        {
            TempData.Error($"None of those flavors can be added for {Format.Date(day.PickupDay.Date)}.");
            return RedirectToPage();
        }

        TempData.Success(missing.Count == 0
            ? $"Your order is in the cart for {Format.Date(day.PickupDay.Date)}."
            : $"Added for {Format.Date(day.PickupDay.Date)}. Not everything is available on this pickup date: {string.Join(", ", missing)}.");
        return RedirectToPage("/Cart");
    }

    public async Task<IActionResult> OnPostSelfRefundAsync(int id, CancellationToken cancellationToken = default)
    {
        string? customerId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(customerId))
        {
            return Challenge();
        }

        Order? order = await db.Orders.AsNoTracking().Include(o => o.Items)
            .FirstOrDefaultAsync(o => o.Id == id && o.CustomerId == customerId, cancellationToken);
        if (order is null)
        {
            return NotFound();
        }

        RefundResult result = await stripeRefunds.RefundOrderAsync(
            id,
            StripeRefunds.ByCustomer,
            "Cancelled by the customer",
            cancellationToken,
            requestingCustomerId: customerId);

        if (result.Succeeded)
        {
            TempData.Success(RefundWords.Done(order));
        }
        else
        {
            TempData.Error(result.Message);
        }

        return RedirectToPage();
    }
}
