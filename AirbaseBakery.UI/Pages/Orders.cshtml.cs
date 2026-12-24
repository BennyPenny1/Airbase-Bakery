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
    TimeProvider clock,
    SiteCopyReader siteCopyReader,
    StripeRefunds stripeRefunds,
    StripePaymentIntents stripe,
    OrderConfirmationService confirmations) : PageModel
{
    public List<Order> Orders { get; private set; } = [];
    public Dictionary<int, (bool CanSelfRefund, DateOnly? Deadline)> RefundEligibility { get; private set; } = [];
    public Dictionary<int, string> ConfirmationCodes { get; private set; } = [];
    public string? PickupInstructions { get; private set; }

    public async Task OnGetAsync(CancellationToken cancellationToken = default)
    {
        string? customerId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(customerId))
        {
            return;
        }

        await CustomRequestExpiry.ExpirePastDueQuotesAsync(db, calendar, stripe, clock, cancellationToken);

        Orders = (await db.Orders
                .Include(o => o.Items)
                .Where(o => o.CustomerId == customerId)
                .OrderByDescending(o => o.Id)
                .Take(50)
                .ToListAsync(cancellationToken))
            .OrderByDescending(o => o.CreatedAt)
            .ThenByDescending(o => o.Id)
            .ToList();

        foreach (Order order in Orders)
        {
            RefundEligibility[order.Id] = await stripeRefunds.GetSelfRefundEligibilityAsync(order, cancellationToken);
            if (order.PaymentStatus is PaymentStatuses.Paid or PaymentStatuses.Refunded)
            {
                ConfirmationCodes[order.Id] = await confirmations.EnsureConfirmationCodeAsync(order, cancellationToken);
            }
        }

        PickupInstructions = (await siteCopyReader.GetAsync()).PickupInstructions;
    }

    public async Task<IActionResult> OnPostSelfRefundAsync(int id, CancellationToken cancellationToken = default)
    {
        string? customerId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(customerId))
        {
            return Challenge();
        }

        bool ownsOrder = await db.Orders.AsNoTracking()
            .AnyAsync(o => o.Id == id && o.CustomerId == customerId, cancellationToken);
        if (!ownsOrder)
        {
            return NotFound();
        }

        RefundResult result = await stripeRefunds.RefundOrderAsync(
            id,
            StripeRefunds.ByCustomer,
            "Cancelled by customer before free refund deadline",
            cancellationToken,
            requestingCustomerId: customerId);

        if (result.Succeeded)
        {
            TempData.Success(result.Message);
        }
        else
        {
            TempData.Error(result.Message);
        }

        return RedirectToPage();
    }
}
