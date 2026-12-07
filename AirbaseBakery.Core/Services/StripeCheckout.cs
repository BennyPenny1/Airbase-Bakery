using System.Globalization;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Options;
using Stripe;
using Stripe.Checkout;
using Order = AirbaseBakery.Core.Models.Order;

namespace AirbaseBakery.Core.Services;

/// <summary>Creates Stripe Checkout sessions (USD, pickup only) through Stripe.net.</summary>
public class StripeCheckout(StripeClients clients, IOptions<StripeOptions> options)
{
    public async Task<(string Id, string Url)> CreateAsync(Order order, CancellationToken cancellationToken = default)
    {
        StripeOptions settings = options.Value;
        string? origin = settings.PublicOrigin?.TrimEnd('/');
        if (string.IsNullOrWhiteSpace(settings.SecretKey) ||
            string.IsNullOrWhiteSpace(settings.WebhookSecret) ||
            !IsBareHttpsOrigin(origin))
        {
            throw new InvalidOperationException("Stripe checkout is not configured.");
        }

        string orderId = order.Id.ToString(CultureInfo.InvariantCulture);
        var create = new SessionCreateOptions
        {
            Mode = "payment",
            SuccessUrl = origin + "/CheckoutResult",
            CancelUrl = origin + "/CheckoutResult?cancelled=true",
            ClientReferenceId = orderId,
            Metadata = new Dictionary<string, string> { ["order_id"] = orderId, },
            LineItems = order.Items.Select(item => new SessionLineItemOptions
                {
                    Quantity = item.Quantity,
                    PriceData = new SessionLineItemPriceDataOptions
                    {
                        Currency = "usd",
                        UnitAmount = item.UnitPriceCents,
                        ProductData = new SessionLineItemPriceDataProductDataOptions { Name = item.ProductName, }
                    }
                })
                .ToList()
        };
        Session session = await new SessionService(clients.Create()).CreateAsync(
            create,
            new RequestOptions { IdempotencyKey = "pickup-order-" + orderId, },
            cancellationToken);
        return (session.Id, session.Url);
    }

    private static bool IsBareHttpsOrigin(string? origin) =>
        Uri.TryCreate(origin, UriKind.Absolute, out Uri? uri) &&
        uri.Scheme == Uri.UriSchemeHttps &&
        uri.AbsolutePath == "/" &&
        string.IsNullOrEmpty(uri.Query) &&
        string.IsNullOrEmpty(uri.Fragment) &&
        string.IsNullOrEmpty(uri.UserInfo);
}

/// <summary>Builds Stripe.net clients that share the app's pooled HttpClient (and can be faked in tests).</summary>
public sealed class StripeClients(IHttpClientFactory httpClients, IOptions<StripeOptions> options)
{
    public const string HttpClientName = "Stripe";

    public IStripeClient Create() =>
        new StripeClient(
            options.Value.SecretKey,
            httpClient: new SystemNetHttpClient(httpClients.CreateClient(HttpClientName)));
}