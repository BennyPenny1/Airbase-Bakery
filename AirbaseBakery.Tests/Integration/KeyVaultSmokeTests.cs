using AirbaseBakery.UI.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;

namespace AirbaseBakery.Tests;

[Category("Live")]
[Category("Configuration")]
public class KeyVaultSmokeTests
{
    [Test]
    public void RequiredSecretsLoadFromKeyVault()
    {
        string? vaultUri = Environment.GetEnvironmentVariable("AIRBASE_KEY_VAULT_TEST_URI");
        if (string.IsNullOrWhiteSpace(vaultUri))
        {
            Assert.Ignore("Set AIRBASE_KEY_VAULT_TEST_URI to opt into the live Key Vault check.");
        }

        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.Configuration.Sources.Clear();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["KeyVault:Uri"] = vaultUri, });
        builder.AddAzureKeyVault();

        string[] requiredKeys =
        [
            "Maintenance:OwnerAccessCode",
            "OwnerSeed:Password",
            "ConnectionStrings:Store",
            "Stripe:SecretKey",
            "Stripe:WebhookSecret",
            "Email:Resend:ApiKey"
        ];
        string[] missing = requiredKeys.Where(key => string.IsNullOrWhiteSpace(builder.Configuration[key])).ToArray();
        Assert.That(missing, Is.Empty, "These configuration keys must come from Key Vault.");
    }
}