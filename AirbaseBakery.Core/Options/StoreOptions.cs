namespace AirbaseBakery.Core.Options;

/// <summary>Database provider selection. Bound from the "Database" section.</summary>
public sealed class DatabaseOptions
{
    public const string Section = "Database";
    public const string Sqlite = "Sqlite";
    public const string SqlServer = "SqlServer";
    public string Provider { get; set; } = Sqlite;
}

/// <summary>Stripe Checkout settings. Bound from "Stripe"; secrets come from Key Vault or the environment.</summary>
public sealed class StripeOptions
{
    public const string Section = "Stripe";
    public string? SecretKey { get; set; }
    public string? WebhookSecret { get; set; }
    /// <summary>Public HTTPS origin used for redirect URLs, e.g. https://airbasebakery.example.</summary>
    public string? PublicOrigin { get; set; }

    /// <summary>True when every setting checkout needs is present (the origin is validated further at checkout).</summary>
    public bool IsConfigured => !string.IsNullOrWhiteSpace(SecretKey) && !string.IsNullOrWhiteSpace(WebhookSecret) && !string.IsNullOrWhiteSpace(PublicOrigin);

    /// <summary>True for Stripe test-mode keys (sk_test_...), so the owner can see that payments are not real.</summary>
    public bool IsTestMode => SecretKey?.StartsWith("sk_test_", StringComparison.Ordinal) == true;
}

/// <summary>Outgoing email (order notifications). Bound from "Email".</summary>
public sealed class EmailOptions
{
    public const string Section = "Email";
    public const string Smtp = "Smtp";
    public const string AzureCommunicationServices = "AzureCommunicationServices";
    /// <summary>"Smtp" or "AzureCommunicationServices". Empty disables sending; notifications are recorded as failed and can be retried.</summary>
    public string? Provider { get; set; }
    public string? From { get; set; }
    /// <summary>Address that receives paid-order notifications.</summary>
    public string? Owner { get; set; }
    public string? Host { get; set; }
    public int Port { get; set; } = 587;
    public string? Username { get; set; }
    public string? Password { get; set; }
    /// <summary>Azure Communication Services endpoint (used with managed identity).</summary>
    public string? AcsEndpoint { get; set; }
    /// <summary>Azure Communication Services connection string (alternative to managed identity).</summary>
    public string? AcsConnectionString { get; set; }
}

/// <summary>Uploaded image storage. Bound from "Images".</summary>
public sealed class ImageStorageOptions
{
    public const string Section = "Images";
    public const string Local = "Local";
    public const string AzureBlob = "AzureBlob";
    public string Provider { get; set; } = Local;
    /// <summary>Directory for the local store; defaults to "product-images" under the content root.</summary>
    public string? LocalDirectory { get; set; }
    /// <summary>Blob service URI (used with managed identity), e.g. https://account.blob.core.windows.net.</summary>
    public string? BlobServiceUri { get; set; }
    public string? BlobConnectionString { get; set; }
    public string ContainerName { get; set; } = "images";
}

/// <summary>Owner account created at startup when no owner exists. Bound from "OwnerSeed".</summary>
public sealed class OwnerSeedOptions
{
    public const string Section = "OwnerSeed";
    public string? Email { get; set; }
    public string? Password { get; set; }
}

/// <summary>Public contact details shown on the storefront. Bound from "Contact".</summary>
public sealed class ContactOptions
{
    public const string Section = "Contact";

    /// <summary>Ways customers can reach the owner, in display order. Configured under "Contact:Channels" in appsettings.json.</summary>
    public List<ContactChannel> Channels { get; set; } = [];

    /// <summary>Channels with a safe, usable link (https or mailto), in configured order.</summary>
    public IEnumerable<ContactChannel> Usable => Channels.Where(c => c.IsUsable);
}

/// <summary>One contact method, e.g. Facebook, Instagram or email.</summary>
public sealed class ContactChannel
{
    /// <summary>Short name, e.g. "Facebook".</summary>
    public string Name { get; set; } = "";
    /// <summary>https:// link, or a plain email address (turned into a mailto: link).</summary>
    public string Url { get; set; } = "";
    /// <summary>Button text; defaults to the name.</summary>
    public string? Label { get; set; }

    public string Text => string.IsNullOrWhiteSpace(Label) ? Name : Label;
    public bool IsEmail => !Url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) && Url.Contains('@');
    public string Href => IsEmail ? "mailto:" + Url.Trim() : Url.Trim();

    public bool IsUsable =>
        !string.IsNullOrWhiteSpace(Name) && !string.IsNullOrWhiteSpace(Url) &&
        (IsEmail
            ? new System.ComponentModel.DataAnnotations.EmailAddressAttribute().IsValid(Url.Trim()) && Url.IndexOfAny(['?', '#', ' ']) < 0
            : Uri.TryCreate(Url.Trim(), UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps);
}
