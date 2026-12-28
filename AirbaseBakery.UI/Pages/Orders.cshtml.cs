using System.Security.Claims;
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
    PickupReminders reminders) : PageModel
{
    public List<Order> Orders { get; private set; } = [];

    /// <summary>The orders on this page of the list. One waiting for payment through a price link is in the panel at the top instead.</summary>
    public List<Order> Shown { get; private set; } = [];

    /// <summary>The first order on this page that is over, when they have upcoming ones too: "Past orders" goes before it.</summary>
    public Order? FirstPast { get; private set; }

    public ListPager Pager { get; private set; } = new(1, 0);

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

    /// <summary>When reminders come for their next pickup. Null when they're off.</summary>
    public string? ReminderTimes { get; private set; }

    /// <summary>They have a paid order still to pick up.</summary>
    public bool HasPickup { get; private set; }

    private static bool Upcoming(Order order) =>
        order.PaymentStatus is PaymentStatuses.Paid or PaymentStatuses.Pending && FulfillmentStatuses.Open.Contains(order.FulfillmentStatus);

    public async Task OnGetAsync(int pg = 1, CancellationToken cancellationToken = default)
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
                .Where(o => o.CustomerId == customerId && (o.IsCustomOrder || o.PaymentStatus != PaymentStatuses.Expired))
                .OrderByDescending(o => o.Id)
                .ToListAsync(cancellationToken))
            // One still waiting well after its hold ended couldn't be released, because the bank is still working on the payment.
            .Where(o => o.IsCustomOrder || o.PaymentStatus != PaymentStatuses.Pending || o.CreatedAt + CheckoutHolds.HoldTime + TimeSpan.FromMinutes(5) <= clock.GetUtcNow())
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

        QuoteTokens = await db.CustomRequests.AsNoTracking()
            .Where(r => r.Status == CustomRequestStatuses.Quoted && r.OrderId != null && r.QuoteToken != null && r.Order!.CustomerId == customerId)
            .ToDictionaryAsync(r => r.OrderId!.Value, r => r.QuoteToken!, cancellationToken);
        List<Order> cards = Orders.Where(o => !QuoteTokens.ContainsKey(o.Id)).ToList();
        Pager = new ListPager(pg, cards.Count);
        Shown = cards.Skip(Pager.Skip).Take(DataGrid.PageSize).ToList();
        FirstPast = cards.Any(Upcoming) ? Shown.FirstOrDefault(o => !Upcoming(o)) : null;

        foreach (Order order in Shown)
        {
            RefundEligibility[order.Id] = await stripeRefunds.GetSelfRefundEligibilityAsync(order, cancellationToken, deadlines);
            if (order.PaymentStatus is PaymentStatuses.Paid or PaymentStatuses.Refunded)
            {
                ConfirmationCodes[order.Id] = await confirmations.EnsureConfirmationCodeAsync(
                    AddedTo.TryGetValue(order.Id, out int firstId) ? Orders.First(o => o.Id == firstId) : order, cancellationToken);
            }
        }

        List<int> ids = Shown.Select(o => o.Id).ToList();
        RequestKinds = await RequestNames.OfAsync(db, Shown, cancellationToken);
        Reviewed = (await db.Testimonials.Where(t => t.OrderId != null && ids.Contains(t.OrderId.Value)).Select(t => t.OrderId!.Value).ToListAsync(cancellationToken)).ToHashSet();
        OpenRequests = await db.CustomRequests.AsNoTracking()
            .Where(r => r.Status == CustomRequestStatuses.New && r.CustomerId == customerId)
            .OrderBy(r => r.Id)
            .ToListAsync(cancellationToken);

        HasPickup = Orders.Any(o => o.PaymentStatus == PaymentStatuses.Paid && FulfillmentStatuses.Open.Contains(o.FulfillmentStatus) && o.PickupDate >= calendar.Today);
        ReminderTimes = HasPickup ? PickupReminders.Describe(await reminders.ChoiceAsync(customerId, cancellationToken)) : null;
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
