# Airbase Bakery

Storefront for a home cinnamon-roll bakery: customers browse bakes, fill a cart, choose a pickup date and pay with Stripe; the owner manages bakes, prices, pickup days, orders, custom requests and homepage photos. Business requirements live in [REQUIREMENTS.md](REQUIREMENTS.md).

## Solution layout

| Project | Purpose |
|---|---|
| `AirbaseBakery.Core` | Backend: EF Core data model and migrations (SQLite + SQL Server), domain services (cart pricing, pickup calendar, orders, Stripe, notifications, owner seeding) and integrations (`IImageStore`: local / Azure Blob; `IEmailDelivery`: SMTP / Azure Communication Services). No web types. |
| `AirbaseBakery.UI` | ASP.NET Core Razor Pages frontend and host: storefront, cart, owner tools (`/Owner`), image endpoint (`/media/{name}`), Stripe webhook (`/stripe/webhook`), health check (`/healthz`), Azure hosting glue. |
| `AirbaseBakery.Tests` | NUnit + Awesome Assertions. End-to-end page tests run the real app against in-memory SQLite. |

## Run locally

Requires the .NET 10 SDK.

```powershell
dotnet run --project AirbaseBakery.UI
dotnet test
```

In Development the app uses SQLite (`AirbaseBakery.UI/airbasebakery.db`), applies migrations automatically, and **seeds the owner account** from `appsettings.Development.json`:

- Email: `owner@airbasebakery.local`
- Password: `DevOwner!2026`

These development credentials only apply to the local database. Sign in and open **Owner tools** in the menu.

Images are stored in `AirbaseBakery.UI/product-images` (outside the web root). Logs are readable console lines (Serilog).

## Owner account (all environments)

At startup the app creates the owner account from `OwnerSeed:Email` and `OwnerSeed:Password` **if no owner exists yet**. Once an owner exists nothing happens, so the password can (and should) be changed afterwards in *Account settings*, and the seed secret removed. An existing customer account with the same email is never promoted (that would let someone register first and take over); the app logs an error instead. Public registration never grants owner rights.

## Configuration reference

| Setting | Purpose | Default |
|---|---|---|
| `Database:Provider` | `Sqlite` or `SqlServer` | `Sqlite` |
| `ConnectionStrings:Store` | Database connection string | `Data Source=airbasebakery.db` (content root) |
| `OwnerSeed:Email` / `OwnerSeed:Password` | First owner account (see above) | none |
| `Images:Provider` | `Local` or `AzureBlob` | `Local` |
| `Images:LocalDirectory` | Local image folder | `product-images` (content root) |
| `Images:BlobServiceUri` / `Images:ContainerName` | Blob account (managed identity) and private container | none / `images` |
| `Email:Provider` | `AzureCommunicationServices`, `Smtp`, or empty (no email; failures are shown to the owner with a retry button) | empty |
| `Email:From` / `Email:Owner` | Sender address / address that receives paid-order emails | none |
| `Email:AcsEndpoint` | ACS resource endpoint (managed identity) | none |
| `Email:Host`, `Port`, `Username`, `Password` | SMTP (STARTTLS) settings | port 587 |
| `Stripe:SecretKey`, `Stripe:WebhookSecret`, `Stripe:PublicOrigin` | Stripe Checkout (origin = public `https://` URL, no path) | none |
| `Contact:Channels` | Ordered list of contact buttons (`Name`, `Label`, `Url`: an `https://` link or an email address). Edit in `appsettings.json` to change Facebook or add Instagram etc. Entries with a blank or unsafe URL are hidden. | Facebook, Email (blank) |
| `Branding:LogoUrl`, `Branding:FaviconUrl` | Your own logo (replaces the built-in emblem everywhere) and browser-tab icon. Put the files in `AirbaseBakery.UI/wwwroot/img/` and use e.g. `/img/logo.png`, or an `https://` URL. | built-in emblem, `/favicon.ico` |
| `Branding:Colors:*` | Theme colors as `#hex`: `Primary` (shades are derived), `PrimaryDark`, `Accent`, `AccentText`, `Highlight`, `Sand`, `Background`, `Text`. Blank keeps the olive theme. | olive theme |
| `Privacy:*` | Business name, owner name, location, privacy email (defaults to the email contact) and "last updated" date shown in the privacy notice (`Pages/Privacy.cshtml`). | see `appsettings.json` |
| `KeyVault:Uri` | Load secrets from Key Vault (`Stripe--SecretKey` → `Stripe:SecretKey`) | none |
| `DataProtection:BlobUri` / `DataProtection:KeyVaultKeyId` | Shared Data Protection key ring (blob) wrapped by a Key Vault key | local keys |
| `Serilog:MinimumLevel:*` | Log levels | Information |

Never commit secrets. In Azure, keep them in Key Vault and grant the App Service managed identity access.

## Azure hosting

Target architecture: **App Service** (Linux, .NET 10) → **Azure SQL Database**, **Blob Storage** (private images + Data Protection keys), **Key Vault** (secrets + key-wrapping key), **Azure Communication Services Email**, logs to **Azure Monitor**. Stripe remains the payment provider. Everything authenticates with the App Service **system-assigned managed identity**.

Suggested starting tiers for low traffic (check current pricing in the Azure calculator; costs are not fixed and vary by region):

| Resource | Starting point |
|---|---|
| App Service plan | Basic B1 (Linux); enable *Always On* |
| Azure SQL Database | General Purpose **serverless** with auto-pause, or Basic DTU |
| Storage account | Standard LRS, hot tier |
| Key Vault | Standard |
| Communication Services Email | Pay per email; Azure-managed domain for testing, custom domain for production |
| Log Analytics | Pay per GB; set a daily cap |

### One-time setup

1. Create the resource group and the resources above. Enable the web app's system-assigned identity.
2. Grant the identity: **Storage Blob Data Contributor** on the storage account; **Key Vault Secrets User** and **Key Vault Crypto User** on the vault; an Azure SQL database user (`CREATE USER [<app-name>] FROM EXTERNAL PROVIDER; ALTER ROLE db_datareader/db_datawriter/db_ddladmin ADD MEMBER [<app-name>];`); **Communication and Email Service Owner** (or a custom role with send permission) on the ACS resource.
3. In Key Vault create secrets `OwnerSeed--Email`, `OwnerSeed--Password`, `Stripe--SecretKey`, `Stripe--WebhookSecret`, and an RSA key (e.g. `dataprotection`).
4. Create a blob container `dataprotection` (private). The `images` container is created automatically (private).
5. ACS Email: connect a domain (Azure-managed for testing; for production verify the business domain and add the SPF, DKIM and DMARC records ACS shows), and add the sender address, e.g. `orders@<domain>`.
6. App settings on the web app:

   ```text
   ASPNETCORE_ENVIRONMENT=Production
   Database__Provider=SqlServer
   ConnectionStrings__Store=Server=tcp:<server>.database.windows.net;Database=<db>;Authentication=Active Directory Default;Encrypt=True
   KeyVault__Uri=https://<vault>.vault.azure.net/
   Images__Provider=AzureBlob
   Images__BlobServiceUri=https://<account>.blob.core.windows.net
   DataProtection__BlobUri=https://<account>.blob.core.windows.net/dataprotection/keys.xml
   DataProtection__KeyVaultKeyId=https://<vault>.vault.azure.net/keys/dataprotection
   Email__Provider=AzureCommunicationServices
   Email__AcsEndpoint=https://<acs>.communication.azure.com
   Email__From=orders@<domain>
   Email__Owner=<owner inbox>
   Stripe__PublicOrigin=https://<public host>
   Contact__Channels__1__Url=<public business email>
   ```

7. Health check: set App Service *Health check* path to `/healthz`. Enable App Service logs / diagnostic settings to send console logs (JSON) to Log Analytics.

### Deploy and migrate

Production never migrates on startup (several instances could race). For each release that contains migrations:

1. Take a restore point: Azure SQL has automatic point-in-time restore; note the time before migrating (or export a `.bacpac`).
2. Apply migrations from a trusted machine with access to the database, using the production settings:
   `dotnet run --project AirbaseBakery.UI -c Release -- --migrate-database`
   or generate a reviewed script:
   `dotnet ef migrations script --idempotent --context SqlServerStoreDbContext --project AirbaseBakery.Core --startup-project AirbaseBakery.UI -o migrate.sql`.
3. Deploy the app (`dotnet publish AirbaseBakery.UI -c Release`, then zip deploy or GitHub Actions).
4. Rollback: redeploy the previous build; if the schema change is incompatible, restore the database to the restore point.

If migrations are pending, the app logs a warning and skips owner seeding until they are applied.

### Adding a migration

SQLite and SQL Server have separate migration sets; add both for every model change:

```powershell
$ef = 'dotnet ef --project AirbaseBakery.Core --startup-project AirbaseBakery.UI'
iex "$ef migrations add <Name> --context StoreDbContext --output-dir Data/Migrations"
iex "$ef migrations add <Name> --context SqlServerStoreDbContext --output-dir Data/SqlServerMigrations"
```

`DatabaseMigrationTests` fail if either set falls behind the model.

### Moving existing SQLite data to Azure SQL (manual, untested end to end)

Stop the app and back up the SQLite file. Create the empty Azure SQL schema with `--migrate-database`. Copy rows table by table (e.g. CSV export, then `bcp` / Azure Data Studio import) in dependency order: `AspNetRoles`, `AspNetUsers`, other `AspNet*` tables, `Products`, `StoreSettings`, `BlockedDates`, `GalleryImages`, `Orders`, `OrderItems`, `StripeEvents`, `CustomRequests`. Skip `__EFMigrationsHistory`; use `SET IDENTITY_INSERT` for identity columns. Upload the files from `product-images` to the `images` container with the same names. Verify row counts, an owner sign-in and a past order before switching traffic.

## Stripe

The checkout and webhook code is complete; it needs a Stripe account and three settings. Until they are set, customers can fill a cart but checkout shows "temporarily unavailable", and the owner dashboard shows a warning.

### 1. Test locally (no real money)

1. Create a Stripe account at <https://dashboard.stripe.com> and stay in **Test mode**. Copy the **secret key** (`sk_test_...`) from *Developers → API keys*.
2. Install the [Stripe CLI](https://docs.stripe.com/stripe-cli), run `stripe login`, then forward webhooks to the local HTTPS port and copy the signing secret it prints (`whsec_...`):

   ```powershell
   stripe listen --forward-to https://localhost:7062/stripe/webhook
   ```

3. Store the settings as user secrets (kept outside the repo):

   ```powershell
   dotnet user-secrets set "Stripe:SecretKey" "sk_test_..." --project AirbaseBakery.UI
   dotnet user-secrets set "Stripe:WebhookSecret" "whsec_..." --project AirbaseBakery.UI
   dotnet user-secrets set "Stripe:PublicOrigin" "https://localhost:7062" --project AirbaseBakery.UI
   ```

4. Run with the HTTPS profile (`dotnet run --project AirbaseBakery.UI --launch-profile https`), add rolls to the cart, check out and pay with card `4242 4242 4242 4242` (any future expiry, any CVC). The order shows as **Paid** in *Owner tools → Orders* once the webhook arrives. Also try cancelling on the Stripe page.

### 2. Production

1. Complete Stripe account activation (business details, bank account for payouts).
2. In *Developers → Webhooks*, add the endpoint `https://<your-domain>/stripe/webhook` with the events `checkout.session.completed`, `checkout.session.async_payment_succeeded`, `checkout.session.async_payment_failed` and `checkout.session.expired`. Copy its signing secret.
3. Put `Stripe--SecretKey` and `Stripe--WebhookSecret` in Key Vault, and set the app setting `Stripe__PublicOrigin=https://<your-domain>`.
4. Do a full test-mode run on the deployed site first, then swap in the live key (`sk_live_...`) and the live webhook's secret. The dashboard's "test mode" notice disappears with live keys.

Payment is confirmed only by the signature-verified webhook, never by the redirect back to the site. Checkout is USD, pickup only.

## Logging

Serilog behind `ILogger<T>`. Development: readable console. Elsewhere: one JSON object per event on stdout (App Service log stream / Azure Monitor). Request logging records method, path, status and duration only; query strings, headers, bodies, Stripe payloads and secrets are never logged.

## Licensing note

Uploads are decoded and re-encoded to PNG with SkiaSharp (MIT; Linux native assets included for App Service), which strips metadata and applies camera orientation. Stripe uses the official Stripe.net SDK.

## Not yet verified

No real Azure resources, Stripe account, email domain or production deployment has been exercised by this repository. Azure Blob, ACS email, Key Vault and Data Protection integrations are covered only by construction/selection tests and must be smoke-tested after provisioning. Identity email confirmation and password-reset emails are not configured.
