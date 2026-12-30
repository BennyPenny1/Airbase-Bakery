# Setup and hosting

Settings, outside services and deployment. To just run the site, see the [README](../README.md).

## Settings

Keep production credentials in Azure Key Vault or another deployment secret store. Use .NET user secrets for local credentials.

| Setting | What it controls |
| --- | --- |
| `Database:Provider`, `ConnectionStrings:Store` | SQLite in Development, `SqlServer` everywhere else, where a connection string is required. |
| `OwnerSeed:Email`, `OwnerSeed:Password` | Create the first owner when none exists. An existing customer account with that email is never promoted. Keep `OwnerSeed:SyncExistingOwner` disabled outside development. |
| `Images:Provider`, `Images:LocalDirectory` | Local images default to `product-images` under the content root, or under `/home/data` on Azure App Service, where publishing leaves them alone. `AzureBlob` also works. |
| `Images:BlobServiceUri`, `Images:ContainerName`, `Images:MaxPhotoBytes` | Azure Blob endpoint, private container (default `images`), and upload limit. |
| `Email:Provider`, `Email:Resend:ApiKey`, `Email:From`, `Email:Owner` | Set the provider to `Resend` (or `Smtp` with `Email:Host`, `Email:Port`, `Email:Username` and `Email:Password`), use a verified sender, and set the inbox for owner notifications. See [Email with Resend](#email-with-resend). |
| `Stripe:SecretKey`, `Stripe:PublishableKey`, `Stripe:WebhookSecret`, `Stripe:PublicOrigin` | Matching Stripe keys, webhook signing secret, and public HTTPS site origin without a path. The publishable key is public; keep the secret and webhook keys private. |
| `Maintenance:Enabled`, `Maintenance:BackDate`, `Maintenance:OwnerAccessCode` | Public maintenance page, return date, and optional bypass code. Store the code as a secret. |
| `Store:TimeZoneId` | Store calendar time zone for sale and pickup dates; defaults to `Europe/London`. Use a server-supported time zone ID and restart the app after changing it. Once settings are saved, the time zone in Settings wins. The environment variable is `Store__TimeZoneId`. |
| `Store:Location`, `Store:Channels`, `Branding:LogoUrl`, `Privacy` | Public contact links, a fallback logo, and privacy notice details. Colors and logos are chosen in the owner tools under Theme & logos. See [appsettings.json](../AirbaseBakery.UI/appsettings.json). |
| `Push:PublicKey`, `Push:PrivateKey` | The key pair behind phone notifications. In Key Vault they are `push-public-key` and `push-private-key`. Without them, notifications can't be turned on. Changing them signs every phone out until it is next opened. |
| `Maps:Key` | Azure Maps key that suggests addresses in the pickup forms. In Key Vault it is `maps-key`. Without it, the pickup address is a plain text box. |
| `KeyVault:Uri` | Load deployment secrets from Azure Key Vault. Conventional names use `--` for nested keys, for example `Stripe--SecretKey`. Existing aliases are listed in [AzureHosting.cs](../AirbaseBakery.UI/Infrastructure/AzureHosting.cs). |
| `DataProtection:BlobUri`, `DataProtection:KeyVaultKeyId` | Share the Data Protection key ring across instances and wrap it with a Key Vault key. |
| `Serilog:MinimumLevel` | Log verbosity. Logs are readable in development and JSON elsewhere. |

## Email with Resend

1. In Resend, add your domain under **Domains**, copy the DNS records it shows into your DNS host, and wait until it says **Verified**.
2. Create an API key with **Sending access** for that domain.
3. Set four values. Locally:

```powershell
dotnet user-secrets set "Email:Provider" "Resend" --project AirbaseBakery.UI
dotnet user-secrets set "Email:Resend:ApiKey" "re_..." --project AirbaseBakery.UI
dotnet user-secrets set "Email:From" "Airbase Bakery <hq@airbasebakery.com>" --project AirbaseBakery.UI
dotnet user-secrets set "Email:Owner" "you@example.com" --project AirbaseBakery.UI
```

When hosted, put the key in Key Vault as `resender-key`, and set `Email__Provider`, `Email__From`, and `Email__Owner` in App Service.

4. Restart the app and use **Send test** on the owner's Notifications page.

Customers' replies go to the `Email:From` address, so it must be a real inbox or forward to one. The app does not start when the provider is set but the key, sender, or owner address is missing. Mailings are sent in batches of up to 100 and slow down when Resend asks. Each recipient counts toward the Resend plan's sending limits.

The round sender picture in an inbox is not part of an email. `/brand/sender.svg` is the small built-in roll in the site's colors, whatever logo the emails use. To offer it to mail services, add a DNS TXT record named `default._bimi` with `v=BIMI1; l=https://<site address>/brand/sender.svg;`. Yahoo may show it like that; Gmail also needs a paid certificate.

## Payments with Stripe

For local testing, start the HTTPS profile and run `stripe login` followed by:

```powershell
stripe listen --forward-to https://localhost:7062/api/stripe/webhook
```

Save matching Stripe test keys, the signing secret printed by the CLI, and the local origin as user secrets:

```powershell
dotnet user-secrets set "Stripe:SecretKey" "sk_test_..." --project AirbaseBakery.UI
dotnet user-secrets set "Stripe:PublishableKey" "pk_test_..." --project AirbaseBakery.UI
dotnet user-secrets set "Stripe:WebhookSecret" "whsec_..." --project AirbaseBakery.UI
dotnet user-secrets set "Stripe:PublicOrigin" "https://localhost:7062" --project AirbaseBakery.UI
```

The checkout page uses Stripe's Payment Element for card entry while displaying the order, product photos, pickup date, and total on Airbase Bakery. The server creates each PaymentIntent from its saved order-price snapshot; card details stay with Stripe, and only the verified webhook marks an order paid. If a webhook is late, the page the customer is waiting on asks Stripe after about ten seconds (so local checkouts finish without the Stripe CLI too), and a timer does the same for payments older than 20 minutes. The publishable key must match the secret key's mode (`pk_test_` with `sk_test_`, or `pk_live_` with `sk_live_`).

Restart the app and check out with Stripe test card `4242 4242 4242 4242`, a future expiration date, and any CVC. The owner dashboard shows a **Stripe test mode** notice while a test key is in use.

For a hosted deployment, configure `Stripe__PublishableKey` and the public HTTPS origin in App Service settings, keep the secret and webhook signing keys in Key Vault or another secret store, and create the webhook endpoint at `/api/stripe/webhook`. Stripe can reach it while the site is closed. For new Payment Element checkouts, subscribe to `payment_intent.succeeded`, `payment_intent.canceled`, `charge.refunded`, `charge.dispute.created`, `charge.dispute.closed`, and `refund.failed`. Without `charge.refunded`, refunds made in Stripe's own dashboard never reach the shop, and without `charge.dispute.closed` a lost dispute still counts as a sale. Test the hosted checkout and webhook with test keys before switching to matching live keys; use the signing secret for the deployed endpoint.

## AI helper

The owner sets it up on the site, at the bottom of the **bake list**: choose Claude, ChatGPT, Gemini or another service that works like OpenAI's, and paste a key. The key is tried first, then stored in the database encrypted with Data Protection, so keep the Data Protection keys when moving the site or the owner has to paste it again. The recipe card is one message box with a photo attachment; the instructions for how to answer are added in `Core/Services/RecipeReader.cs`. Without it, pasted recipes are still read using simple rules.

## Deployment

The hosted setup uses Linux App Service with .NET 10, Azure SQL, private Blob Storage, Key Vault, and Resend. Grant the App Service managed identity Storage Blob Data Contributor for the storage it uses and Key Vault Secrets User for the configured vault. If Data Protection uses a Key Vault wrapping key, also grant Key Vault Crypto User. For Azure SQL identity authentication, create a database user for the app identity and grant it read/write access. Use a separate migration identity with schema-change permissions where appropriate. Create the private Data Protection container before deployment and point App Service health checks at `/healthz`. Turn on **HTTPS Only** in the App Service settings too.

In App Service environment variables, use `__` for nested configuration, such as `Database__Provider=SqlServer`, `Images__Provider=AzureBlob`, and `Email__Provider=Resend`. Set the required secret values in Key Vault. A new site starts closed; the owner opens it under **Store settings**, and that choice survives later deploys.

Only Development updates its database by itself. Elsewhere, do it before starting the app, using the deployment configuration and credentials:

```powershell
dotnet run --project AirbaseBakery.UI -c Release --no-launch-profile -- --migrate-database
dotnet publish AirbaseBakery.UI -c Release
```

`.github/workflows/deploy.yml` automates this on every push to `main` (a push to `dev` only runs the tests): it runs the tests, generates an idempotent SQL script from the SQL Server migrations, applies it to Azure SQL, and then deploys to App Service. Configure these in a GitHub `production` environment:

- Secrets `AZURE_CLIENT_ID`, `AZURE_TENANT_ID` and `AZURE_SUBSCRIPTION_ID` for an Entra app registration with a federated credential for this repository (OIDC, no stored password) and permission to deploy to the App Service.
- Secret `AZURE_SQL_CONNECTION_STRING` for a login with schema-change permissions. Allow GitHub runners through the Azure SQL firewall, or enable "Allow Azure services".
- Variable `AZURE_WEBAPP_NAME` for the App Service name.

For a manual deploy, deploy the publish output and verify owner sign-in, image storage, checkout, and Resend delivery.

