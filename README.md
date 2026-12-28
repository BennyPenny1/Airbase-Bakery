# Airbase Bakery

Airbase Bakery is a pickup-only cinnamon roll shop. Customers browse bakes, choose a pickup date, pay in USD through Stripe, send requests, and message the bakery. The owner runs everything from **Owner tools**.

## Run locally

Install the .NET 10 SDK, then run these commands from the repository root:

```powershell
dotnet dev-certs https --trust
dotnet run --project AirbaseBakery.UI --launch-profile https
```

Open <https://localhost:7062>. Development creates its SQLite database at `AirbaseBakery.UI/airbasebakery.db`; uploaded images go in `AirbaseBakery.UI/product-images/`. To start over, stop the app and delete the database file. The development owner login is in [appsettings.Development.json](AirbaseBakery.UI/appsettings.Development.json).

If you see the maintenance page, sign in as the owner, or turn it off and restart:

```powershell
dotnet user-secrets set "Maintenance:Enabled" "false" --project AirbaseBakery.UI
```

Run the tests with `dotnet test`. The suite is offline and needs no credentials: `Unit` tests cover pure logic, `Integration` tests run the real app (or its services) against in-memory SQLite, and Stripe's HTTP API is replaced by a fake. Tests that need real external services live in `AirbaseBakery.Tests/Live` and carry the `Live` category. They are reported as skipped unless you opt in with an environment variable (`AIRBASE_KEY_VAULT_TEST_URI` for the Key Vault smoke test, `AIRBASE_STRIPE_TEST_SECRET_KEY` for the Stripe tests below). To exclude them explicitly, run `dotnet test --filter "Category!=Live"`.

### Live Stripe tests

`StripeLiveCheckoutTests` call Stripe's real test-mode API: one creates a PaymentIntent directly, and one runs the app through cart, order, and `/Checkout` to confirm a real client secret is rendered. They are skipped unless `AIRBASE_STRIPE_TEST_SECRET_KEY` is set, and they fail fast if the key does not start with `sk_test_`. No money moves, and created PaymentIntents are cancelled afterwards. `AIRBASE_STRIPE_TEST_PUBLISHABLE_KEY` is optional because the page only echoes it. Instead of the secret-key variable, you can set `AIRBASE_KEY_VAULT_TEST_URI` to a test vault holding `Stripe--SecretKey` (and optionally `Stripe--PublishableKey`); this needs Azure credentials such as `az login`, and the environment variable wins if both are set.

```powershell
$env:AIRBASE_STRIPE_TEST_SECRET_KEY = "sk_test_..."
dotnet test --filter Category=Stripe

# or read the test keys from a Key Vault
$env:AIRBASE_KEY_VAULT_TEST_URI = "https://<test-vault>.vault.azure.net/"
dotnet test --filter Category=Stripe
```

Live webhook delivery and the browser Payment Element are not covered; use the Stripe CLI steps below for those.

## CSS organization

Global CSS lives in `AirbaseBakery.UI/wwwroot/css/source`. Each build joins it with Bootstrap into `wwwroot/css/site.min.css`, which Git ignores. To add a file, list it as a `CssBundleSource` in `AirbaseBakery.UI/Build/Css.props`, at the position the cascade needs. Styles for one page go next to it in `.cshtml.css`.

## Owner tools

- **Dashboard** lists what needs the owner under "Needs you", then the next bake, upcoming pickup dates and first-time setup steps.
- **Orders** moves paid orders from to make, to ready, to picked up. Marking one ready emails its customer; **All … are ready: tell everyone** does that for a whole day. It also has the calendar with a private `.ics` subscription, labels for the boxes (an order can be split over several), and a check for confirmation codes.
- **Pickup dates** and **Add a pickup date**: a new date starts as a copy of the last one, a week later, so usually only the day needs checking. It can repeat weekly and email subscribers.
- **Fill orders** takes the owner through a date in order: **Bake** (`Owner/Planner`), **Box** (`Owner/Labels`), **Pickup** (`Owner/VerifyOrder`). The steps are in `_PickupBar.cshtml`. Bake shows what to bake with what customers wrote about it, a ticket for every dough, filling and icing those orders need (`Core/Services/BakeTickets.cs`), and the shopping list. Under them, **Put it together** has a row for each bake with its own steps for turning those into the finished bake. **Kitchen mode** on a ticket or a row opens that one recipe in big text, with steps to tick off and notes for next time, and keeps the screen on. **Cookbook** has every recipe, and links to what ingredients cost. **Clean up** at the top suggests bakes to link to a saved part, doubles to merge and ingredients written two ways (`Core/Services/RecipeCleanup.cs`, no AI). With the AI helper on, **Split with AI** splits a long list into parts (`Core/Services/RecipeSplitter.cs`); the AI only groups ingredients and never sees a way to change amounts. A recipe is the same one wherever it is edited (`UI/Pages/Owner/BakeRecipes.cs`). Bakes can share a dough, filling or icing, and `Core/Services/RecipeLinks.cs` recognizes one the owner already has when a recipe is read.
- **Requests** (private pickups and custom bakes) need an account to send; visitors see the options and a sign-in prompt. They are priced or declined here; the customer gets a link to pay. Bake requests for next time are counted here too.
- **Messages** holds every conversation, longest wait first.
- **Notifications** sends announcements by email and to phones that added the site, with a test email first, and is where the owner chooses what they hear about. **Promos** makes offers: a percentage off, dollars off when they spend enough (with optional bigger steps, and an order gets the highest it reaches), buy some and get the cheapest free, or a free gift, always by a code. The main promo is in the banner, and two can never share a day. A new one's email can wait for its first morning (`Core/Services/PromoMailing.cs`). Each customer gets one code or reward per pickup date, however many times they order for it, and a free bake is always the cheapest of everything they ordered for that date: adding a cheaper one later charges the difference. They can switch to another offer while adding to an order: it covers the whole date, the old one is paid back, and a reward's points return after the pickup. It is all worked out in `Core/Services/Promotions.cs`. An order that ends up free skips Stripe. **Loyalty rewards** is the points program (`Core/Services/Loyalty.cs`): paid orders earn, refunds take back, and a reward someone gets becomes a promo code only they can use, once. The reward is a free roll, and `RewardMath` works out the example the owner sees next to its price. Both show as costs of their own in Financials.
- **Catalog** manages bakes: photos, prices, costs, recipes, order and up to five homepage favorites.
- **Financials** shows sales, costs and estimated net, and is where payments taken outside the shop are recorded. A sale keeps the bake's cost from when it was made. Mark purchases already included in bake costs so they aren't deducted twice.
- **Seasons** has a page for each holiday: its look, its discount and its message. A message is off until the owner turns it on. It goes to everyone once, the first morning of the season when something can be ordered, and waits until then (`Core/Services/SeasonMessages.cs`). A season's discount is a promo that runs for the season's dates and is the main one.
- **Content & photos**, **Theme & logos** and **Store settings** change the site itself. Customers can review an order once it is picked up; **Content & photos** is where a review is approved before it shows on the homepage. **Content & photos** also opens shop pages for changing words in place.
- Signed in as the owner, every page is an admin tool: shop pages lead to their admin version (`AdminModeMiddleware`). **See site as customer** at the bottom of the menu opens the shop exactly as customers get it.

## Messages and emails

Each order and request has one conversation; the contact form starts one too. Customers open theirs from their account or from the private link in an email, so guests can reply without signing in.

- A customer's message emails `Email:Owner` once, then stays quiet until the owner answers or marks it done.
- The owner's reply is emailed to the customer.
- Customers are also emailed when they order, before their pickup (`PickupReminders`: the evening before, or the times they chose under Notifications), when a request arrives, is priced or is declined, and when an order is refunded here (not in Stripe's dashboard).
- The owner is also emailed about new requests, paid requests, and once when ordering for a pickup date closes.

`Attention` counts what is waiting, for the menu, header and dashboard alike. Orders whose confirmation email never went out are counted there, with a button to send it.

The code is in `Conversations`, `OrderProgress`, `OrderNotifications` and `CustomerEmails` in `AirbaseBakery.Core/Services`, and `Attention` in `AirbaseBakery.UI/Infrastructure`. Change an order's progress only through `OrderProgress`, so a custom order's request stays in step.

## Accounts

The site has its own pages for signing in, registering, resetting a password, two-step sign-in, changing email or password, pickup alerts, and downloading or deleting your data. They are in `AirbaseBakery.UI/Areas/Identity/Pages/Account`. The built-in Identity pages they replace are switched off in `RazorPagesConfiguration.cs`; add any other unused one to that list.

## Configuration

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
| `Store:TimeZoneId` | Store calendar time zone for sale and pickup dates; defaults to `Europe/London`. Use a server-supported time zone ID and restart the app after changing it. The environment variable is `Store__TimeZoneId`. |
| `Store:Location`, `Store:Channels`, `Branding:LogoUrl`, `Privacy` | Public contact links, a fallback logo, and privacy notice details. Colors and logos are chosen in the owner tools under Theme & logos. See [appsettings.json](AirbaseBakery.UI/appsettings.json). |
| `Push:PublicKey`, `Push:PrivateKey` | The key pair behind phone notifications. In Key Vault they are `push-public-key` and `push-private-key`. Without them, notifications can't be turned on. Changing them signs every phone out until it is next opened. |
| `Maps:Key` | Azure Maps key that suggests addresses in the pickup forms. In Key Vault it is `maps-key`. Without it, the pickup address is a plain text box. |
| `KeyVault:Uri` | Load deployment secrets from Azure Key Vault. Conventional names use `--` for nested keys, for example `Stripe--SecretKey`. Existing aliases are listed in [AzureHosting.cs](AirbaseBakery.UI/Infrastructure/AzureHosting.cs). |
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

## AI helper

The owner sets it up on the site, at the bottom of the **bake list**: choose Claude, ChatGPT, Gemini or another service that works like OpenAI's, and paste a key. The key is tried first, then stored in the database encrypted with Data Protection, so keep the Data Protection keys when moving the site or the owner has to paste it again. The recipe card is one message box with a photo attachment; the instructions for how to answer are added in `Core/Services/RecipeReader.cs`. Without it, pasted recipes are still read using simple rules.

## Stripe Payment Element checkout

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

## Azure deployment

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

## Database changes

The live database holds real orders, so it only ever changes through migrations. When the data model changes, add one for each provider, SQLite and SQL Server, with the same name, from the repository root:

```powershell
dotnet ef migrations add AddGiftNote --project AirbaseBakery.Core --startup-project AirbaseBakery.UI --context StoreDbContext --output-dir Data/Migrations --configuration Release
dotnet ef migrations add AddGiftNote --project AirbaseBakery.Core --startup-project AirbaseBakery.UI --context SqlServerStoreDbContext --output-dir Data/SqlServerMigrations --configuration Release
```

- Read both files before committing. EF writes a rename as a drop and an add, which loses the data; use `RenameColumn` or `RenameTable` instead.
- The deploy changes the database a few minutes before the new version starts, so the old version must still work with it. Give new columns a default or let them be empty, and drop a column only in a later release than the one that stops using it.
- Never change a migration that has reached `main`. To undo one, add another.
- The tests fail when the model and the migrations don't match.

A local SQLite database is updated on the next Development start and keeps its data. `dotnet-ef` must match the EF Core major version. Azure SQL keeps backups it can restore to a chosen minute, under **Restore** on the database in the Azure portal.

## Solution layout and licenses

| Project | Purpose |
| --- | --- |
| `AirbaseBakery.Core` | EF Core model and migrations, pricing, orders, calendar, storage, Stripe, and email services. |
| `AirbaseBakery.UI` | ASP.NET Core Razor Pages storefront, owner tools, web endpoints, and hosting configuration. |
| `AirbaseBakery.Tests` | NUnit tests for domain logic, application flows, and database migrations. |

License files for vendored browser libraries are kept alongside the assets in [wwwroot/lib](AirbaseBakery.UI/wwwroot/lib). For distributed publish artifacts, include the applicable license and notice files for the dependencies shipped, including SkiaSharp's native third-party notices.
