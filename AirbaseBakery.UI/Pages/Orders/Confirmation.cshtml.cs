using AirbaseBakery.UI.Controllers;
using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Options;
using AirbaseBakery.Core.Security;
using AirbaseBakery.Core.Services;
using AirbaseBakery.UI.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AirbaseBakery.UI.Pages.Orders;

/// <summary>The pickup pass. For the account that ordered, or for a guest with the private link from their email.</summary>
public class ConfirmationModel(
    StoreDbContext db,
    OrderConfirmationService confirmations,
    OrderCustomers customers,
    Conversations conversations,
    StripeRefunds refunds,
    GuestCustomer guest,
    PickupPlaces places,
    StoreConfigReader store,
    OrderNotifications notifications,
    IOptions<StripeOptions> site,
    TimeProvider clock) : PageModel
{
    public Order Order { get; private set; } = null!;
    public string VerificationCode { get; private set; } = string.Empty;
    public string QrSvg { get; private set; } = string.Empty;
    public string? CustomerName { get; private set; }
    public string? CustomerEmail { get; private set; }

    /// <summary>For the links on a guest's page. Null for someone who is seeing their own account's order.</summary>
    public string? Key { get; private set; }

    /// <summary>The order those links are for. Not always the one shown: an account's order has no key, so a guest's keeps its own.</summary>
    public int LinkId { get; private set; }

    /// <summary>Paid for one by one, so they can be cancelled one by one.</summary>
    public IReadOnlyList<Order> CanCancel { get; private set; } = [];

    /// <summary>Account holders cancel in My orders, so this page points there.</summary>
    public bool CanCancelInOrders { get; private set; }

    /// <summary>What they wrote about this order, once they have.</summary>
    public Testimonial? Review { get; private set; }

    /// <summary>Only bakes that were handed over can be reviewed.</summary>
    public static bool CanReview(Order order) =>
        order is { PaymentStatus: PaymentStatuses.Paid, FulfillmentStatus: FulfillmentStatuses.Collected };

    [BindProperty]
    public ReviewInput Input { get; set; } = new();

    public class ReviewInput
    {
        [Required(ErrorMessage = "Write a few words first.")]
        [StringLength(1000, ErrorMessage = "Use up to 1,000 characters.")]
        public string Words { get; set; } = string.Empty;

        [StringLength(120, ErrorMessage = "Use up to 120 characters.")]
        public string? Name { get; set; }
    }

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

        List<Order> together = order.PaymentStatus == PaymentStatuses.Paid ? await Handover.WithAsync(db, order, cancellationToken) : [order];
        foreach (Order one in together)
        {
            await JoinAccountAsync(one, cancellationToken);
        }

        Order first = together[0];
        (LinkId, Key) = Key is null ? (first.Id, null) : first.GuestKey is null ? (id, Key) : (first.Id, first.GuestKey);
        Order = order = Handover.Merge(together);
        VerificationCode = await confirmations.EnsureConfirmationCodeAsync(first, cancellationToken);
        QrSvg = await confirmations.RenderQrSvgAsync(first, SearchEngineController.Origin(Request), cancellationToken);
        (CustomerName, CustomerEmail) = (await customers.FindAsync([order], cancellationToken))[order.Id];
        Review = await db.Testimonials.AsNoTracking().FirstOrDefaultAsync(t => t.OrderId == LinkId, cancellationToken);
        if (HttpMethods.IsGet(Request.Method))
        {
            Input.Name = CustomerName?.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault(); // the full name only if they type it
        }

        var cancellable = new List<Order>();
        foreach (Order one in together)
        {
            if ((Key is null || one.GuestKey is not null) && (await refunds.GetSelfRefundEligibilityAsync(one, cancellationToken)).Allowed)
            {
                cancellable.Add(one);
            }
        }

        (CanCancel, CanCancelInOrders) = Key is null ? ([], cancellable.Count > 0) : (cancellable, false);
        return Page();
    }

    public async Task<IActionResult> OnGetCalendarAsync(int id, string? key, bool google, CancellationToken cancellationToken)
    {
        if (await FindAsync(id, key, cancellationToken) is not { PaymentStatus: PaymentStatuses.Paid } order)
        {
            return NotFound();
        }

        PickupPlace place = await places.FindAsync(order, cancellationToken);
        List<Order> together = await Handover.WithAsync(db, order, cancellationToken);
        Order all = Handover.Merge(together);
        string orderUrl = Url.EmailedLink("/Orders/Confirmation", new { id = together[0].Id, key = together[0].GuestKey }, site.Value);
        if (google)
        {
            return Redirect(CalendarFeed.GooglePickupUrl(all, place, orderUrl, (await store.GetAsync()).TimeZoneId));
        }

        string ics = CalendarFeed.BuildPickup(all, place, orderUrl, clock.GetUtcNow());
        return File(Encoding.UTF8.GetBytes(ics), "text/calendar; charset=utf-8", $"airbase-bakery-pickup-{all.Id}.ics");
    }

    public async Task<IActionResult> OnPostAskAsync(int id, string? key, CancellationToken cancellationToken) =>
        await FindAsync(id, key, cancellationToken) is null
            ? NoAccess(key)
            : await conversations.AboutOrderAsync(id, cancellationToken) is { } conversation
                ? RedirectToPage("/Messages/Thread", new { token = conversation.Token })
                : NotFound();

    /// <summary>Sends a review to the owner. Nothing shows on the site until they approve it.</summary>
    public async Task<IActionResult> OnPostReviewAsync(int id, string? key, CancellationToken cancellationToken)
    {
        if (await FindAsync(id, key, cancellationToken) is not { } order)
        {
            return NoAccess(key);
        }

        if (!CanReview(order))
        {
            return NotFound();
        }

        if (!ModelState.IsValid)
        {
            return await OnGetAsync(id, key, cancellationToken);
        }

        if (!await db.Testimonials.AnyAsync(t => t.OrderId == id, cancellationToken))
        {
            db.Testimonials.Add(new Testimonial { Quote = Input.Words.Trim(), Attribution = Input.Name.TrimToNull(), OrderId = id, IsApproved = false });
            try
            {
                await db.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException) when (db.Testimonials.AsNoTracking().Any(t => t.OrderId == id))
            {
                return RedirectToPage(null, null, new { id, key = Key }, "review"); // sent twice at once: the first one counts
            }

            string name = Input.Name.TrimToNull() ?? "A customer";
            await notifications.TellOwnerAsync(
                OwnerNotices.Review,
                new OwnerNews(
                    $"New review for order #{id}",
                    "It isn't on your site yet.",
                    "/Owner/SiteContent#testimonials",
                    "Approve or delete it")
                {
                    Quote = (name, Input.Words.Trim()),
                    PhoneText = $"{name} wrote: {Input.Words.Trim()}".Split("\n\n")[0],
                    Url = Url.EmailedLink("/Owner/SiteContent", new { }, site.Value) + "#testimonials"
                },
                CancellationToken.None);
        }

        return RedirectToPage(null, null, new { id, key = Key }, "review");
    }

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
            TempData.Success(RefundWords.Done(order));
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
        string? email = User.Email();
        if (!order.IsGuest || order.PaymentStatus == PaymentStatuses.Refunding || guest.AccountId is not { } account ||
            !string.Equals(email?.Trim(), order.GuestEmail, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        await GuestOrders.JoinAsync(db, order, null, account, clock.GetUtcNow(), cancellationToken);
        Key = null;
    }
}
