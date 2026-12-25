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
            // The time too: order numbers start over when the database does, and Stripe remembers keys for a day.
            new RequestOptions { IdempotencyKey = $"pickup-order-{orderId}-{order.CreatedAt.UtcTicks}" },
            cancellationToken);
    }

    /// <summary>
    /// Closes the order's payment session so it can no longer be paid. Returns false when a payment already
    /// succeeded or is in flight (or Stripe can't be reached), in which case the order must not be cancelled yet.
    /// </summary>
    public async Task<bool> TryCancelAsync(Order order, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(order.StripePaymentIntentId) || !options.Value.IsConfigured)
        {
            return true;
        }

        var service = new PaymentIntentService(clients.Create());
        try
        {
            await service.CancelAsync(order.StripePaymentIntentId, cancellationToken: cancellationToken);
            return true;
        }
        catch (Exception ex) when (ex is StripeException or HttpRequestException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            try
            {
                PaymentIntent intent = await service.GetAsync(
                    order.StripePaymentIntentId,
                    cancellationToken: cancellationToken);
                return intent.Status == "canceled";
            }
            catch (Exception inner) when (inner is StripeException or HttpRequestException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
            {
                return false;
            }
        }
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