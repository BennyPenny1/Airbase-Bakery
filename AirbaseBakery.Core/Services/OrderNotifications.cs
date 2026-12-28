using System.Globalization;
using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Email;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Options;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.Core.Services;

public sealed record PromoEmailRecipient(string Email, string? Name, string? UnsubscribeToken = null);

/// <summary>How a promo mailing went; <paramref name="Error"/> is safe to show the owner.</summary>
public sealed record PromoEmailResult(int Sent, int Failed, string? Error, IReadOnlyList<string> Reached);

/// <summary>
/// Sends targeted bakery notifications:
/// - Owner: new custom bake / custom date requests, paid custom orders, and pickup-window closed baking summaries
///   (never spams the owner for every individual regular pickup order).
/// - Customers: pickup reminders, custom order quote approvals/declines, and refund confirmations.
/// </summary>
public class OrderNotifications(
    StoreDbContext db,
    IEmailDelivery email,
    IOptions<EmailOptions> options,
    TimeProvider clock,
    OrderConfirmationService confirmations,
    EmailBrand brand,
    PickupPlaces places,
    PhoneNotices phones,
    ILogger<OrderNotifications> logger)
{
    /// <summary>
    /// With this many requests unanswered, new ones stop sending email, so someone flooding the form can't use it to
    /// write to strangers or use up the day's email. The owner is told once that this has happened.
    /// </summary>
    private const int MostWaiting = 25;

    public async Task SendAsync(int orderId, CancellationToken cancellationToken = default)
    {
        Order order = await db.Orders.Include(x => x.Items).SingleAsync(x => x.Id == orderId, cancellationToken);
        if (order.PaymentStatus != PaymentStatuses.Paid || order.NotificationSentAt != null)
        {
            return;
        }

        order.NotificationAttempts++;
        OwnerNotice kind = order.IsCustomOrder ? OwnerNotices.CustomPaid : OwnerNotices.Order;
        if (order.NotificationAttempts == 1)
        {
            await phones.ToOwnerAsync(kind, new PhoneNotice(
                order.IsCustomOrder ? $"Request paid: order #{order.Id}" : $"New order #{order.Id}",
                $"{string.Join(", ", order.Items.Where(i => !i.IsOfferChange).Select(i => i.Line))}. Pickup {ShortDay(order.PickupDate)}.",
                "/Owner/Orders"));
        }

        if (!(await phones.ChoiceAsync(kind, cancellationToken)).Email)
        {
            order.NotificationSentAt = clock.GetUtcNow(); // Nothing left to tell them.
            order.NotificationError = null;
            await db.SaveChangesAsync(cancellationToken);
            return;
        }

        try
        {
            string? to = options.Value.Owner;
            if (string.IsNullOrWhiteSpace(to))
            {
                throw new EmailDeliveryException("Email:Owner is not set.");
            }

            await email.SendAsync(Compose(order, to), cancellationToken);
            order.NotificationSentAt = clock.GetUtcNow();
            order.NotificationError = null;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Notification failed for order {OrderId}", order.Id);
            order.NotificationError = EmailDeliveryException.From(ex).Message;
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>Notifies the owner immediately when a customer submits a Custom Bake or Custom Pickup Date request.</summary>
    public async Task<bool> SendCustomRequestSubmittedAsync(
        int customRequestId,
        string? adminUrl = null,
        CancellationToken cancellationToken = default)
    {
        CustomRequest? req = await db.CustomRequests.AsNoTracking()
            .FirstOrDefaultAsync(r => r.Id == customRequestId, cancellationToken);
        if (req is null)
        {
            return false;
        }

        int ahead = await WaitingBeforeAsync(customRequestId, cancellationToken);
        if (ahead >= MostWaiting)
        {
            return ahead == MostWaiting && await TellOwnerAsync(
                OwnerNotices.Request,
                "/Owner/CustomRequests",
                "Lots of requests are waiting",
                $"More than {MostWaiting} requests are waiting for you, so you won't hear about each new one until you catch up." +
                (string.IsNullOrWhiteSpace(adminUrl) ? string.Empty : $"\n\nAnswer them:\n{adminUrl}"),
                cancellationToken);
        }

        string kindLabel = req.RequestType switch
        {
            CustomRequestTypes.CustomDate => "private pickup request",
            CustomRequestTypes.CatalogRequest => "bake request",
            _ => "custom bake request"
        };
        var parts = new List<string>
        {
            $"New {kindLabel} from {req.Name} ({req.Email})",
            req.ApproximateDate is { } d ? $"Requested date: {d:dddd, MMMM d, yyyy}" : "Requested date: flexible",
            $"Details:\n{req.Description}"
        };
        if (!string.IsNullOrWhiteSpace(adminUrl))
        {
            parts.Add($"Set a price or ask a question:\n{adminUrl}");
        }

        await phones.ToOwnerAsync(
            OwnerNotices.Request, new PhoneNotice($"New {kindLabel}", $"{req.Name}: {req.Description}", "/Owner/CustomRequests"));
        if (!(await phones.ChoiceAsync(OwnerNotices.Request, cancellationToken)).Email)
        {
            return true;
        }

        string? ownerEmail = options.Value.Owner;
        if (string.IsNullOrWhiteSpace(ownerEmail))
        {
            return false;
        }

        try
        {
            await email.SendAsync(
                new EmailMessage(ownerEmail, $"New {kindLabel} from {req.Name}", string.Join("\n\n", parts)),
                cancellationToken);
            return true;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to notify owner of custom request {RequestId}", customRequestId);
            return false;
        }
    }

    /// <summary>Lets the customer know their request arrived, with a link to add to it.</summary>
    public async Task SendRequestReceivedAsync(CustomRequest request, string conversationUrl, CancellationToken cancellationToken = default)
    {
        if (await WaitingBeforeAsync(request.Id, cancellationToken) >= MostWaiting)
        {
            return;
        }

        try
        {
            await email.SendAsync(
                CustomerEmails.RequestReceived(request.Email, conversationUrl, await brand.GetLookAsync(cancellationToken)),
                cancellationToken);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not confirm custom request {RequestId} to the customer", request.Id);
        }
    }

    /// <summary>Counting only earlier ones gives each request its own place in line, even when several arrive at once.</summary>
    private Task<int> WaitingBeforeAsync(int requestId, CancellationToken cancellationToken) =>
        db.CustomRequests.CountAsync(r => r.Status == CustomRequestStatuses.New && r.Id < requestId, cancellationToken);

    /// <summary>Emails the customer when their custom bake or custom date request is approved with a fixed price to pay.</summary>
    public async Task<bool> SendCustomQuoteToCustomerAsync(
        int customRequestId,
        string quoteUrl,
        CancellationToken cancellationToken = default)
    {
        CustomRequest? req = await db.CustomRequests.AsNoTracking()
            .Include(r => r.Order)
            .ThenInclude(o => o!.Items)
            .FirstOrDefaultAsync(r => r.Id == customRequestId, cancellationToken);
        if (req?.Order is null || string.IsNullOrWhiteSpace(req.Email))
        {
            return false;
        }

        if (req.QuoteToken is { } token)
        {
            await phones.ToCustomerAsync(req.CustomerId, new PhoneNotice(
                "Your request has a price", $"Pickup {ShortDay(req.Order.PickupDate)}. Tap to see it and pay.", $"/CustomOrder/{Uri.EscapeDataString(token)}"));
        }

        try
        {
            await email.SendAsync(
                CustomerEmails.CustomOrderApproved(req, req.Order, quoteUrl, await brand.GetLookAsync(cancellationToken)),
                cancellationToken);
            return true;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to send custom quote email for request {RequestId}", customRequestId);
            return false;
        }
    }

    /// <summary>Emails the customer if the owner declines their custom request.</summary>
    public async Task<bool> SendCustomDeclinedToCustomerAsync(
        int customRequestId,
        CancellationToken cancellationToken = default)
    {
        CustomRequest? req = await db.CustomRequests.AsNoTracking()
            .FirstOrDefaultAsync(r => r.Id == customRequestId, cancellationToken);
        if (req is null || string.IsNullOrWhiteSpace(req.Email))
        {
            return false;
        }

        await phones.ToCustomerAsync(req.CustomerId, new PhoneNotice(
            "About your request", "Sorry, I can't make this one. Your email says more.", "/Messages"));

        try
        {
            await email.SendAsync(
                CustomerEmails.CustomOrderDeclined(req, await brand.GetLookAsync(cancellationToken)),
                cancellationToken);
            return true;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to send custom decline email for request {RequestId}", customRequestId);
            return false;
        }
    }

    /// <summary>Sends the owner ONE summary email when a pickup date's order window closes.</summary>
    public async Task<bool> SendPickupCutoffSummaryAsync(
        int pickupDayId,
        string? plannerUrl = null,
        CancellationToken cancellationToken = default)
    {
        PickupDay? day = await db.PickupDays
            .Include(d => d.Items)
            .ThenInclude(i => i.Product)
            .FirstOrDefaultAsync(d => d.Id == pickupDayId, cancellationToken);
        if (day is null || day.CutoffNotificationSentAt != null)
        {
            return false;
        }

        bool byEmail = (await phones.ChoiceAsync(OwnerNotices.Closed, cancellationToken)).Email;
        string? ownerEmail = options.Value.Owner;
        if (byEmail && string.IsNullOrWhiteSpace(ownerEmail))
        {
            return false;
        }

        if (await CountStillPayingAsync(day.Date, cancellationToken) > 0)
        {
            return false; // The timer sends it once they have paid or given up.
        }

        if (await db.Orders.AnyAsync(o => o.PickupDate == day.Date && o.PaymentStatus == PaymentStatuses.Refunding, cancellationToken))
        {
            return false; // Nor until it is clear whether these are still to be baked.
        }

        List<Order> paidOrders = await db.Orders.AsNoTracking()
            .Include(o => o.Items)
            .Where(o => o.PickupDate == day.Date && o.PaymentStatus == PaymentStatuses.Paid)
            .ToListAsync(cancellationToken);

        Dictionary<int, ProductType> types = await db.Products.AsNoTracking().ToDictionaryAsync(p => p.Id, p => p.Type, cancellationToken);
        string toBake = BakeCount.OfOrdered(paidOrders.SelectMany(o => o.Bakes), types);
        int count = Handover.Group(paidOrders).Count;
        var totals = paidOrders
            .SelectMany(o => o.Bakes)
            .GroupBy(i => i.ProductName)
            .Select(g => (Name: g.Key, Qty: g.Sum(x => x.Quantity)))
            .OrderByDescending(x => x.Qty)
            .ToList();

        var usd = CultureInfo.GetCultureInfo("en-US");
        long totalRevenue = paidOrders.Sum(o => o.KeptCents);
        var parts = new List<string>
        {
            $"Ordering is now closed for {day.Date:dddd, MMMM d, yyyy}" +
            (!string.IsNullOrWhiteSpace(day.Title) ? $" ({day.Title})" : string.Empty) + ".",
            $"Final count: {count} paid order{(count == 1 ? "" : "s")} · {toBake} · {(totalRevenue / 100m).ToString("C", usd)}"
        };
        if (totals.Count > 0)
        {
            parts.Add("To bake:\n" + string.Join("\n", totals.Select(t => $"- {t.Qty} x {t.Name}")));
        }

        List<string> gifts = paidOrders.Where(o => o.GiftName is not null).GroupBy(o => o.GiftName!).Select(g => $"- {g.Count()} x {g.Key}").ToList();
        if (gifts.Count > 0)
        {
            parts.Add("Free gifts to pack:\n" + string.Join("\n", gifts));
        }

        if (!string.IsNullOrWhiteSpace(plannerUrl))
        {
            parts.Add($"Open your Bake Planner & shopping list:\n{plannerUrl}");
        }

        try
        {
            if (byEmail)
            {
                await email.SendAsync(
                    new EmailMessage(ownerEmail!, $"Orders closed for {day.Date:MMMM d} — final bake counts ready", string.Join("\n\n", parts)) { OnlyOnce = $"closed-{day.Id}" },
                    cancellationToken);
            }

            day.CutoffNotificationSentAt = clock.GetUtcNow();
            await db.SaveChangesAsync(cancellationToken);
            // Only now, or an email that keeps failing would ring the phone each time it is tried again.
            await phones.ToOwnerAsync(OwnerNotices.Closed, new PhoneNotice(
                $"Orders closed for {ShortDay(day.Date)}",
                count == 0 ? "Nobody ordered, so there's nothing to bake." : $"{count} {(count == 1 ? "order" : "orders")}, {toBake} to bake.",
                $"/Owner/Planner?pickupDayId={day.Id}"));
            return true;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to send pickup cutoff summary for PickupDay {PickupDayId}", pickupDayId);
            return false;
        }
    }

    /// <summary>
    /// Customers on the payment page for a date. A payment a bank takes days over doesn't count, so it can't hold
    /// everything up.
    /// </summary>
    public async Task<int> CountStillPayingAsync(DateOnly date, CancellationToken cancellationToken = default)
    {
        DateTimeOffset recent = clock.GetUtcNow() - 4 * CheckoutHolds.HoldTime;
        List<DateTimeOffset> started = await db.Orders
            .Where(o => o.PickupDate == date && o.PaymentStatus == PaymentStatuses.Pending && !o.IsCustomOrder)
            .Select(o => o.CreatedAt)
            .ToListAsync(cancellationToken);
        return started.Count(s => s > recent);
    }

    /// <summary>Tells the owner something changed that affects what they bake.</summary>
    /// <param name="path">The page a notification on their phone opens.</param>
    /// <returns>False only when an email they want couldn't be sent.</returns>
    public async Task<bool> TellOwnerAsync(
        OwnerNotice kind, string path, string subject, string message, CancellationToken cancellationToken = default)
    {
        // The tag keeps a second try from ringing up a second notification.
        await phones.ToOwnerAsync(kind, new PhoneNotice(subject, message.Split("\n\n")[0], path, subject));
        if (!(await phones.ChoiceAsync(kind, cancellationToken)).Email)
        {
            return true;
        }

        if (string.IsNullOrWhiteSpace(options.Value.Owner))
        {
            return false;
        }

        try
        {
            await email.SendAsync(new EmailMessage(options.Value.Owner, subject, message), cancellationToken);
            return true;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not email the owner"); // subjects can hold a customer's name
            return false;
        }
    }

    /// <summary>A cancellation was promised, but the card company refused it. Both sides hear that the order still stands.</summary>
    public async Task SendRefundRefusedAsync(int orderId, CancellationToken cancellationToken = default)
    {
        Order? order = await db.Orders.AsNoTracking().Include(o => o.Items).FirstOrDefaultAsync(o => o.Id == orderId, cancellationToken);
        if (order is null)
        {
            return;
        }

        bool told = false;
        (string? customerEmail, _, _) = await ResolveCustomerAsync(order, cancellationToken);
        if (!string.IsNullOrWhiteSpace(customerEmail))
        {
            try
            {
                await email.SendAsync(CustomerEmails.RefundRefused(order, customerEmail, await brand.GetLookAsync(cancellationToken)), cancellationToken);
                told = true;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Failed to tell the customer that the refund of order {OrderId} was refused", orderId);
            }
        }

        await phones.ToCustomerAsync(order.CustomerId, new PhoneNotice(
            "Your refund didn't go through", $"Order #{order.Id} still stands for now. Your email says more.", Order.PassPath(order.Id, null)));
        await TellOwnerAsync(
            OwnerNotices.Payment,
            "/Owner/Orders",
            $"Order #{order.Id}: the customer cancelled, but the refund failed",
            $"The customer cancelled order #{order.Id} for {order.PickupDate:dddd, MMMM d}, but Stripe refused the refund. It is still a paid order. " +
            "Try the refund again on the Orders page, or send the money another way. " +
            (told ? "The customer has been told that you'll sort it out." : "The customer doesn't know yet, so please tell them."),
            cancellationToken);
    }

    /// <summary>Emails the customer when their order is refunded.</summary>
    public async Task<bool> SendRefundConfirmationAsync(int orderId, long sentBack, CancellationToken cancellationToken = default)
    {
        Order? order = await db.Orders.AsNoTracking()
            .Include(o => o.Items)
            .FirstOrDefaultAsync(o => o.Id == orderId, cancellationToken);
        if (order is null)
        {
            return false;
        }

        (string? customerEmail, _, _) = await ResolveCustomerAsync(order, cancellationToken);
        if (string.IsNullOrWhiteSpace(customerEmail))
        {
            return false;
        }

        try
        {
            await email.SendAsync(
                CustomerEmails.Refunded(order, sentBack, customerEmail, await brand.GetLookAsync(cancellationToken)) with { OnlyOnce = $"refund-{order.Id}" },
                cancellationToken);
            await phones.ToCustomerAsync(order.CustomerId, new PhoneNotice(
                sentBack == 0 ? "Your order is cancelled" : "Your refund is on its way",
                order.TotalCents == 0 ? $"Order #{order.Id} was free, so there's nothing to pay back." :
                sentBack == 0 ? $"Your bank already gave you the money back for order #{order.Id}." : $"{(sentBack / 100m).ToString("C", CultureInfo.GetCultureInfo("en-US"))} for order #{order.Id}.", Order.PassPath(order.Id, null), $"refund-{order.Id}"));
            return true;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to send refund confirmation for order {OrderId}", orderId);
            return false;
        }
    }

    /// <summary>Emails everyone still to collect on a day whose hours, place or instructions changed.</summary>
    /// <returns>How many were told, out of how many.</returns>
    public async Task<(int Told, int Orders)> SendPickupChangedAsync(DateOnly date, CancellationToken cancellationToken = default)
    {
        List<Order> orders = await db.Orders
            .Where(o => o.PickupDate == date && o.PaymentStatus == PaymentStatuses.Paid && FulfillmentStatuses.Open.Contains(o.FulfillmentStatus))
            // A custom order with its own time and place isn't affected.
            .Where(o => !db.CustomRequests.Any(r => r.Id == o.CustomRequestId && r.ApprovedPickupWindow != null && r.ApprovedPickupWindow != "" && r.ApprovedPickupLocation != null && r.ApprovedPickupLocation != ""))
            .ToListAsync(cancellationToken);
        EmailLook look = await brand.GetLookAsync(cancellationToken);
        var messages = new List<EmailMessage>();
        foreach (Order order in orders)
        {
            (string? customerEmail, _, _) = await ResolveCustomerAsync(order, cancellationToken);
            if (!string.IsNullOrWhiteSpace(customerEmail))
            {
                messages.Add(CustomerEmails.PickupChanged(order, customerEmail, await places.FindAsync(order, cancellationToken), look));
            }
        }

        await phones.ToOrdersAsync(orders.Select(o => o.Id).ToList(), new PhoneNotice(
            "Your pickup details changed", $"{ShortDay(date)}. Tap to see the new details.", "/Orders", $"pickup-{date:yyyy-MM-dd}"));

        if (messages.Count == 0)
        {
            return (0, orders.Count);
        }

        IReadOnlyList<EmailDeliveryException?> failures = await email.SendAllAsync(messages, cancellationToken);
        foreach (EmailDeliveryException failure in failures.OfType<EmailDeliveryException>())
        {
            logger.LogError(failure, "A pickup change email for {Date} could not be sent", date);
        }

        return (failures.Count(f => f is null), orders.Count);
    }

    /// <summary>Reminds a customer that their pickup is coming up. Returns true if the email went out.</summary>
    public async Task<bool> SendPickupReminderAsync(int orderId, int daysBefore, string? origin, CancellationToken cancellationToken = default)
    {
        if (email is UnconfiguredEmailDelivery)
        {
            return false;
        }

        Order? order = await db.Orders.AsNoTracking()
            .Include(o => o.Items)
            .FirstOrDefaultAsync(o => o.Id == orderId && o.PaymentStatus == PaymentStatuses.Paid, cancellationToken);
        if (order is null)
        {
            return false;
        }

        order = Handover.Merge(await Handover.WithAsync(db, order, cancellationToken));
        (string? customerEmail, _, string? guestPath) = await ResolveCustomerAsync(order, cancellationToken);
        if (string.IsNullOrWhiteSpace(customerEmail))
        {
            return false;
        }

        string? site = string.IsNullOrWhiteSpace(origin) ? null : origin.TrimEnd('/');
        try
        {
            await email.SendAsync(
                CustomerEmails.PickupReminder(
                    order,
                    customerEmail,
                    daysBefore,
                    site is null ? null : site + (guestPath ?? Order.PassPath(order.Id, null)),
                    site is null || guestPath is not null ? null : site + CustomerEmails.ReminderSettingsPath,
                    await places.FindAsync(order, cancellationToken),
                    await brand.GetLookAsync(cancellationToken)) with { OnlyOnce = $"reminder-{order.Id}-{order.PickupDate:yyyyMMdd}-{daysBefore}" },
                cancellationToken);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Failed to send the pickup reminder for order {OrderId}", order.Id);
            return false;
        }

        await phones.ToCustomerAsync(order.CustomerId, new PhoneNotice(
            CustomerEmails.ReminderTitle(order, daysBefore), $"Order #{order.Id}. Tap to see where and when.", Order.PassPath(order.Id, null), $"reminder-{order.Id}"));
        return true;
    }

    /// <summary>Emails the customer their official, tamper-proof order confirmation with verification code.</summary>
    public async Task<bool> SendCustomerOrderConfirmationAsync(
        int orderId,
        string? baseOrigin = null,
        CancellationToken cancellationToken = default)
    {
        Order? order = await db.Orders
            .Include(x => x.Items)
            .FirstOrDefaultAsync(x => x.Id == orderId && x.PaymentStatus == PaymentStatuses.Paid, cancellationToken);
        if (order is null || order.CustomerConfirmationSentAt != null)
        {
            return false;
        }

        (string? customerEmail, string? customerName, string? guestPath) = await ResolveCustomerAsync(order, cancellationToken);
        if (string.IsNullOrWhiteSpace(customerEmail))
        {
            return false;
        }

        Order first = (await Handover.WithAsync(db, order, cancellationToken))[0];
        string code = await confirmations.EnsureConfirmationCodeAsync(first, cancellationToken);
        string? confirmationUrl = string.IsNullOrWhiteSpace(baseOrigin)
            ? null
            : baseOrigin.TrimEnd('/') + (guestPath ?? Order.PassPath(order.Id, null));

        try
        {
            await email.SendAsync(
                CustomerEmails.OrderConfirmed(
                    order,
                    customerEmail,
                    customerName,
                    code,
                    confirmationUrl,
                    await places.FindAsync(order, cancellationToken),
                    await brand.GetLookAsync(cancellationToken),
                    await Loyalty.EarnedAsync(db, order.Id, cancellationToken),
                    first.Id == order.Id ? null : first.Id) with { OnlyOnce = $"confirmed-{order.Id}" },
                cancellationToken);
            order.CustomerConfirmationSentAt = clock.GetUtcNow();
            await db.SaveChangesAsync(cancellationToken);
            await phones.ToCustomerAsync(order.CustomerId, new PhoneNotice(
                "Your order is confirmed", $"Order #{order.Id}. Pickup {ShortDay(order.PickupDate)}.", Order.PassPath(order.Id, null), $"confirmed-{order.Id}"));
            return true;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to send customer order confirmation for order {OrderId}", order.Id);
            return false;
        }
    }

    /// <summary>Re-sends order confirmations that failed (e.g. an email outage) for pickups that haven't happened yet.</summary>
    public async Task RetryUnsentConfirmationsAsync(
        DateOnly today,
        string? baseOrigin,
        CancellationToken cancellationToken = default)
    {
        if (email is UnconfiguredEmailDelivery)
        {
            return;
        }

        List<int> unsent = await db.Orders.AsNoTracking()
            .Where(o => o.PaymentStatus == PaymentStatuses.Paid &&
                        o.CustomerConfirmationSentAt == null &&
                        o.PickupDate >= today)
            .OrderBy(o => o.Id)
            .Select(o => o.Id)
            .Take(50)
            .ToListAsync(cancellationToken);
        foreach (int id in unsent)
        {
            await SendCustomerOrderConfirmationAsync(id, baseOrigin, cancellationToken);
        }

        List<int> untold = await db.Orders.AsNoTracking()
            .Where(o => o.PaymentStatus == PaymentStatuses.Paid && o.IsCustomOrder && o.NotificationSentAt == null && o.PickupDate >= today)
            .OrderBy(o => o.Id)
            .Select(o => o.Id)
            .Take(50)
            .ToListAsync(cancellationToken);
        foreach (int id in untold)
        {
            await SendAsync(id, cancellationToken);
        }
    }

    /// <summary>Finds who to email. Guests have no account: their order or custom request holds the details, and they get a private link.</summary>
    private async Task<(string? Email, string? Name, string? GuestPath)> ResolveCustomerAsync(
        Order order,
        CancellationToken cancellationToken)
    {
        string? accountEmail = await db.Users.AsNoTracking()
            .Where(u => u.Id == order.CustomerId)
            .Select(u => u.Email)
            .FirstOrDefaultAsync(cancellationToken);
        if (!string.IsNullOrWhiteSpace(accountEmail))
        {
            string? name = await db.CustomerProfiles.AsNoTracking()
                .Where(p => p.UserId == order.CustomerId)
                .Select(p => p.FullName)
                .FirstOrDefaultAsync(cancellationToken);
            return (accountEmail, name, null);
        }

        if (order.GuestEmail is not null)
        {
            return (order.GuestEmail, order.GuestName, Order.PassPath(order.Id, order.GuestKey));
        }

        var guest = order.CustomRequestId is { } requestId
            ? await db.CustomRequests.AsNoTracking()
                .Where(r => r.Id == requestId)
                .Select(r => new { r.Email, r.Name, r.QuoteToken })
                .FirstOrDefaultAsync(cancellationToken)
            : null;
        return (guest?.Email, guest?.Name, guest?.QuoteToken is { } token ? $"/CustomOrder/{Uri.EscapeDataString(token)}" : null);
    }

    /// <summary>Sends a promo code email. Recipients with an unsubscribe token get a one-click opt-out link.</summary>
    public async Task<PromoEmailResult> SendPromoEmailAsync(
        PromoCode promo,
        IReadOnlyList<PromoEmailRecipient> recipients,
        string subject,
        string bodyTemplate,
        string siteOrigin,
        CancellationToken cancellationToken = default)
    {
        string origin = siteOrigin.TrimEnd('/');
        EmailLook look = await brand.GetLookAsync(cancellationToken);
        List<Product> bakes = promo.BakeIds.Count == 0 ? [] : await db.Products.AsNoTracking().Where(p => promo.BakeIds.Contains(p.Id)).ToListAsync(cancellationToken);
        List<EmailMessage> messages = recipients
            .Where(r => !string.IsNullOrWhiteSpace(r.Email))
            .DistinctBy(r => r.Email, StringComparer.OrdinalIgnoreCase)
            .Select(r => CustomerEmails.Promo(promo, bakes, r, subject, bodyTemplate, origin, look))
            .ToList();

        IReadOnlyList<EmailDeliveryException?> failures = await email.SendAllAsync(messages, cancellationToken);
        foreach (EmailDeliveryException? failure in failures)
        {
            if (failure is not null)
            {
                logger.LogWarning(failure, "Failed to send a promo email for {PromoCode}", promo.Code);
            }
        }

        int failed = failures.Count(f => f is not null);
        List<EmailMessage> reached = messages.Zip(failures).Where(x => x.Second is null).Select(x => x.First).ToList();
        if (reached.Count > 0)
        {
            await phones.ToCustomersAsync(new PhoneNotice("A special offer for you", CustomerEmails.PromoSummary(promo, bakes), "/Catalog"), reached.Select(m => m.To).ToList());
        }

        return new PromoEmailResult(messages.Count - failed, failed, failures.FirstOrDefault(f => f is not null)?.Message, reached.Select(m => m.To).ToList());
    }

    private static string ShortDay(DateOnly date) => date.ToString("dddd, MMMM d", CultureInfo.GetCultureInfo("en-US"));

    private static EmailMessage Compose(Order order, string to)
    {
        var usd = CultureInfo.GetCultureInfo("en-US");
        IEnumerable<string> lines = order.Items.Select(x =>
        {
            long lineTotal = x.GetLineTotalCents();
            return x.IsOfferChange ? $"{x.ProductName} — {(lineTotal / 100m).ToString("C", usd)}" : lineTotal != (long)x.UnitPriceCents * x.Quantity
                ? $"{x.Quantity} x {x.ProductName} — {(lineTotal / 100m).ToString("C", usd)}"
                : $"{x.Quantity} x {x.ProductName} @ {(x.UnitPriceCents / 100m).ToString("C", usd)}";
        });
        var parts = new List<string>
        {
            $"Pickup: {order.PickupDate.ToString("dddd, MMMM d, yyyy", System.Globalization.CultureInfo.GetCultureInfo("en-US"))}",
            string.Join("\n", lines)
        };
        if (order.GiftName is not null)
        {
            parts.Add($"Pack a free gift: {order.GiftName}");
        }

        if (order.DiscountCents > 0)
        {
            parts.Add($"{order.PromoLabel}: -{(order.DiscountCents / 100m).ToString("C", usd)}");
        }

        parts.Add($"Total: {(order.TotalCents / 100m).ToString("C", usd)}");
        if (order.AllNotes is { } notes)
        {
            parts.Add($"Customer notes:\n{notes}");
        }

        string subject = order.IsCustomOrder
            ? $"Request paid: order #{order.Id} — ready to bake!"
            : $"Paid pickup order #{order.Id}";
        return new EmailMessage(to, subject, string.Join("\n\n", parts));
    }
}
