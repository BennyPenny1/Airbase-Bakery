# Airbase Bakery

Airbase Bakery is a pickup-only cinnamon roll shop. Customers browse bakes, choose a pickup date, pay in USD through Stripe, and send custom requests. The owner manages the storefront and tracks orders and costs from **Owner tools**. See [REQUIREMENTS.md](REQUIREMENTS.md) for the business requirements.

## Run locally

Install the .NET 10 SDK, then run these commands from the repository root:

```powershell
dotnet dev-certs https --trust
dotnet run --project AirbaseBakery.UI --launch-profile https
```

Open <https://localhost:7062>. Development creates and migrates a SQLite database at `AirbaseBakery.UI/airbasebakery.db` and stores uploaded images in `AirbaseBakery.UI/product-images/`. The development owner login and startup sync settings are in [appsettings.Development.json](AirbaseBakery.UI/appsettings.Development.json).

Maintenance mode is enabled in the checked-in settings. To browse the public storefront locally, run the following command and restart the app. You can also sign in as the owner to bypass maintenance.

```powershell
dotnet user-secrets set "Maintenance:Enabled" "false" --project AirbaseBakery.UI
```

Run the tests with `dotnet test`. The suite includes unit and integration tests. The live Key Vault smoke test is skipped unless `AIRBASE_KEY_VAULT_TEST_URI` is set and your Azure credentials can read the test vault.

## Owner tools

- **Dashboard** shows what needs attention and summarizes sales over the last 30 days.
- **Orders** contains the preparation queue, pickup calendar, custom requests, and recorded payments. The calendar links to paid pickups by date and offers a private `.ics` subscription. Use **Edit availability** to close or reopen pickup days.
- **My Bakes** manages prices, photos, visibility, minimum quantities, and optional per-roll production costs. Drag rows or use the arrows and save the order to change the shop and homepage display. Up to three bakes can be marked as favorites.
- **Financials** shows sales, recorded costs, and estimated net, with an income-and-expense chart, product margins, and a purchase log. A sale copies the bake's cost when created. Adjust the cost on the order or recorded payment. Older sales can have unknown costs. Flag purchases already included in bake costs to avoid deducting them twice.
- **Site content** edits the About Me copy, footer, and their verses, and manages homepage testimonials.
- **Gallery photos** controls the slideshow on the About page.

## Configuration

Keep production credentials in Azure Key Vault or another deployment secret store. Use .NET user secrets for local credentials.

| Setting | What it controls |
| --- | --- |
| `Database:Provider`, `ConnectionStrings:Store` | SQLite by default. Set the provider to `SqlServer` and supply a connection string for Azure SQL. |
| `OwnerSeed:Email`, `OwnerSeed:Password` | Create the first owner when none exists. An existing customer account with that email is never promoted. Keep `OwnerSeed:SyncExistingOwner` disabled outside development. |
| `Images:Provider`, `Images:LocalDirectory` | Local images default to `product-images` under the content root. Use `AzureBlob` for hosted storage. |
| `Images:BlobServiceUri`, `Images:ContainerName`, `Images:MaxPhotoBytes` | Azure Blob endpoint, private container (default `images`), and upload limit. |
| `Email:Provider`, `Email:Resend:ApiKey`, `Email:From`, `Email:Owner` | Set the provider to `Resend`, use a verified sender, and set the inbox for paid-order notifications. The Orders view shows email failures and offers a retry. |
| `Stripe:SecretKey`, `Stripe:WebhookSecret`, `Stripe:PublicOrigin` | Stripe Checkout credentials and public site origin without a path. |
| `Maintenance:Enabled`, `Maintenance:BackDate`, `Maintenance:OwnerAccessCode` | Public maintenance page, return date, and optional bypass code. Store the code as a secret. |
| `Contact:Channels`, `Branding`, `Privacy` | Public contact links, theme and logo, and privacy notice details. See [appsettings.json](AirbaseBakery.UI/appsettings.json). |
| `KeyVault:Uri` | Load deployment secrets from Azure Key Vault. Conventional names use `--` for nested keys, for example `Stripe--SecretKey`. Existing aliases are listed in [AzureHosting.cs](AirbaseBakery.UI/Infrastructure/AzureHosting.cs). |
| `DataProtection:BlobUri`, `DataProtection:KeyVaultKeyId` | Share the Data Protection key ring across instances and wrap it with a Key Vault key. |
| `Serilog:MinimumLevel` | Log verbosity. Logs are readable in development and JSON elsewhere. |

## Stripe checkout

For local testing, start the HTTPS profile and run `stripe login` followed by:

```powershell
stripe listen --forward-to https://localhost:7062/stripe/webhook
```

Save a Stripe test secret key, the signing secret printed by the CLI, and the local origin as user secrets:

```powershell
dotnet user-secrets set "Stripe:SecretKey" "sk_test_..." --project AirbaseBakery.UI
dotnet user-secrets set "Stripe:WebhookSecret" "whsec_..." --project AirbaseBakery.UI
dotnet user-secrets set "Stripe:PublicOrigin" "https://localhost:7062" --project AirbaseBakery.UI
```

Restart the app and check out with Stripe test card `4242 4242 4242 4242`, a future expiration date, and any CVC. The verified webhook marks the order paid.

For a hosted deployment, set the public HTTPS origin and create the webhook endpoint at `/stripe/webhook`. Disable maintenance mode for the end-to-end test so Stripe can reach the webhook. Subscribe to `checkout.session.completed`, `checkout.session.async_payment_succeeded`, `checkout.session.async_payment_failed`, and `checkout.session.expired`. Test the hosted checkout and the webhook before switching to live credentials. Use the signing secret for the deployed endpoint.

## Azure deployment

The hosted setup uses Linux App Service with .NET 10, Azure SQL, private Blob Storage, Key Vault, and Resend. Grant the App Service managed identity Storage Blob Data Contributor for the storage it uses and Key Vault Secrets User for the configured vault. If Data Protection uses a Key Vault wrapping key, also grant Key Vault Crypto User. For Azure SQL identity authentication, create a database user for the managed identity and grant the app read and write access. Use a separate migration identity with schema-change permissions where appropriate. Create the private Data Protection container before deployment and point App Service health checks at `/healthz`.

In App Service environment variables, use `__` for nested configuration, such as `Database__Provider=SqlServer`, `Images__Provider=AzureBlob`, and `Email__Provider=Resend`. Set the required secret values in Key Vault and use `Maintenance__Enabled=false` when the public storefront is ready.

Production migrations are explicit. Take a database restore point, then run these commands using the deployment configuration and credentials:

```powershell
dotnet run --project AirbaseBakery.UI -c Release --no-launch-profile -- --migrate-database
dotnet publish AirbaseBakery.UI -c Release
```

Deploy the publish output and verify owner sign-in, image storage, checkout, and Resend delivery. Redeploy the previous build if necessary. If the previous build is incompatible with the new schema, restore the database first.

## Database changes

The solution has two EF Core migration sets. Add both when changing the data model, using a `dotnet-ef` tool that matches the EF Core major version:

```powershell
dotnet ef migrations add YourMigration --project AirbaseBakery.Core --startup-project AirbaseBakery.UI --context StoreDbContext --output-dir Data/Migrations
dotnet ef migrations add YourMigration --project AirbaseBakery.Core --startup-project AirbaseBakery.UI --context SqlServerStoreDbContext --output-dir Data/SqlServerMigrations
```

For a SQLite-to-Azure SQL transfer, stop writes, back up SQLite, and migrate the target before copying data. Preserve identity values and copy parent tables before their dependents, including product photos, request photos, order items, recorded payments, and purchases. Keep the target's own migration history. Upload stored images under the same names and verify counts and owner workflows before switching traffic.

## Solution layout and licenses

| Project | Purpose |
| --- | --- |
| `AirbaseBakery.Core` | EF Core model and migrations, pricing, orders, calendar, storage, Stripe, and email services. |
| `AirbaseBakery.UI` | ASP.NET Core Razor Pages storefront, owner tools, web endpoints, and hosting configuration. |
| `AirbaseBakery.Tests` | NUnit tests for domain logic, application flows, and database migrations. |

License files for vendored browser libraries are kept alongside the assets in [wwwroot/lib](AirbaseBakery.UI/wwwroot/lib). For distributed publish artifacts, include the applicable license and notice files for the dependencies shipped, including SkiaSharp's native third-party notices.
