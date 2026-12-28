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
        new("announcement", "Pickup announcement", "You send it from here, or when you add a pickup date"),
        new("paid-customers", "Update for paid customers", "You send it for one pickup date from this page"),
        new("order-confirmed", "Order confirmed", "Right after a customer pays"),
        new("request-received", "Request received", "Right after someone sends a request"),
        new("reminder", "Pickup reminder", "The day before pickup at 6 PM, or when the customer chose"),
        new("message", "Message from you", "When you write to a customer"),
        new("refund", "Refund", "When an order is cancelled or refunded"),
        new("custom-approved", "Request approved", "When you approve a request and set its price"),
        new("custom-declined", "Request declined", "When you decline a request"),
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

    private EmailMessage Write(string key, string to, string origin, EmailLook look)
    {
        const string name = "Alex";
        DateOnly pickup = calendar.Today.AddDays(key == "reminder" ? 1 : 7);
        var order = new Order
        {
            Id = 1024,
            PickupDate = pickup,
            Items =
            [
                new OrderItem { ProductName = "Classic Cinnamon Roll", Quantity = 6, UnitPriceCents = 400 },
                new OrderItem { ProductName = "Maple Pecan Roll", Quantity = 2, UnitPriceCents = 450 }
            ]
        };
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
                        : "Orders are now open! Quantities are limited for each bake, so reserve yours before they're gone.",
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
                return CustomerEmails.PickupReminder(order, to, 1, origin + SamplePath, origin + CustomerEmails.ReminderSettingsPath, SamplePlace, look);
            case "message":
                return CustomerEmails.MessageForCustomer(
                    new Conversation { Name = name, Email = to, Topic = $"Order #{order.Id}" },
                    "Your message to the customer appears here.",
                    origin + SamplePath,
                    look);
            case "refund":
                return CustomerEmails.Refunded(order, order.TotalCents, to, look);
            case "custom-approved":
                request.OwnerResponse = "Your note to the customer appears here.";
                request.PaymentCutoffDate = pickup.AddDays(-3);
                return CustomerEmails.CustomOrderApproved(request, order, origin + SamplePath, SamplePlace, look);
            case "custom-declined":
                request.OwnerResponse = "Your note to the customer appears here.";
                return CustomerEmails.CustomOrderDeclined(request, look);
            case "promo":
                return CustomerEmails.Promo(
                    new PromoCode { Code = "SAMPLE10", PercentOff = 10, ExpiresOn = pickup.AddDays(30) },
                    [],
                    new PromoEmailRecipient(to, name, "preview"),
                    "A fresh promo from Airbase Bakery — {{Discount}}!",
                    "Hi {{Name}},\n\nUse code {{Code}} at checkout for {{Discount}} your next pickup order.",
                    origin,
                    look);
            case "season":
                Season season = Seasons.All.OrderBy(s => SeasonCalendar.Usual.CurrentOrNext(s, calendar.Today).Start).First();
                EmailDraft greeting = SeasonMessages.Draft(
                    season, null, null, new PromoCode { Code = "SAMPLE10", PercentOff = 10, ExpiresOn = SeasonCalendar.Usual.CurrentOrNext(season, calendar.Today).End }, []);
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
                EffectiveCap: null,
                MaxOrderableQuantity: 24))
            .ToList(),
        PaidOrderCount: 0,
        IsOrderCutoffPassed: false,
        TotalReserved: 0);
}
