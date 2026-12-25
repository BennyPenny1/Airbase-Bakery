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
    StoreCalendar calendar) : PageModel
{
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
    }

    public async Task<IActionResult> OnPostMarkPickedUpAsync(int orderId, string? sig, string? code, CancellationToken cancellationToken)
    {
        Order? order = await db.Orders.FirstOrDefaultAsync(o => o.Id == orderId && o.PaymentStatus == PaymentStatuses.Paid, cancellationToken);
        if (order is null)
        {
            TempData.Error("Order not found or not paid.");
            return RedirectToPage();
        }

        await progress.SetAsync(order.Id, FulfillmentStatuses.Collected, cancellationToken);
        TempData.Success($"Order #{order.Id} marked as picked up.");
        return RedirectToPage(new { id = orderId, sig, code });
    }
}
