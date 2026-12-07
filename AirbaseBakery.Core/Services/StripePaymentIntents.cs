using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Options;
using Stripe;
using Order = AirbaseBakery.Core.Models.Order;

namespace AirbaseBakery.Core.Services;

/// <summary>Creates and retrieves payment intents for server-priced pickup orders.</summary>
public class StripePaymentIntents(StripeClients clients, IOptions<StripeOptions> options)
{
    public async Task<PaymentIntent> CreateAsync(Order order, CancellationToken cancellationToken = default)
    {
        StripeOptions settings = options.Value;
        if (!settings.IsConfigured)
        {
            throw new InvalidOperationException("Stripe payments are not configured.");
        }

        string orderId = order.Id.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var create = new PaymentIntentCreateOptions
        {
            Amount = order.TotalCents,
            Currency = "usd",
            AutomaticPaymentMethods = new PaymentIntentAutomaticPaymentMethodsOptions { Enabled = true, },
            Description = $"Airbase Bakery pickup order #{orderId}",
            Metadata = new Dictionary<string, string> { ["order_id"] = orderId, }
        };

        return await new PaymentIntentService(clients.Create()).CreateAsync(
            create,
            new RequestOptions { IdempotencyKey = "pickup-order-" + orderId, },
            cancellationToken);
    }

    public Task<PaymentIntent> GetAsync(string paymentIntentId, CancellationToken cancellationToken = default)
    {
        if (!options.Value.IsConfigured)
        {
            throw new InvalidOperationException("Stripe payments are not configured.");
        }

        return new PaymentIntentService(clients.Create()).GetAsync(
            paymentIntentId,
            cancellationToken: cancellationToken);
    }
}