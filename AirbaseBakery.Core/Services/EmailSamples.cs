using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Email;
using AirbaseBakery.Core.Models;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.Core.Services;

/// <summary>A customer email the owner can send to themself. <paramref name="When"/> says when customers get the real one.</summary>
public sealed record EmailSample(string Key, string Name, string When);

/// <summary>
/// Sends the owner a copy of each customer email, filled with made-up order details. It uses the same code as the real
/// emails, with the saved logo and pickup instructions, and touches no orders, customers or promo codes.
/// </summary>
public sealed class EmailSamples(StoreDbContext db, IEmailDelivery email, EmailBrand brand, StoreCalendar calendar, ILogger<EmailSamples> logger)
{
    private const string SamplePath = "/Orders";
    private static readonly PickupPlace SamplePlace = new("9:00–11:00 AM", "Your usual pickup spot");

    public static readonly IReadOnlyList<EmailSample> All =
    [
        new("announcement", "Pickup announcement", "You send it to subscribers from this page"),
        new("paid-customers", "Update for paid customers", "You send it for one pickup date from this page"),
        new("order-confirmed", "Order confirmed", "Right after a customer pays"),
        new("request-received", "Request received", "Right after someone sends a custom request"),
        new("ready", "Ready for pickup", "When you mark an order ready"),
        new("message", "Message from you", "When you write to a customer"),
        new("refund", "Refund", "When you refund an order"),
        new("custom-approved", "Custom request approved", "When you approve a request and set its price"),
        new("custom-declined", "Custom request declined", "When you decline a request"),
        new("promo", "Promo code", "When you create a promo code and choose to email it"),
        new("password-reset", "Password reset", "When a customer forgets their password")
    ];

    /// <summary>Sends one sample, or every sample when <paramref name="key"/> is null. The message is safe to show the owner.</summary>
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

        List<EmailSample> chosen = All.Where(s => key is null || s.Key == key).ToList();
        if (chosen.Count == 0)
        {
            return (false, "That sample email doesn't exist.");
        }

        string? instructions = await db.SiteCopy.AsNoTracking()
            .OrderBy(x => x.Id)
            .Select(x => x.PickupInstructions)
            .FirstOrDefaultAsync(cancellationToken);
        EmailLook look = await brand.GetLookAsync(cancellationToken);
        List<EmailMessage> messages = chosen
            .Select(s => Write(s.Key, recipient, origin.TrimEnd('/'), instructions, look))
            .Select(m => m with { Subject = "[Sample] " + m.Subject })
            .ToList();

        IReadOnlyList<EmailDeliveryException?> failures = await email.SendAllAsync(messages, cancellationToken);
        if (failures.FirstOrDefault(f => f is not null) is { } failure)
        {
            logger.LogError(failure, "Failed to send {Count} sample emails", failures.Count(f => f is not null));
            return (false, "Could not send every sample. " + failure.Message);
        }

        return (true, chosen.Count == 1
            ? $"Sent the \"{chosen[0].Name}\" sample to {recipient}."
            : $"Sent {chosen.Count} sample emails to {recipient}.");
    }

    private EmailMessage Write(string key, string to, string origin, string? instructions, EmailLook look)
    {
        const string name = "Alex";
        DateOnly pickup = calendar.Today.AddDays(7);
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
                        : "Orders are now open! Quantities are limited for each flavor, so reserve yours before they're gone.",
                    Audience: paid ? CampaignAudiences.PaidCustomers : CampaignAudiences.Subscribers);
                return PickupBroadcastService.Compose(
                    draft,
                    draft.Subject,
                    SamplePickup(order, pickup),
                    origin,
                    instructions,
                    new EmailRecipient(
                        to,
                        origin + (paid ? SamplePath : "/Catalog"),
                        paid ? null : $"{origin}/Unsubscribe?token=preview",
                        "sample"),
                    look);
            case "order-confirmed":
                return CustomerEmails.OrderConfirmed(order, to, name, "SAMPLE-1024", origin + SamplePath, instructions, SamplePlace, look);
            case "request-received":
                return CustomerEmails.RequestReceived(to, origin + SamplePath, look);
            case "ready":
                return CustomerEmails.ReadyForPickup(order, to, instructions, SamplePlace, look);
            case "message":
                return CustomerEmails.MessageForCustomer(
                    new Conversation { Name = name, Email = to, Topic = $"Order #{order.Id}" },
                    "Your message to the customer appears here.",
                    origin + SamplePath,
                    look);
            case "refund":
                order.RefundedCents = order.TotalCents;
                return CustomerEmails.Refunded(order, to, look);
            case "custom-approved":
                request.OwnerResponse = "Your note to the customer appears here.";
                request.PaymentCutoffDate = pickup.AddDays(-3);
                return CustomerEmails.CustomOrderApproved(request, order, origin + SamplePath, look);
            case "custom-declined":
                request.OwnerResponse = "Your note to the customer appears here.";
                return CustomerEmails.CustomOrderDeclined(request, look);
            case "promo":
                return CustomerEmails.Promo(
                    new PromoCode { Code = "SAMPLE10", PercentOff = 10, ExpiresOn = pickup.AddDays(30) },
                    new PromoEmailRecipient(to, name, "preview"),
                    "A fresh promo from Airbase Bakery — {{Discount}}!",
                    "Hi {{Name}},\n\nUse code {{Code}} at checkout for {{Discount}} your next pickup order.",
                    origin,
                    look);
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
        new PickupDay { Date = date, PickupWindow = "9:00–11:00 AM", OrderCutoffDate = date.AddDays(-2) },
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
        IsAtOrderCapacity: false,
        TotalReserved: 0);
}
