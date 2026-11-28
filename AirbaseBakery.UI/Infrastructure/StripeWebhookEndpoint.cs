using AirbaseBakery.Core.Services;

namespace AirbaseBakery.UI.Infrastructure;

public static class StripeWebhookEndpoint
{
    private const int MaxPayloadBytes = 1024 * 1024;

    /// <summary>Stripe calls this; the signature is verified before anything is parsed or stored.</summary>
    public static IEndpointRouteBuilder MapStripeWebhook(this IEndpointRouteBuilder app)
    {
        app.MapPost("/stripe/webhook", async (HttpRequest request, StripeWebhook webhook, CancellationToken ct) =>
        {
            if (request.ContentLength > MaxPayloadBytes) return Results.BadRequest();
            using var reader = new StreamReader(request.Body);
            var payload = await reader.ReadToEndAsync(ct);
            if (payload.Length > MaxPayloadBytes) return Results.BadRequest();
            var stripeEvent = webhook.Parse(payload, request.Headers["Stripe-Signature"].ToString());
            if (stripeEvent is null) return Results.BadRequest();
            try
            {
                await webhook.HandleAsync(stripeEvent, ct);
                return Results.Ok();
            }
            catch (InvalidDataException)
            {
                return Results.BadRequest();
            }
        }).DisableAntiforgery();
        return app;
    }
}
