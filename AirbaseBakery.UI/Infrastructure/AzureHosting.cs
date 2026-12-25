using Azure.Extensions.AspNetCore.Configuration.Secrets;
using Azure.Identity;
using Azure.Security.KeyVault.Secrets;
using Microsoft.AspNetCore.DataProtection;

namespace AirbaseBakery.UI.Infrastructure;

/// <summary>
/// Azure hosting integration. Everything is opt-in through configuration, so local development needs no Azure resources.
/// All Azure access uses the App Service managed identity (DefaultAzureCredential); no keys live in configuration.
/// </summary>
public static class AzureHosting
{
    /// <summary>
    /// When <c>KeyVault:Uri</c> is set, secrets in that vault become configuration values
    /// ("Stripe--SecretKey" → Stripe:SecretKey, "OwnerSeed--Password" → OwnerSeed:Password, …).
    /// </summary>
    public static void AddAzureKeyVault(this WebApplicationBuilder builder)
    {
        string? vault = builder.Configuration["KeyVault:Uri"];
        if (!string.IsNullOrWhiteSpace(vault))
        {
            builder.Configuration.AddAzureKeyVault(
                new Uri(vault),
                new DefaultAzureCredential(),
                new MappedSecretManager());
        }
    }

    /// <summary>
    /// Shares ASP.NET Core Data Protection keys (sign-in cookies, antiforgery tokens, the cart cookie) across instances
    /// and restarts: keys are stored in a blob (<c>DataProtection:BlobUri</c>) and wrapped with a Key Vault key
    /// (<c>DataProtection:KeyVaultKeyId</c>). Without these, keys are kept locally, which is fine for development.
    /// </summary>
    public static void AddSharedDataProtection(this WebApplicationBuilder builder)
    {
        IDataProtectionBuilder dataProtection =
            builder.Services.AddDataProtection().SetApplicationName("AirbaseBakery");
        string? blobUri = builder.Configuration["DataProtection:BlobUri"];
        string? keyId = builder.Configuration["DataProtection:KeyVaultKeyId"];
        if (string.IsNullOrWhiteSpace(blobUri))
        {
            return;
        }

        var credential = new DefaultAzureCredential();
        dataProtection.PersistKeysToAzureBlobStorage(new Uri(blobUri), credential);
        if (!string.IsNullOrWhiteSpace(keyId))
        {
            dataProtection.ProtectKeysWithAzureKeyVault(new Uri(keyId), credential);
        }
    }
}

internal sealed class MappedSecretManager : KeyVaultSecretManager
{
    private static readonly Dictionary<string, string> Map = new(StringComparer.OrdinalIgnoreCase)
    {
        ["sql-connection"] = "ConnectionStrings:Store",
        ["resender-key"] = "Email:Resend:ApiKey",
        ["maps-key"] = "Maps:Key",
        ["push-public-key"] = "Push:PublicKey",
        ["push-private-key"] = "Push:PrivateKey",
        ["stripe-secret-key"] = "Stripe:SecretKey",
        ["stripe-publishable-key"] = "Stripe:PublishableKey",
        ["stripe-webhook-secret"] = "Stripe:WebhookSecret",
        ["stripe-public-origin"] = "Stripe:PublicOrigin",
        ["owner-access-code"] = "Maintenance:OwnerAccessCode",
        ["owner-seed-email"] = "OwnerSeed:Email",       
        ["owner-seed-password"] = "OwnerSeed:Password"
    };

    public override string GetKey(KeyVaultSecret secret) =>
        Map.TryGetValue(secret.Name, out string? key) ? key : base.GetKey(secret);
}