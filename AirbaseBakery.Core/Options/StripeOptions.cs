namespace AirbaseBakery.Core.Options;

/// <summary>Stripe payment settings. Bound from "Stripe"; secrets come from Key Vault or the environment.</summary>
public sealed class StripeOptions
{
    public const string Section = "Stripe";
    public string? SecretKey { get; set; }
    public string? WebhookSecret { get; set; }
    public string? PublishableKey { get; set; }

    /// <summary>Public HTTPS origin used for redirect URLs, e.g. https://airbasebakery.example.</summary>
    public string? PublicOrigin { get; set; }

    /// <summary>True when the Stripe keys match and the payment, webhook, and return URL settings are present.</summary>
    public bool IsConfigured
    {
        get
        {
            bool testKeys = SecretKey?.StartsWith("sk_test_", StringComparison.Ordinal) == true &&
                            PublishableKey?.StartsWith("pk_test_", StringComparison.Ordinal) == true;
            bool liveKeys = SecretKey?.StartsWith("sk_live_", StringComparison.Ordinal) == true &&
                            PublishableKey?.StartsWith("pk_live_", StringComparison.Ordinal) == true;

            return (testKeys || liveKeys) &&
                   !string.IsNullOrWhiteSpace(WebhookSecret) &&
                   IsBareHttpsOrigin(PublicOrigin);
        }
    }

    /// <summary>True for Stripe test-mode keys (sk_test_...), so the owner can see that payments are not real.</summary>
    public bool IsTestMode => SecretKey?.StartsWith("sk_test_", StringComparison.Ordinal) == true;

    private static bool IsBareHttpsOrigin(string? origin) =>
        Uri.TryCreate(origin, UriKind.Absolute, out Uri? uri) &&
        uri.Scheme == Uri.UriSchemeHttps &&
        uri.AbsolutePath == "/" &&
        string.IsNullOrEmpty(uri.Query) &&
        string.IsNullOrEmpty(uri.Fragment) &&
        string.IsNullOrEmpty(uri.UserInfo);
}