using AirbaseBakery.Core.Options;
using Stripe;

namespace AirbaseBakery.Core.Services;

/// <summary>Builds Stripe.net clients that share the app's pooled HttpClient (and can be faked in tests).</summary>
public sealed class StripeClients(IHttpClientFactory httpClients, IOptions<StripeOptions> options)
{
    public const string HttpClientName = "Stripe";

    public IStripeClient Create() =>
        new StripeClient(
            options.Value.SecretKey,
            httpClient: new SystemNetHttpClient(httpClients.CreateClient(HttpClientName)));
}
