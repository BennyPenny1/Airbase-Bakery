namespace AirbaseBakery.Core.Options;

/// <summary>Stripe Checkout settings. Bound from "Stripe"; secrets come from Key Vault or the environment.</summary>
public sealed class StripeOptions
{
    public const string Section = "Stripe";
    public string? SecretKey { get; set; }
    public string? WebhookSecret { get; set; }

    /// <summary>Public HTTPS origin used for redirect URLs, e.g. https://airbasebakery.example.</summary>
    public string? PublicOrigin { get; set; }

    /// <summary>True when every setting checkout needs is present (the origin is validated further at checkout).</summary>
    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(SecretKey) &&
        !string.IsNullOrWhiteSpace(WebhookSecret) &&
        !string.IsNullOrWhiteSpace(PublicOrigin);

    /// <summary>True for Stripe test-mode keys (sk_test_...), so the owner can see that payments are not real.</summary>
    public bool IsTestMode => SecretKey?.StartsWith("sk_test_", StringComparison.Ordinal) == true;
}