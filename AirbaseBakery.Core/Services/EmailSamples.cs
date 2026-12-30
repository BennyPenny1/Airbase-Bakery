using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Email;
using AirbaseBakery.Core.Models;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.Core.Services;

/// <summary>A customer email the owner can send to themself. <paramref name="When"/> says when customers get the real one.</summary>
public sealed record EmailSample(string Key, string Name, string When);

/// <summary>
/// Sends the owner a copy of each customer email, filled with made-up order details. It uses the same code as the real
/// emails, with the saved logo, and touches no orders, customers or promo codes.
/// </summary>
public sealed class EmailSamples(IEmailDelivery email, EmailBrand brand, StoreCalendar calendar, ILogger<EmailSamples> logger)
{
    private const string SamplePath = "/Orders";
    private static readonly PickupPlace SamplePlace = new("9:00–11:00 AM", "Your pickup spot", "Your directions for the day, such as where to park.",
        "Cancel by the last day to cancel for a full refund. After that, all orders are final.");

    public static readonly IReadOnlyList<EmailSample> All =
    [
        // Those whose words she can change here first, in the order a customer would get them.
        new("order-confirmed", "Order confirmed", "Right after a customer pays"),
        new("reminder", "Pickup reminder", "The day before pickup at 6 PM, or when the customer chose"),
        new("pickup-changed", "Pickup details changed", "When you change the hours, place or directions of a date and choose to tell them"),
        new("message", "Message from you", "When you write to a customer"),
        new("request-received", "Request received", "Right after someone sends a request"),
        new("custom-approved", "Request approved", "When you approve a request and set its price"),
        new("custom-declined", "Request declined", "When you decline a request"),
        new("refund", "Refund", "When you or a customer cancels a paid order"),
        new("cancelled-free", "Order cancelled, it was free", "When you or a customer cancels an order that cost nothing"),
        new("cancelled", "Order cancelled, bank paid it back", "When a paid order is cancelled and the customer's bank already gave the money back"),
        new("refund-refused", "Refund didn't go through", "When a customer cancels but the refund fails"),
        new("announcement", "Pickup announcement", "You send it from here, or when you add a pickup date"),
        new("paid-customers", "Update for paid customers", "You send it for one pickup date from this page"),
        new("promo", "Promo code", "When a promo you chose to email starts"),
        new("season", "Season message", "On a season's first morning, if you turned its message on"),
        new("password-reset", "Password reset", "When a customer forgets their password")
    ];

    /// <summary>Sends one sample. The message is safe to show the owner.</summary>
    public async Task<(bool Success, string Message)> SendAsync(
        string? key,
        string recipient,
        string origin,
        CancellationToken cancellationToken = default)
    {
        if (email is UnconfiguredEmailDelivery)
        {
            return (false, "Email sending isn't set up yet, so no sample was sent.");
        }

        EmailSample? chosen = All.FirstOrDefault(s => s.Key == key);
        if (chosen is null)
        {
            return (false, "That sample email doesn't exist.");
        }

        EmailLook look = await brand.GetLookAsync(cancellationToken);
        EmailMessage message = Write(chosen.Key, recipient, origin.TrimEnd('/'), look);
        try
        {
            await email.SendAsync(message with { Subject = "[Sample] " + message.Subject }, cancellationToken);
        }
        catch (EmailDeliveryException failure)
        {
            logger.LogError(failure, "Failed to send the {Sample} sample email", chosen.Key);
            return (false, "Could not send the sample. " + failure.Message);
        }

        return (true, $"Sent the \"{chosen.Name}\" sample to {recipient}.");
    }

    private const string SampleName = "Alex";
    private const string SampleMessage = "Your message to the customer appears here.";

    /// <summary>One sample, on a phone too, with words that aren't saved yet. Its logo comes from the site it is shown on.</summary>
    public async Task<EmailPreview> PreviewAsync(EmailWords words, string origin, CancellationToken cancellationToken = default)
    {
        EmailLook look = await brand.GetLookAsync(cancellationToken) with { LogoUrl = EmailBrand.LogoPath, Words = [words] };
        string html = Write(words.EmailKey, string.Empty, origin.TrimEnd('/'), look).Html!;
        (string title, string body) = NoticeFor(words.EmailKey, look) is { } notice ? PhoneNotices.AsShown(notice) : (string.Empty, string.Empty);
        AutomaticEmail? email = AutomaticEmails.Find(words.EmailKey);
        return new EmailPreview(html, title, body, email?.PhoneTitle ?? string.Empty, email?.PhoneText ?? string.Empty);
    }

    /// <summary>What a phone shows about the same made-up order. Null for an email that has no notification.</summary>
    private PhoneNotice? NoticeFor(string key, EmailLook look)
    {
        Order order = SampleOrder(key);
        return key switch
        {
            "order-confirmed" => CustomerNotices.Confirmed(order, look),
            "reminder" => CustomerNotices.Reminder(order, 1, look),
            "pickup-changed" => CustomerNotices.PickupChanged(order.PickupDate, look),
            "message" => CustomerNotices.Message(SampleConversation(order, string.Empty), SampleMessage, look),
            "custom-approved" => CustomerNotices.Approved(new CustomRequest(), order.PickupDate, SamplePath, look),
            "custom-declined" => CustomerNotices.Declined(look),
            "refund" => CustomerNotices.Refunded(order, order.TotalCents, look),
            "cancelled" or "cancelled-free" => CustomerNotices.Refunded(order, 0, look),
            "refund-refused" => CustomerNotices.RefundRefused(order, look),
            _ => null
        };
    }

    private Order SampleOrder(string key) => new()
    {
        Id = 1024,
        PickupDate = calendar.Today.AddDays(key == "reminder" ? 1 : 7),
        Items =
        [
            new OrderItem { ProductName = "Classic Cinnamon Roll", Quantity = 6, UnitPriceCents = key == "cancelled-free" ? 0 : 400 },
            new OrderItem { ProductName = "Maple Pecan Roll", Quantity = 2, UnitPriceCents = key == "cancelled-free" ? 0 : 450 }
        ]
    };

    private static Conversation SampleConversation(Order order, string to) => new() { Name = SampleName, Email = to, Topic = $"Order #{order.Id}" };

    private EmailMessage Write(string key, string to, string origin, EmailLook look)
    {
        const string name = SampleName;
        Order order = SampleOrder(key);
        DateOnly pickup = order.PickupDate;
        var request = new CustomRequest { Name = name, Email = to, RequestType = CustomRequestTypes.CustomBake };

        switch (key)
        {
            case "announcement":
            case "paid-customers":
                bool paid = key == "paid-customers";
                var draft = new EmailDraft(
                    paid ? "About your pickup" : "Fresh cinnamon rolls open for pickup!",
                    paid ? "An update about your order" : "Pickup orders are open",
                    paid
                        ? "This is where your message to customers with paid orders goes."
                        : Announcement.Message,
                    Audience: paid ? CampaignAudiences.PaidCustomers : CampaignAudiences.Subscribers);
                return PickupBroadcastService.Compose(
                    draft,
                    draft.Subject,
                    SamplePickup(order, pickup),
                    origin,
                    new EmailRecipient(
                        to,
                        origin + (paid ? SamplePath : "/Catalog"),
                        paid ? null : $"{origin}/Unsubscribe?token=preview",
                        "sample"),
                    look);
            case "order-confirmed":
                return CustomerEmails.OrderConfirmed(order, to, name, "SAMPLE-1024", origin + SamplePath, SamplePlace, look);
            case "request-received":
                return CustomerEmails.RequestReceived(to, origin + SamplePath, look);
            case "reminder":
                return CustomerEmails.PickupReminder(order, to, name, 1, origin + SamplePath, origin + CustomerEmails.ReminderSettingsPath, SamplePlace, look);
            case "message":
                return CustomerEmails.MessageForCustomer(
                    SampleConversation(order, to),
                    SampleMessage,
                    origin + SamplePath,
                    look);
            case "refund":
                return CustomerEmails.Refunded(order, order.TotalCents, to, name, look);
            case "cancelled":
            case "cancelled-free":
                return CustomerEmails.Refunded(order, 0, to, name, look);
            case "refund-refused":
                return CustomerEmails.RefundRefused(order, to, name, look);
            case "pickup-changed":
                return CustomerEmails.PickupChanged(order, to, name, SamplePlace, look);
            case "custom-approved":
                request.OwnerResponse = "Your note to the customer appears here.";
                request.PaymentCutoffDate = pickup.AddDays(-3);
                return CustomerEmails.CustomOrderApproved(request, order, origin + SamplePath, SamplePlace, look);
            case "custom-declined":
                request.OwnerResponse = "Your note to the customer appears here.";
                return CustomerEmails.CustomOrderDeclined(request, origin + "/Catalog", look);
            case "promo":
                return CustomerEmails.Promo(
                    new PromoCode { Code = "SAMPLE10", PercentOff = 10, ExpiresOn = pickup.AddDays(30) },
                    [],
                    new PromoEmailRecipient(to, name, "preview"),
                    "A fresh promo from Airbase Bakery — {{Discount}}!",
                    "Hi {{Name}},\n\nUse code {{Code}} in your cart for {{Discount}} your next pickup order.",
                    origin,
                    look);
            case "season":
                Season season = Seasons.All.OrderBy(s => SeasonCalendar.Usual.CurrentOrNext(s, calendar.Today).Start).First();
                EmailDraft greeting = SeasonMessages.Draft(
                    season, new SeasonMessage(), new PromoCode { Code = "SAMPLE10", PercentOff = 10, ExpiresOn = SeasonCalendar.Usual.CurrentOrNext(season, calendar.Today).End }, []);
                return PickupBroadcastService.Compose(
                    greeting, greeting.Subject, null, origin, new EmailRecipient(to, origin + "/Catalog", $"{origin}/Unsubscribe?token=preview", "sample"), look);
            case "password-reset":
                return CustomerEmails.Account(
                    to,
                    CustomerEmails.PasswordResetSubject,
                    CustomerEmails.PasswordResetBody($"{origin}/Identity/Account/ForgotPassword"),
                    look);
            default:
                throw new ArgumentOutOfRangeException(nameof(key), key, "No such sample email.");
        }
    }

    private static PickupDaySnapshot SamplePickup(Order order, DateOnly date) => new(
        new PickupDay { Date = date, PickupWindow = "9:00–11:00 AM", Location = SamplePlace.Where!, Instructions = SamplePlace.Instructions!, OrderCutoffDate = date.AddDays(-2) },
        order.Items
            .Select(i => new PickupDayItemSnapshot(
                new PickupDayItem(),
                new Product { Name = i.ProductName, PriceCents = i.UnitPriceCents },
                i.UnitPriceCents,
                IsOnSale: false,
                ReservedQuantity: 0,
                RemainingStock: 24,
                EffectiveCap: null))
            .ToList(),
        PaidOrderCount: 0,
        IsOrderCutoffPassed: false,
        TotalReserved: 0);
}
