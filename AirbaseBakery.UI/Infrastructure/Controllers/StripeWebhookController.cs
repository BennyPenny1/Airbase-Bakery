using AirbaseBakery.Core.Services;
using Microsoft.AspNetCore.Mvc;
using Stripe;

namespace AirbaseBakery.UI.Controllers;

[ApiController]
[Route("api/stripe")]
public class StripeWebhookController(StripeWebhook webhook) : ControllerBase
{
    private const int MaxPayloadBytes = 1_000_000;

    /// <summary>
    /// Receives Stripe webhook events, verifies their signatures,
    /// and delegates processing to StripeWebhook.
    /// </summary>
    [HttpPost("webhook")]
    [IgnoreAntiforgeryToken]
    [RequestSizeLimit(MaxPayloadBytes)]
    public async Task<IActionResult> Handle(CancellationToken cancellationToken)
    {
        if (Request.ContentLength > MaxPayloadBytes)
        {
            return BadRequest();
        }

        await using var buffer = new MemoryStream();
        byte[] chunk = new byte[16384];
        int totalRead = 0;
        while (await Request.Body.ReadAsync(chunk, cancellationToken) is int count && count > 0)
        {
            totalRead += count;
            if (totalRead > MaxPayloadBytes)
            {
                return BadRequest();
            }

            buffer.Write(chunk, 0, count);
        }

        buffer.Position = 0;

        using var reader = new StreamReader(buffer);
        string payload = await reader.ReadToEndAsync(cancellationToken);

        string signature = Request.Headers["Stripe-Signature"].ToString();

        Event? stripeEvent = webhook.Parse(payload, signature);

        if (stripeEvent is null)
        {
            return BadRequest();
        }

        try
        {
            await webhook.HandleAsync(stripeEvent, cancellationToken);
            return Ok();
        }
        catch (InvalidDataException)
        {
            return BadRequest();
        }
    }
}