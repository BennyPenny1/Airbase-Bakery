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
            bool testKeys = IsSecretKey("test") &&
                            PublishableKey?.StartsWith("pk_test_", StringComparison.Ordinal) == true;
            bool liveKeys = IsSecretKey("live") &&
                            PublishableKey?.StartsWith("pk_live_", StringComparison.Ordinal) == true;

            return (testKeys || liveKeys) &&
                   !string.IsNullOrWhiteSpace(WebhookSecret) &&
                   IsBareHttpsOrigin(PublicOrigin);
        }
    }

    /// <summary>True for Stripe test-mode keys (sk_test_... or rk_test_...), so the owner can see that payments are not real.</summary>
    public bool IsTestMode => IsSecretKey("test");

    private static bool IsBareHttpsOrigin(string? origin) =>
        Uri.TryCreate(origin, UriKind.Absolute, out Uri? uri) &&
        uri.Scheme == Uri.UriSchemeHttps &&
        uri.AbsolutePath == "/" &&
        string.IsNullOrEmpty(uri.Query) &&
        string.IsNullOrEmpty(uri.Fragment) &&
        string.IsNullOrEmpty(uri.UserInfo);

    /// <summary>A full secret key (sk_), or a restricted one (rk_) that can only do what the shop needs.</summary>
    private bool IsSecretKey(string mode) =>
        SecretKey?.StartsWith($"sk_{mode}_", StringComparison.Ordinal) == true ||
        SecretKey?.StartsWith($"rk_{mode}_", StringComparison.Ordinal) == true;
}