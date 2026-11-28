using Azure.Identity;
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
        var vault = builder.Configuration["KeyVault:Uri"];
        if (!string.IsNullOrWhiteSpace(vault))
            builder.Configuration.AddAzureKeyVault(new Uri(vault), new DefaultAzureCredential());
    }

    /// <summary>
    /// Shares ASP.NET Core Data Protection keys (sign-in cookies, antiforgery tokens, the cart cookie) across instances
    /// and restarts: keys are stored in a blob (<c>DataProtection:BlobUri</c>) and wrapped with a Key Vault key
    /// (<c>DataProtection:KeyVaultKeyId</c>). Without these, keys are kept locally, which is fine for development.
    /// </summary>
    public static void AddSharedDataProtection(this WebApplicationBuilder builder)
    {
        var dataProtection = builder.Services.AddDataProtection().SetApplicationName("AirbaseBakery");
        var blobUri = builder.Configuration["DataProtection:BlobUri"];
        var keyId = builder.Configuration["DataProtection:KeyVaultKeyId"];
        if (string.IsNullOrWhiteSpace(blobUri)) return;
        var credential = new DefaultAzureCredential();
        dataProtection.PersistKeysToAzureBlobStorage(new Uri(blobUri), credential);
        if (!string.IsNullOrWhiteSpace(keyId)) dataProtection.ProtectKeysWithAzureKeyVault(new Uri(keyId), credential);
    }
}
