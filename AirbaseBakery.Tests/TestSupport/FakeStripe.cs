using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Web;
using AirbaseBakery.Core.Options;
using AirbaseBakery.Core.Services;

namespace AirbaseBakery.Tests.TestSupport;

/// <summary>
/// Stands in for api.stripe.com at the HTTP layer, so the real Stripe.net client and the real app code run
/// without network access. It records every request and answers PaymentIntent create/retrieve calls.
/// </summary>
public sealed class FakeStripe : HttpMessageHandler
{
    public const string SecretKey = "sk_test_fake";
    public const string PublishableKey = "pk_test_fake";
    public const string WebhookSecret = "whsec_fake";

    private readonly bool rejectKey;

    private FakeStripe(bool rejectKey) => this.rejectKey = rejectKey;

    public sealed record Call(HttpMethod Method, string Path, Dictionary<string, string> Form, string? IdempotencyKey);

    public sealed class Intent
    {
        public required string Id { get; init; }
        public required int Amount { get; init; }
        public required string OrderId { get; init; }
        public string Status { get; set; } = "requires_payment_method";
        public string ClientSecret => Id + "_secret_fake";
    }

    public List<Call> Calls { get; } = [];
    public Dictionary<string, Intent> Intents { get; } = [];
    public List<string> RefundIds { get; } = [];

    /// <summary>What went back for each payment. More than was paid is refused, as Stripe does.</summary>
    public Dictionary<string, long> Refunded { get; } = [];

    /// <summary>Refunds go through at Stripe, but no answer ever arrives, not even when the library asks again.</summary>
    public bool LoseRefundAnswers { get; set; }
    public bool RefuseRefunds { get; set; }

    /// <summary>Payments for a service that is built by hand and never calls Stripe.</summary>
    public static StripePaymentIntents Payments() =>
        new(new StripeClients(null!, Microsoft.Extensions.Options.Options.Create(new StripeOptions())), Microsoft.Extensions.Options.Options.Create(new StripeOptions()));

    /// <summary>A Stripe that accepts the configured test key.</summary>
    public static FakeStripe Accepting() => new(false);

    /// <summary>A Stripe that answers every request with 401 Invalid API Key.</summary>
    public static FakeStripe RejectingKey() => new(true);

    /// <summary>App settings that make the store treat Stripe as configured and pointed at this fake.</summary>
    public static Dictionary<string, string?> Settings() =>
        new()
        {
            ["Stripe:SecretKey"] = SecretKey,
            ["Stripe:PublishableKey"] = PublishableKey,
            ["Stripe:WebhookSecret"] = WebhookSecret,
            ["Stripe:PublicOrigin"] = "https://localhost",
        };

    /// <summary>Builds a Stripe-Signature header the way Stripe does, valid for the app's clock right now.</summary>
    public static string Sign(string payload, string secret = WebhookSecret, long? timestamp = null)
    {
        long t = timestamp ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        string signature = Convert.ToHexStringLower(
            HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes($"{t}.{payload}")));
        return $"t={t},v1={signature}";
    }

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        string path = request.RequestUri!.AbsolutePath;
        Dictionary<string, string> form = [];
        if (request.Content is not null)
        {
            var parsed = HttpUtility.ParseQueryString(await request.Content.ReadAsStringAsync(cancellationToken));
            foreach (string? key in parsed.AllKeys)
            {
                form[key!] = parsed[key]!;
            }
        }

        string? idempotencyKey = request.Headers.TryGetValues("Idempotency-Key", out IEnumerable<string>? keys)
            ? keys.Single()
            : null;
        Calls.Add(new Call(request.Method, path, form, idempotencyKey));

        if (rejectKey)
        {
            return Error(HttpStatusCode.Unauthorized, "invalid_request_error", "Invalid API Key provided");
        }

        if (request.Method == HttpMethod.Post && path == "/v1/payment_intents")
        {
            string orderId = form["metadata[order_id]"];
            string id = "pi_fake_" + orderId;
            if (!Intents.TryGetValue(id, out Intent? intent))
            {
                intent = Intents[id] = new Intent { Id = id, Amount = int.Parse(form["amount"]), OrderId = orderId, };
            }

            return Ok(intent);
        }

        if (request.Method == HttpMethod.Get && path.StartsWith("/v1/payment_intents/", StringComparison.Ordinal))
        {
            return Intents.TryGetValue(path["/v1/payment_intents/".Length..], out Intent? existing)
                ? Ok(existing)
                : Error(HttpStatusCode.NotFound, "invalid_request_error", "No such payment_intent");
        }

        if (request.Method == HttpMethod.Post && path.EndsWith("/cancel", StringComparison.Ordinal))
        {
            string id = path["/v1/payment_intents/".Length..^"/cancel".Length];
            if (!Intents.TryGetValue(id, out Intent? target) || target.Status is "succeeded" or "processing" or "canceled")
            {
                return Error(HttpStatusCode.BadRequest, "invalid_request_error", "This PaymentIntent can't be canceled");
            }

            target.Status = "canceled";
            return Ok(target);
        }

        if (request.Method == HttpMethod.Post && path == "/v1/refunds")
        {
            string pi = form.GetValueOrDefault("payment_intent", string.Empty);
            int amount = int.TryParse(form.GetValueOrDefault("amount"), out int a) ? a : 0;
            if (RefuseRefunds)
            {
                return Error(HttpStatusCode.BadRequest, "invalid_request_error", "This charge can't be refunded");
            }

            if (LoseRefundAnswers)
            {
                Refunded[pi] = amount;
                throw new HttpRequestException("The connection was closed.");
            }

            if (Refunded.GetValueOrDefault(pi) is > 0 and var before && Intents.TryGetValue(pi, out Intent? paid) && before + amount > paid.Amount)
            {
                return Error(HttpStatusCode.BadRequest, "invalid_request_error", "Charge has already been refunded.", "charge_already_refunded");
            }

            string refundId = "re_fake_" + (RefundIds.Count + 1);
            RefundIds.Add(refundId);
            Refunded[pi] = Refunded.GetValueOrDefault(pi) + amount;
            return Json(
                HttpStatusCode.OK,
                new Dictionary<string, object?>
                {
                    ["id"] = refundId,
                    ["object"] = "refund",
                    ["amount"] = amount,
                    ["currency"] = "usd",
                    ["payment_intent"] = pi,
                    ["status"] = "succeeded"
                });
        }

        if (request.Method == HttpMethod.Get && path == "/v1/refunds")
        {
            string pi = HttpUtility.ParseQueryString(request.RequestUri.Query)["payment_intent"]!;
            object[] refunds = Refunded.TryGetValue(pi, out long amount)
                ? [new Dictionary<string, object?> { ["id"] = "re_fake_found", ["object"] = "refund", ["amount"] = amount, ["currency"] = "usd", ["payment_intent"] = pi, ["status"] = "succeeded" }]
                : [];
            return Json(HttpStatusCode.OK, new Dictionary<string, object?> { ["object"] = "list", ["data"] = refunds, ["has_more"] = false, ["url"] = "/v1/refunds" });
        }

        return Error(HttpStatusCode.NotFound, "invalid_request_error", $"Unexpected request {request.Method} {path}");
    }

    private static HttpResponseMessage Ok(Intent intent) =>
        Json(
            HttpStatusCode.OK,
            new Dictionary<string, object?>
            {
                ["id"] = intent.Id,
                ["object"] = "payment_intent",
                ["amount"] = intent.Amount,
                ["amount_received"] = intent.Status == "succeeded" ? intent.Amount : 0,
                ["currency"] = "usd",
                ["status"] = intent.Status,
                ["client_secret"] = intent.ClientSecret,
                ["metadata"] = new Dictionary<string, string> { ["order_id"] = intent.OrderId, },
            });

    private static HttpResponseMessage Error(HttpStatusCode status, string type, string message, string? code = null) =>
        Json(
            status,
            new Dictionary<string, object?>
            {
                ["error"] = new Dictionary<string, string?> { ["type"] = type, ["message"] = message, ["code"] = code },
            });

    private static HttpResponseMessage Json(HttpStatusCode status, object body) =>
        new(status) { Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json"), };

    // The HTTP client factory disposes handlers it created; this one is shared with the test, so keep it usable.
    protected override void Dispose(bool disposing)
    {
    }
}
