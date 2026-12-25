using AirbaseBakery.UI.Controllers;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Security;
using AirbaseBakery.Core.Services;
using AirbaseBakery.UI.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.UI.Pages.Orders;

/// <summary>The pickup pass. For the account that ordered, or for a guest with the private link from their email.</summary>
public class ConfirmationModel(
    StoreDbContext db,
    OrderConfirmationService confirmations,
    OrderCustomers customers,
    Conversations conversations,
    StripeRefunds refunds,
    GuestCustomer guest,
    PickupPlaces places) : PageModel
{
    public Order Order { get; private set; } = null!;
    public string VerificationCode { get; private set; } = string.Empty;
    public string QrSvg { get; private set; } = string.Empty;
    public string? CustomerName { get; private set; }
    public string? CustomerEmail { get; private set; }

    /// <summary>For the links on a guest's page. Null for someone who is seeing their own account's order.</summary>
    public string? Key { get; private set; }
    public bool CanCancel { get; private set; }

    public async Task<IActionResult> OnGetAsync(int id, string? key, CancellationToken cancellationToken)
    {
        if (await FindAsync(id, key, cancellationToken) is not { } order)
        {
            return NoAccess(key);
        }

        if (order.PaymentStatus is not (PaymentStatuses.Paid or PaymentStatuses.Refunded) &&
            !(Key is not null && order.PaymentStatus == PaymentStatuses.Refunding))
        {
            return Key is null ? RedirectToPage("/Orders") : NotFound();
        }

        Order = order;
        await JoinAccountAsync(order, cancellationToken);
        VerificationCode = await confirmations.EnsureConfirmationCodeAsync(order, cancellationToken);
        QrSvg = await confirmations.RenderQrSvgAsync(order, SearchEngineController.Origin(Request), cancellationToken);
        (CustomerName, CustomerEmail) = (await customers.FindAsync([order], cancellationToken))[order.Id];
        CanCancel = Key is not null && (await refunds.GetSelfRefundEligibilityAsync(order, cancellationToken)).Allowed;
        return Page();
    }

    public async Task<IActionResult> OnGetCalendarAsync(int id, string? key, CancellationToken cancellationToken)
    {
        if (await FindAsync(id, key, cancellationToken) is not { PaymentStatus: PaymentStatuses.Paid } order)
        {
            return NotFound();
        }

        PickupPlace place = await places.FindAsync(order, cancellationToken);
        string code = await confirmations.EnsureConfirmationCodeAsync(order, cancellationToken);
        string ics = CalendarFeed.BuildPickup(order, place, code, DateTimeOffset.UtcNow);
        return File(Encoding.UTF8.GetBytes(ics), "text/calendar; charset=utf-8", $"airbase-bakery-pickup-{order.Id}.ics");
    }

    public async Task<IActionResult> OnPostAskAsync(int id, string? key, CancellationToken cancellationToken) =>
        await FindAsync(id, key, cancellationToken) is null
            ? NoAccess(key)
            : await conversations.AboutOrderAsync(id, cancellationToken) is { } conversation
                ? RedirectToPage("/Messages/Thread", new { token = conversation.Token })
                : NotFound();

    /// <summary>For guests. Everyone else cancels on their orders page.</summary>
    public async Task<IActionResult> OnPostCancelAsync(int id, string? key, CancellationToken cancellationToken)
    {
        if (await FindAsync(id, key, cancellationToken) is not { } order || Key is null)
        {
            return NotFound();
        }

        RefundResult result = await refunds.RefundOrderAsync(
            id, StripeRefunds.ByCustomer, "Cancelled by the customer", cancellationToken, requestingCustomerId: order.CustomerId);
        if (result.Succeeded)
        {
            TempData.Success($"Order #{id} is cancelled. Your money goes back to your card, usually within 5 to 10 days.");
        }
        else
        {
            TempData.Error(result.Message);
        }

        return RedirectToPage(new { id, key = Key });
    }

    /// <summary>The order, if this person may see it. Null also when it doesn't exist, so the answer gives nothing away.</summary>
    private async Task<Order?> FindAsync(int id, string? key, CancellationToken cancellationToken)
    {
        Order? order = await db.Orders.Include(o => o.Items).FirstOrDefaultAsync(o => o.Id == id, cancellationToken);
        if (order is null)
        {
            return null;
        }

        if (guest.AccountId is { } account && order.CustomerId == account)
        {
            return order;
        }

        bool hasLink = key is not null && order.GuestKey is not null &&
                       CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(key), Encoding.UTF8.GetBytes(order.GuestKey));
        if (!hasLink && (guest.GuestId is null || order.CustomerId != guest.GuestId))
        {
            return null;
        }

        Key = order.GuestKey;
        return order;
    }

    private IActionResult NoAccess(string? key) => key is null && guest.AccountId is null ? Challenge() : NotFound();

    /// <summary>
    /// Someone who opened their guest link and is signed in with the same address gets the order in their account.
    /// The address alone isn't enough, because addresses aren't confirmed when an account is made.
    /// </summary>
    private async Task JoinAccountAsync(Order order, CancellationToken cancellationToken)
    {
        string? email = User.FindFirstValue(ClaimTypes.Email) ?? User.Identity?.Name;
        if (!order.IsGuest || order.PaymentStatus == PaymentStatuses.Refunding || guest.AccountId is not { } account ||
            !string.Equals(email?.Trim(), order.GuestEmail, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        order.CustomerId = account;
        order.GuestName = order.GuestEmail = null; // from now on the account says who they are
        await db.SaveChangesAsync(cancellationToken);
        await db.Conversations.Where(c => c.OrderId == order.Id && c.CustomerId == null)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.CustomerId, account), cancellationToken);
        await Loyalty.SyncOrderAsync(db, order.Id, DateTimeOffset.UtcNow, cancellationToken);
        Key = null;
    }
}
