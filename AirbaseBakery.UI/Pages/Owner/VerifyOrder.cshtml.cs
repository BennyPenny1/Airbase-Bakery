using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Services;
using AirbaseBakery.UI.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.UI.Pages.Owner;

public class VerifyOrderModel(
    StoreDbContext db,
    OrderConfirmationService confirmations,
    OrderProgress progress,
    OrderCustomers customers,
    StoreCalendar calendar,
    PickupRuns runs) : PageModel
{
    /// <summary>The pickup date being worked on. A code can still be for another one.</summary>
    [BindProperty(SupportsGet = true)]
    public DateOnly? Date { get; set; }

    public PickupRun Run { get; private set; } = null!;

    [BindProperty(SupportsGet = true)]
    public int? Id { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? Sig { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? Code { get; set; }

    /// <summary>The camera is in use, so it opens again for the next customer.</summary>
    [BindProperty(SupportsGet = true)]
    public bool Scan { get; set; }

    /// <param name="Code">Opens the order.</param>
    public sealed record Match(Order Order, OrderCustomer Customer, string Code);

    /// <summary>When the name typed is on more than one order.</summary>
    public IReadOnlyList<Match> Matches { get; private set; } = [];

    public OrderVerificationResult? Result { get; private set; }
    public OrderCustomer Customer { get; private set; } = OrderCustomer.Unknown;
    public DateOnly Today => calendar.Today;

    public async Task OnGetAsync(CancellationToken cancellationToken)
    {
        Run = await runs.LoadAsync(Date, PickupStep.Pickup, cancellationToken);
        if (Id is int orderId && !string.IsNullOrWhiteSpace(Sig))
        {
            Result = await confirmations.VerifyAsync(orderId, Sig, cancellationToken);
        }
        else if (Id is int manualId && !string.IsNullOrWhiteSpace(Code))
        {
            Result = await confirmations.VerifyAsync(manualId, Code, cancellationToken);
        }
        else if (!string.IsNullOrWhiteSpace(Code))
        {
            Result = await confirmations.VerifyByCodeAsync(Code, cancellationToken);
            if (!Result.IsAuthentic)
            {
                await FindByNameAsync(Code.Trim(), cancellationToken);
            }
        }

        if (Result is { IsAuthentic: true, Order: { } order })
        {
            // Any of a customer's codes for the date brings up everything to hand over.
            List<Order> together = await Handover.WithAsync(db, order, cancellationToken);
            if (together.Count > 1 || together[0].Id != order.Id)
            {
                Result = Result with { Order = order = Handover.Merge(together), VerificationCode = await confirmations.EnsureConfirmationCodeAsync(together[0], cancellationToken) };
            }

            Customer = (await customers.FindAsync([order], cancellationToken))[order.Id];
        }
    }

    /// <summary>Looks on the pickup date first, then through every other order still to hand over.</summary>
    private async Task FindByNameAsync(string name, CancellationToken cancellationToken)
    {
        DateOnly? date = Run.Date?.Date;
        List<Order> orders = await db.Orders.AsNoTracking().Include(o => o.Items)
            .Where(o => o.PaymentStatus == PaymentStatuses.Paid && (o.PickupDate == date || FulfillmentStatuses.Open.Contains(o.FulfillmentStatus)))
            .OrderBy(o => o.PickupDate).ThenBy(o => o.Id)
            .ToListAsync(cancellationToken);
        Dictionary<int, OrderCustomer> people = await customers.FindAsync(orders, cancellationToken);
        List<Order> named = orders.Where(o => people[o.Id].Label.Contains(name, StringComparison.OrdinalIgnoreCase)).ToList();
        List<Order> onDate = named.Where(o => o.PickupDate == date).ToList();
        List<List<Order>> found = Handover.Group(onDate.Count > 0 ? onDate : named)
            .OrderByDescending(g => FulfillmentStatuses.Open.Contains(g[0].FulfillmentStatus)).ToList();
        if (found.Count == 0)
        {
            Result = new OrderVerificationResult(false, null, null, null, null, "Check the code or the name and try again.");
            return;
        }

        var matches = new List<Match>();
        foreach (List<Order> together in found.Take(20))
        {
            matches.Add(new Match(Handover.Merge(together), people[together[0].Id], await confirmations.EnsureConfirmationCodeAsync(together[0], cancellationToken)));
        }

        Result = matches is [var only] ? await confirmations.VerifyAsync(only.Order.Id, only.Code, cancellationToken) : null;
        Matches = matches.Count > 1 ? matches : [];
    }

    public async Task<IActionResult> OnPostMarkPickedUpAsync(int orderId, CancellationToken cancellationToken)
    {
        if (!await db.Orders.AnyAsync(o => o.Id == orderId && o.PaymentStatus == PaymentStatuses.Paid, cancellationToken))
        {
            TempData.Error("Order not found or not paid.");
            return Next();
        }

        await progress.SetAsync(orderId, FulfillmentStatuses.Collected, cancellationToken);
        TempData.Success($"Order #{orderId} is picked up. Ready for the next customer.");
        return Next();
    }

    /// <summary>Ready for the next customer of the same date.</summary>
    private RedirectToPageResult Next() => RedirectToPage(new { date = Date is { } date ? Format.Iso(date) : null, scan = Scan ? "true" : null });
}
