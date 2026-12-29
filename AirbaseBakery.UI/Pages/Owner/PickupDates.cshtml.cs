using AirbaseBakery.UI.Controllers;
using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Services;
using AirbaseBakery.UI.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.UI.Pages.Owner;

public class PickupDatesModel(
    StoreDbContext db,
    StoreCalendar calendar,
    PickupScheduleService schedule,
    OrderNotifications notifications,
    CheckoutHolds holds,
    StripeRefunds refunds,
    DateAnnouncements announcements,
    CustomRequestExpiry quotes) : PageModel
{
    public DateOnly Today { get; private set; }
    public List<PickupDaySnapshot> Upcoming { get; private set; } = [];
    public List<PickupDaySnapshot> Past { get; private set; } = [];

    /// <summary>Upcoming days somebody has paid for, custom orders included.</summary>
    public HashSet<DateOnly> PaidDates { get; private set; } = [];

    /// <summary>The same, plus days with a custom order that hasn't been paid yet.</summary>
    public HashSet<DateOnly> OrderedDates { get; private set; } = [];

    /// <summary>What calling off a day would do, shown before anything happens.</summary>
    public CallOffPlan? CallingOff { get; private set; }

    public sealed record CallOffPlan(DateOnly Date, int Orders, long Cents, int Unpaid);

    public BakeRequests Requests { get; private set; } = new([], []);

    public PickupDateStatus Status { get; private set; } = null!;

    /// <summary>Dates whose email goes out when they are shown on the website.</summary>
    public HashSet<int> EmailsWaiting { get; private set; } = [];

    public string EmailedOn(PickupDay day) => Format.Day(DateOnly.FromDateTime(calendar.Local(day.AnnouncementSentAt!.Value).DateTime));

    public async Task OnGetAsync(DateOnly? callOff = null)
    {
        Today = calendar.Today;
        if (callOff is { } wanted && wanted >= Today)
        {
            List<Order> orders = await ToRefund(wanted).AsNoTracking().Include(o => o.Items).ToListAsync();
            CallingOff = new CallOffPlan(wanted, orders.Count, orders.Sum(o => o.KeptCents), await UnpaidQuotes(wanted).CountAsync());
        }

        Status = await PickupDateStatus.LoadAsync(calendar);
        PaidDates = [.. await db.Orders.Where(o => o.PaymentStatus == PaymentStatuses.Paid && o.PickupDate >= Today).Select(o => o.PickupDate).Distinct().ToListAsync()];
        OrderedDates = [.. PaidDates, .. await db.Orders.Where(o => o.PaymentStatus == PaymentStatuses.Pending && o.IsCustomOrder && o.PickupDate >= Today).Select(o => o.PickupDate).Distinct().ToListAsync()];
        List<PickupDaySnapshot> all = await schedule.GetAllPickupDaysAsync();
        Upcoming = all.Where(d => d.PickupDay.Date >= Today).OrderBy(d => d.PickupDay.Date).ToList();
        Past = all.Where(d => d.PickupDay.Date < Today).OrderByDescending(d => d.PickupDay.Date).ToList();

        Requests = await BakeRequests.ForNextDateAsync(db);
        EmailsWaiting = await announcements.WaitingAsync();
    }

    public async Task<IActionResult> OnPostToggleOrdersClosedAsync(int id, bool? closed = null)
    {
        PickupDay? day = await db.PickupDays.FindAsync(id);
        if (day is null)
        {
            return NotFound();
        }

        await ToggleOrdersAsync(this, day, closed, db, calendar, notifications);
        return RedirectToPage();
    }

    /// <summary>Stops or restarts orders for a day and says what happened. The bake planner has the same button.</summary>
    internal static async Task ToggleOrdersAsync(
        PageModel page, PickupDay day, bool? closed, StoreDbContext db, StoreCalendar calendar, OrderNotifications notifications)
    {
        // The button says which way, so pressing it on a page left open can't do the opposite.
        day.OrdersClosedManually = closed ?? !day.OrdersClosedManually;
        if (!day.OrdersClosedManually)
        {
            day.CutoffNotificationSentAt = null; // The final count comes again when orders really end.
        }

        await db.SaveChangesAsync();

        if (day.OrdersClosedManually)
        {
            string? plannerPath = page.Url.Page("/Owner/Planner", new { pickupDayId = day.Id });
            string? plannerUrl = string.IsNullOrWhiteSpace(plannerPath)
                ? null
                : SearchEngineController.Origin(page.Request) + plannerPath;
            bool summarySent = await notifications.SendPickupCutoffSummaryAsync(day.Id, plannerUrl);
            int paying = await notifications.CountStillPayingAsync(day.Date);
            page.TempData.Success(paying > 0
                ? $"Orders stopped for {Format.LongDate(day.Date)}. {Format.Count(paying, "customer")} {(paying == 1 ? "is" : "are")} still paying, so your final baking list comes once they're done, within the hour."
                : summarySent
                ? $"Orders stopped for {Format.LongDate(day.Date)}. Your bake list is ready under Prepare."
                : await db.Orders.AnyAsync(o => o.PickupDate == day.Date && o.PaymentStatus == PaymentStatuses.Refunding)
                ? $"Orders stopped for {Format.LongDate(day.Date)}. A refund is still being checked, so your final baking list comes once that's settled, within the hour."
                : $"Orders stopped for {Format.LongDate(day.Date)}. The bake planner has your final list.");
        }
        else
        {
            bool cutoffAlreadyPassed = day.OrderCutoffDate is { } cutoff && calendar.Today > cutoff;
            page.TempData.Success(cutoffAlreadyPassed
                ? $"The last day to order for {Format.LongDate(day.Date)} was {Format.ShortDate(day.OrderCutoffDate!.Value)}, so it is still closed. Edit the date and open More options to give people longer."
                : await StatusNowAsync(db, calendar, day) is { } problem
                ? $"You started orders for {Format.LongDate(day.Date)} again, but nobody can order for it yet: {problem}."
                : $"You're taking orders for {Format.LongDate(day.Date)} again.");
        }
    }

    /// <summary>Why nobody can order for a day right now, or null when they can.</summary>
    internal static async Task<string?> StatusNowAsync(StoreDbContext db, StoreCalendar calendar, PickupDay day)
    {
        PickupDaySnapshot? snapshot = await new PickupScheduleService(db, calendar).GetPickupDayByIdAsync(day.Id);
        string text = snapshot is null ? "Hidden" : (await PickupDateStatus.LoadAsync(calendar)).Of(snapshot).Text;
        return text == PickupDateStatus.Open ? null : char.ToLowerInvariant(text[0]) + text[1..];
    }

    /// <summary>Takes a day off the website and gives everyone who paid for it their money back.</summary>
    public async Task<IActionResult> OnPostCallOffAsync(DateOnly date, string? reason)
    {
        if (date < calendar.Today)
        {
            return BadRequest();
        }

        await db.PickupDays.Where(d => d.Date == date).ExecuteUpdateAsync(s => s.SetProperty(d => d.IsPublished, false));
        await db.EmailCampaigns.Where(c => c.PickupDay!.Date == date && c.Status == CampaignStatuses.Planned).ExecuteDeleteAsync();

        var problems = new List<string>();
        List<string> checkingOut = await db.Orders
            .Where(o => o.PickupDate == date && o.PaymentStatus == PaymentStatuses.Pending && !o.IsCustomOrder)
            .Select(o => o.CustomerId).Distinct().ToListAsync();
        foreach (string customer in checkingOut)
        {
            if (await holds.ReleaseForCustomerAsync(customer) is { } paying && paying.PickupDate == date)
            {
                problems.Add($"Order #{paying.Id} is being paid for right now. If it shows up in Orders, refund it there.");
            }
        }

        // Before the refunds, so one that turns out to be paid already is refunded with the rest.
        int cancelled = 0;
        string? note = reason.TrimToNull();
        foreach (CustomRequest request in await UnpaidQuotes(date).AsNoTracking().Include(r => r.Order).OrderBy(r => r.Id).ToListAsync())
        {
            if (!await quotes.CancelUnpaidAsync(request, CustomRequestStatuses.Declined))
            {
                if (await db.CustomRequests.AnyAsync(r => r.Id == request.Id && r.Status == CustomRequestStatuses.Quoted))
                {
                    problems.Add($"{request.Name}'s request is being paid for right now, so it was not cancelled. If it shows up in Orders, refund it there.");
                }

                continue;
            }

            cancelled++;
            await db.CustomRequests.Where(r => r.Id == request.Id).ExecuteUpdateAsync(s => s.SetProperty(r => r.OwnerResponse, note));
            if (!await notifications.SendCustomDeclinedToCustomerAsync(request.Id))
            {
                problems.Add($"{request.Name}'s unpaid request was cancelled, but the email didn't send. Please tell them yourself: {request.Email}");
            }
        }

        int refunded = 0;
        var notRefunded = new List<(int Id, string Why)>();
        // The newest first, because an earlier one can't go while a later one changed its offer.
        foreach (int id in await ToRefund(date).OrderByDescending(o => o.Id).Select(o => o.Id).ToListAsync())
        {
            RefundResult result = await refunds.RefundOrderAsync(id, StripeRefunds.ByOwner, reason);
            refunded += result.Succeeded ? 1 : 0;
            if (!result.Succeeded)
            {
                notRefunded.Add((id, result.Message));
            }
            else if (!result.CustomerTold)
            {
                problems.Add($"Order #{id} was refunded, but the email didn't send. Please tell them yourself.");
            }
        }

        problems.InsertRange(0, notRefunded.GroupBy(x => x.Why).Select(same =>
            $"{Format.Count(same.Count(), "order")} still {(same.Count() == 1 ? "needs" : "need")} a refund ({string.Join(", ", same.Select(x => "#" + x.Id))}). {same.Key}"));
        string done = (refunded == 0 ? string.Empty : $" {Format.Count(refunded, "payment")} {(refunded == 1 ? "was" : "were")} refunded.") +
                      (cancelled == 0 ? string.Empty : $" {cancelled} unpaid request{(cancelled == 1 ? " was" : "s were")} cancelled.");
        if (notRefunded.Count > 0)
        {
            // Not finished, so nothing on the page may look as if it were.
            TempData.Error($"{Format.LongDate(date)} is off the website, but it isn't finished. {string.Join(" ", problems)}{done} Choose \u201cCall it off\u201d again to retry.");
            return RedirectToPage();
        }

        TempData.Success($"{Format.LongDate(date)} is called off.{done}");
        if (problems.Count > 0)
        {
            TempData.Error(string.Join(" ", problems));
        }

        return RedirectToPage();
    }

    /// <summary>Why a day nobody has paid for yet still can't move or go: someone may be about to pay.</summary>
    internal static async Task<string?> WhyBusyAsync(StoreDbContext db, DateOnly date)
    {
        List<Order> open = await db.Orders.AsNoTracking()
            .Where(o => o.PickupDate == date && (o.PaymentStatus == PaymentStatuses.Pending || o.PaymentStatus == PaymentStatuses.Refunding))
            .ToListAsync();
        return open switch
        {
            [] => null,
            _ when open.Any(o => o.IsCustomOrder && o.PaymentStatus == PaymentStatuses.Pending) =>
                $"A request for {Format.LongDate(date)} is waiting for payment. Call the day off to cancel it, or change its price and day in Requests.",
            _ when open.Any(o => o.PaymentStatus == PaymentStatuses.Pending) =>
                $"Someone is paying for {Format.LongDate(date)} right now. Try again in {CheckoutHolds.HoldMinutes} minutes, or call the day off.",
            _ => $"A refund for {Format.LongDate(date)} is still going through. Try again in a few minutes."
        };
    }

    /// <summary>Custom orders with a price for this day that nobody has paid yet.</summary>
    private IQueryable<CustomRequest> UnpaidQuotes(DateOnly date) => db.CustomRequests.Where(r =>
        r.Status == CustomRequestStatuses.Quoted && r.Order!.PickupDate == date && r.Order.PaymentStatus == PaymentStatuses.Pending);

    private IQueryable<Order> ToRefund(DateOnly date) => db.Orders.ToHandOver().Where(o => o.PickupDate == date);

    public async Task<IActionResult> OnPostTogglePublishAsync(int id, bool? show = null)
    {
        PickupDay? day = await db.PickupDays.FindAsync(id);
        if (day is null)
        {
            return NotFound();
        }

        day.IsPublished = show ?? !day.IsPublished;
        await db.SaveChangesAsync();
        string message = !day.IsPublished ? $"{Format.LongDate(day.Date)} is hidden from the website."
            : await StatusNowAsync(db, calendar, day) is { } problem ? $"{Format.LongDate(day.Date)} is no longer hidden, but nobody can order for it yet: {problem}."
            : $"{Format.LongDate(day.Date)} is on the website now.";
        if (await announcements.SendAsync(day, SearchEngineController.Origin(Request)) is { } email)
        {
            message += " " + email.Words;
            if (email.IsProblem)
            {
                TempData.Error(message);
                return RedirectToPage();
            }
        }

        TempData.Success(message);
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostDeleteAsync(int id)
    {
        PickupDay? day = await db.PickupDays.Include(d => d.Items).FirstOrDefaultAsync(d => d.Id == id);
        if (day is null)
        {
            return NotFound();
        }

        bool hasPaidOrders = await db.Orders.AnyAsync(o =>
            o.PickupDate == day.Date && o.PaymentStatus == PaymentStatuses.Paid);
        if (hasPaidOrders)
        {
            TempData.Error($"{Format.LongDate(day.Date)} has paid orders, so it can't be deleted. Call it off instead, and everyone gets their money back.");
            return RedirectToPage();
        }

        if (await WhyBusyAsync(db, day.Date) is { } busy)
        {
            TempData.Error(busy);
            return RedirectToPage();
        }

        await announcements.ForgetAsync(id);
        foreach (EmailCampaign unfinished in await db.EmailCampaigns.Where(c => c.PickupDayId == id && c.Status != CampaignStatuses.Sent).ToListAsync())
        {
            unfinished.Status = CampaignStatuses.Stopped;
        }

        db.PickupDays.Remove(day);
        await db.SaveChangesAsync();
        TempData.Success($"Deleted {Format.LongDate(day.Date)}.");
        return RedirectToPage();
    }
}
