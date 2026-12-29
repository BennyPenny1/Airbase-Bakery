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
                $"{string.Join(", ", order.Items.Where(i => !i.IsOfferChange).Select(i => i.Line))}. Pickup {Format.WeekdayAndDay(order.PickupDate)}.",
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
        if (ahead >= OwnerNotices.MostWaiting)
        {
            return ahead == OwnerNotices.MostWaiting && await TellOwnerAsync(
                OwnerNotices.Request,
                "/Owner/CustomRequests",
                "Lots of requests are waiting",
                $"More than {OwnerNotices.MostWaiting} requests are waiting for you, so you won't hear about each new one until you catch up." +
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
            req.ApproximateDate is { } d ? $"Requested date: {Format.LongDate(d)}" : "Requested date: flexible",
            $"Details:\n{req.Description}"
        };
        if (!string.IsNullOrWhiteSpace(adminUrl))
        {
            parts.Add($"Set a price or ask a question:\n{adminUrl}");
        }

        return await TellOwnerAsync(
            OwnerNotices.Request,
            $"New {kindLabel} from {req.Name}",
            string.Join("\n\n", parts),
            new PhoneNotice($"New {kindLabel}", $"{req.Name}: {req.Description}", "/Owner/CustomRequests"),
            cancellationToken);
    }

    /// <summary>Lets the customer know their request arrived, with a link to add to it.</summary>
    public async Task SendRequestReceivedAsync(CustomRequest request, string conversationUrl, CancellationToken cancellationToken = default)
    {
        if (await WaitingBeforeAsync(request.Id, cancellationToken) >= OwnerNotices.MostWaiting)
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

        if (req.QuoteToken is { } token && (req.AlsoPhones || !req.MadeByOwner))
        {
            await phones.ToCustomerAsync(req.CustomerId, QuoteNotice(req, req.Order.PickupDate, CustomRequest.PayPath(token)));
        }

        try
        {
            await email.SendAsync(
                CustomerEmails.CustomOrderApproved(req, req.Order, quoteUrl, await places.FindAsync(req.Order, cancellationToken), await brand.GetLookAsync(cancellationToken)),
                cancellationToken);
            return true;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to send custom quote email for request {RequestId}", customRequestId);
            return false;
        }
    }

    private static PhoneNotice QuoteNotice(CustomRequest request, DateOnly pickup, string path) => new(
        request.PhoneTitle ?? (request.MadeByOwner ? request.EmailHeadline ?? PrivatePickupInvite.Headline : "Your request has a price"),
        request.PhoneText ?? $"Pickup {Format.WeekdayAndDay(pickup)}. Tap to see it and pay.",
        path);

    /// <summary>What a customer gets about a private pickup the owner is making. It isn't saved yet, so its place comes with it.</summary>
    public async Task<EmailPreview> PreviewPrivatePickupAsync(CustomRequest request, Order order, string siteOrigin, CancellationToken cancellationToken = default)
    {
        PickupPlace usual = await places.FindAsync(order, cancellationToken);
        bool elsewhere = !string.IsNullOrWhiteSpace(request.ApprovedPickupLocation);
        var place = new PickupPlace(
            request.ApprovedPickupWindow ?? usual.Hours,
            elsewhere ? request.ApprovedPickupLocation : usual.Where,
            request.ApprovedPickupInstructions ?? (elsewhere ? null : usual.Instructions));
        EmailLook look = await brand.GetLookAsync(cancellationToken) with { LogoUrl = EmailBrand.LogoPath };
        string html = CustomerEmails.CustomOrderApproved(request, order, siteOrigin.TrimEnd('/') + "/Orders", place, look).Html!;
        PhoneNotice notice = QuoteNotice(request, order.PickupDate, "/Orders");
        (request.PhoneTitle, request.PhoneText) = (null, null);
        return EmailPreview.Of(html, notice, QuoteNotice(request, order.PickupDate, "/Orders"));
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

        long totalRevenue = paidOrders.Sum(o => o.KeptCents);
        var parts = new List<string>
        {
            $"Ordering is now closed for {Format.LongDate(day.Date)}" +
            (!string.IsNullOrWhiteSpace(day.Title) ? $" ({day.Title})" : string.Empty) + ".",
            $"Final count: {count} paid order{(count == 1 ? "" : "s")} · {toBake} · {Format.Money(totalRevenue)}"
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
            parts.Add($"Open your bake list and shopping list:\n{plannerUrl}");
        }

        try
        {
            if (byEmail)
            {
                await email.SendAsync(
                    new EmailMessage(ownerEmail!, $"Orders closed for {Format.MonthDay(day.Date)} — final bake counts ready", string.Join("\n\n", parts)) { OnlyOnce = $"closed-{day.Id}" },
                    cancellationToken);
            }

            day.CutoffNotificationSentAt = clock.GetUtcNow();
            await db.SaveChangesAsync(cancellationToken);
            // Only now, or an email that keeps failing would ring the phone each time it is tried again.
            await phones.ToOwnerAsync(OwnerNotices.Closed, new PhoneNotice(
                $"Orders closed for {Format.WeekdayAndDay(day.Date)}",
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
    public Task<bool> TellOwnerAsync(
        OwnerNotice kind, string path, string subject, string message, CancellationToken cancellationToken = default) =>
        // The tag keeps a second try from ringing up a second notification.
        TellOwnerAsync(kind, subject, message, new PhoneNotice(subject, message.Split("\n\n")[0], path, subject), cancellationToken);

    private async Task<bool> TellOwnerAsync(OwnerNotice kind, string subject, string message, PhoneNotice notice, CancellationToken cancellationToken)
    {
        await phones.ToOwnerAsync(kind, notice);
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
        string? customerEmail = (await ResolveCustomerAsync(order, cancellationToken)).Email;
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
            $"The customer cancelled order #{order.Id} for {Format.WeekdayAndDay(order.PickupDate)}, but Stripe refused the refund. It is still a paid order. " +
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

        // Before the email, so they hear about it even if that can't be sent.
        await phones.ToCustomerAsync(order.CustomerId, new PhoneNotice(
            sentBack == 0 ? "Your order is cancelled" : "Your refund is on its way",
            order.TotalCents == 0 ? $"Order #{order.Id} was free, so there's nothing to pay back." :
            sentBack == 0 ? $"Your bank already gave you the money back for order #{order.Id}." : $"{Format.Money(sentBack)} for order #{order.Id}.", Order.PassPath(order.Id, null), $"refund-{order.Id}"));

        string? customerEmail = (await ResolveCustomerAsync(order, cancellationToken)).Email;
        if (string.IsNullOrWhiteSpace(customerEmail))
        {
            return false;
        }

        try
        {
            await email.SendAsync(
                CustomerEmails.Refunded(order, sentBack, customerEmail, await brand.GetLookAsync(cancellationToken)) with { OnlyOnce = $"refund-{order.Id}" },
                cancellationToken);
            return true;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to send refund confirmation for order {OrderId}", orderId);
            return false;
        }
    }

    /// <summary>What is still to be handed over at a day's own time or place, so a change to those matters. What someone picks up at once is one entry.</summary>
    public async Task<List<List<Order>>> AffectedByPickupChangeAsync(DateOnly date, CancellationToken cancellationToken = default) =>
        Handover.Group(await db.Orders.AsNoTracking()
            .ToHandOver().Where(o => o.PickupDate == date)
            // A custom order with its own time and place isn't affected.
            .Where(o => !db.CustomRequests.Any(r => r.Id == o.CustomRequestId && r.ApprovedPickupWindow != null && r.ApprovedPickupWindow != "" && r.ApprovedPickupLocation != null && r.ApprovedPickupLocation != ""))
            .ToListAsync(cancellationToken));

    /// <summary>Emails everyone still to collect on a day whose hours, place or instructions changed.</summary>
    /// <returns>How many were told, out of how many.</returns>
    public async Task<(int Told, int Customers)> SendPickupChangedAsync(DateOnly date, CancellationToken cancellationToken = default)
    {
        List<List<Order>> affected = await AffectedByPickupChangeAsync(date, cancellationToken);
        EmailLook look = await brand.GetLookAsync(cancellationToken);
        var messages = new List<EmailMessage>();
        foreach (Order order in affected.Select(together => together[0]))
        {
            string? customerEmail = (await ResolveCustomerAsync(order, cancellationToken)).Email;
            if (!string.IsNullOrWhiteSpace(customerEmail))
            {
                messages.Add(CustomerEmails.PickupChanged(order, customerEmail, await places.FindAsync(order, cancellationToken), look));
            }
        }

        await phones.ToOrdersAsync(affected.SelectMany(together => together).Select(o => o.Id).ToList(), new PhoneNotice(
            "Your pickup details changed", $"{Format.WeekdayAndDay(date)}. Tap to see the new details.", "/Orders", $"pickup-{date:yyyy-MM-dd}"));

        if (messages.Count == 0)
        {
            return (0, affected.Count);
        }

        IReadOnlyList<EmailDeliveryException?> failures = await email.SendAllAsync(messages, cancellationToken);
        foreach (EmailDeliveryException failure in failures.OfType<EmailDeliveryException>())
        {
            logger.LogError(failure, "A pickup change email for {Date} could not be sent", date);
        }

        return (failures.Count(f => f is null), affected.Count);
    }

    /// <summary>
    /// Reminds a customer that their pickup is coming up, the way they chose. One for the phone that reaches none is emailed
    /// instead, because phones drop off by themselves. Returns true if it went out.
    /// </summary>
    public async Task<bool> SendPickupReminderAsync(int orderId, ReminderTime time, string? origin, PickupReminderChoice choice, CancellationToken cancellationToken = default)
    {
        int daysBefore = time.DaysBefore;
        Order? order = await db.Orders.AsNoTracking()
            .Include(o => o.Items)
            .FirstOrDefaultAsync(o => o.Id == orderId && o.PaymentStatus == PaymentStatuses.Paid, cancellationToken);
        if (order is null)
        {
            return false;
        }

        order = Handover.Merge(await Handover.WithAsync(db, order, cancellationToken));
        (_, string? customerEmail, string? guestPath) = await ResolveCustomerAsync(order, cancellationToken);
        if (string.IsNullOrWhiteSpace(customerEmail))
        {
            return false;
        }

        var onPhone = new PhoneNotice(
            CustomerEmails.ReminderTitle(order, daysBefore), $"Order #{order.Id}. Tap to see where and when.", Order.PassPath(order.Id, null), $"reminder-{order.Id}");
        async Task<bool> ReachesPhoneAsync() => choice.ByPhone && await phones.ToCustomerAsync(order.CustomerId, onPhone) > 0;
        if (!choice.ByEmail && await ReachesPhoneAsync())
        {
            return true;
        }

        if (email is UnconfiguredEmailDelivery)
        {
            return choice.ByEmail && await ReachesPhoneAsync();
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
                    await brand.GetLookAsync(cancellationToken)) with { OnlyOnce = $"reminder-{order.Id}-{order.PickupDate:yyyyMMdd}-{daysBefore}-{time.Minutes}" },
                cancellationToken);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Failed to send the pickup reminder for order {OrderId}", order.Id);
            return choice.ByEmail && await ReachesPhoneAsync(); // they have been told, so it isn't tried again
        }

        if (choice.ByEmail)
        {
            await ReachesPhoneAsync();
        }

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

        (string? customerName, string? customerEmail, string? guestPath) = await ResolveCustomerAsync(order, cancellationToken);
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
                "Your order is confirmed", $"Order #{order.Id}. Pickup {Format.WeekdayAndDay(order.PickupDate)}.", Order.PassPath(order.Id, null), $"confirmed-{order.Id}"));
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
            .ToHandOver().Where(o => o.CustomerConfirmationSentAt == null && o.PickupDate >= today)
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
    private async Task<(string? Name, string? Email, string? GuestPath)> ResolveCustomerAsync(Order order, CancellationToken cancellationToken)
    {
        (OrderCustomer customer, string? guestPath) = (await new OrderCustomers(db).FindWithLinksAsync([order], cancellationToken))[order.Id];
        return (customer.Name, customer.Email, guestPath);
    }

    private static PhoneNotice PromoNotice(PromoCode promo, List<Product> bakes) => new(
        promo.PhoneTitle is { } title ? CustomerEmails.FillPromo(title, promo, bakes) : CustomerEmails.PromoHeading(promo, bakes),
        promo.PhoneText is { } text ? CustomerEmails.FillPromo(text, promo, bakes) : CustomerEmails.PromoSummary(promo, bakes),
        "/Catalog");

    /// <summary>A promo as customers will get it, by email and on a phone.</summary>
    public async Task<EmailPreview> PreviewPromoAsync(PromoCode promo, string subject, string body, string siteOrigin, CancellationToken cancellationToken = default)
    {
        List<Product> bakes = await db.Products.AsNoTracking().Where(p => promo.BakeIds.Contains(p.Id)).ToListAsync(cancellationToken);
        EmailLook look = await brand.GetLookAsync(cancellationToken) with { LogoUrl = EmailBrand.LogoPath };
        string html = CustomerEmails.Promo(promo, bakes, new PromoEmailRecipient(string.Empty, "Alex", "preview"), subject, body, siteOrigin.TrimEnd('/'), look).Html!;
        PhoneNotice notice = PromoNotice(promo, bakes);
        (promo.PhoneTitle, promo.PhoneText) = (null, null);
        return EmailPreview.Of(html, notice, PromoNotice(promo, bakes));
    }

    /// <summary>Shows a promo for everyone on the phones that want news, whether or not their owners also get it by email.</summary>
    /// <returns>How many people it reached.</returns>
    public async Task<int> ShowPromoOnPhonesAsync(PromoCode promo) =>
        await phones.ToCustomersAsync(PromoNotice(promo, promo.BakeIds.Count == 0 ? [] : await db.Products.AsNoTracking().Where(p => promo.BakeIds.Contains(p.Id)).ToListAsync()));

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
        if (reached.Count > 0 && promo is { IsRestrictedToRecipients: true, AlsoPhones: true })
        {
            await phones.ToCustomersAsync(PromoNotice(promo, bakes), reached.Select(m => m.To).ToList(), evenWithoutNews: true);
        }

        return new PromoEmailResult(messages.Count - failed, failed, failures.FirstOrDefault(f => f is not null)?.Message, reached.Select(m => m.To).ToList());
    }

    private static EmailMessage Compose(Order order, string to)
    {
        IEnumerable<string> lines = order.Items.Select(x =>
        {
            long lineTotal = x.GetLineTotalCents();
            return x.IsOfferChange ? $"{x.ProductName} — {Format.Money(lineTotal)}" : lineTotal != (long)x.UnitPriceCents * x.Quantity
                ? $"{x.Quantity} x {x.ProductName} — {Format.Money(lineTotal)}"
                : $"{x.Quantity} x {x.ProductName} @ {Format.Money(x.UnitPriceCents)}";
        });
        var parts = new List<string>
        {
            $"Pickup: {Format.LongDate(order.PickupDate)}",
            string.Join("\n", lines)
        };
        if (order.GiftName is not null)
        {
            parts.Add($"Pack a free gift: {order.GiftName}");
        }

        if (order.DiscountCents > 0)
        {
            parts.Add($"{order.PromoLabel}: -{Format.Money(order.DiscountCents)}");
        }

        parts.Add($"Total: {Format.Money(order.TotalCents)}");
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
