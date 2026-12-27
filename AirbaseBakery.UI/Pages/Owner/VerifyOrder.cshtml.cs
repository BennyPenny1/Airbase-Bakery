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

    public OrderVerificationResult? Result { get; private set; }
    public OrderCustomer Customer { get; private set; } = OrderCustomer.Unknown;
    public DateOnly Today => calendar.Today;

    public async Task OnGetAsync(CancellationToken cancellationToken)
    {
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
        }

        if (Result is { IsAuthentic: true, Order: { } order })
        {
            Customer = (await customers.FindAsync([order], cancellationToken))[order.Id];
        }

        Run = await runs.LoadAsync(Date, PickupStep.Pickup, cancellationToken);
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
    private RedirectToPageResult Next() => RedirectToPage(new { date = Date is { } date ? Format.Iso(date) : null });
}
