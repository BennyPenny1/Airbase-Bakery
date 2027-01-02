# How the code is organized

What each part does and where it lives. What the site promises is in [RULES.md](RULES.md), and how it looks in [DESIGN.md](DESIGN.md).

## Projects and licenses

| Project | Purpose |
| --- | --- |
| `AirbaseBakery.Core` | EF Core model and migrations, pricing, orders, calendar, storage, Stripe, and email services. |
| `AirbaseBakery.UI` | ASP.NET Core Razor Pages storefront, owner tools, web endpoints, and hosting configuration. |
| `AirbaseBakery.Tests` | NUnit tests for domain logic, application flows, and database migrations. |

License files for vendored browser libraries are kept alongside the assets in [wwwroot/lib](../AirbaseBakery.UI/wwwroot/lib). For distributed publish artifacts, include the applicable license and notice files for the dependencies shipped, including SkiaSharp's native third-party notices.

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

## Running it locally

Development creates its SQLite database at `AirbaseBakery.UI/airbasebakery.db`; uploaded images go in `AirbaseBakery.UI/product-images/`. Before settings are first saved, this also turns off the maintenance page, after a restart:

```powershell
dotnet user-secrets set "Maintenance:Enabled" "false" --project AirbaseBakery.UI
```

## Tests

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

Live webhook delivery and the browser Payment Element are not covered; use the Stripe CLI steps in [SETUP.md](SETUP.md#payments-with-stripe) for those.

## Owner tools

- **Dashboard** lists what needs the owner under "Needs you", then the next bake, upcoming pickup dates and first-time setup steps.
- **Orders** lists every order. One goes from paid to picked up (or not picked up), and can be refunded here.
- **Pickup dates** and **Add a pickup date**: a new date starts as a copy of the last one, a week later, so usually only the day needs checking. It can email subscribers.
- **Fill orders** takes the owner through a date in order: **Bake** (`Owner/Planner`), **Box** (`Owner/Labels`), **Pickup** (`Owner/VerifyOrder`). The steps are in `_PickupBar.cshtml`. Bake shows what to bake with what customers wrote about it, a ticket for every dough, filling and icing those orders need (`Core/Services/BakeTickets.cs`), and the shopping list. Under them, **Put it together** has a row for each bake with its own steps for turning those into the finished bake. **Kitchen mode** on a ticket or a row opens that one recipe in big text, with steps to tick off and notes for next time, and keeps the screen on. **Cookbook** has every recipe, and links to what ingredients cost. **Clean up** at the top suggests bakes to link to a saved part, doubles to merge and ingredients written two ways (`Core/Services/RecipeCleanup.cs`, no AI). With the AI helper on, **Split with AI** splits a long list into parts (`Core/Services/RecipeSplitter.cs`); the AI only groups ingredients and never sees a way to change amounts. A recipe is the same one wherever it is edited (`UI/Pages/Owner/BakeRecipes.cs`). Bakes can share a dough, filling or icing, and `Core/Services/RecipeLinks.cs` recognizes one the owner already has when a recipe is read.
- **Requests** (private pickups and custom bakes) need an account to send; visitors see the options and a sign-in prompt. They are priced or declined here; the customer gets a link to pay. Bake requests for next time are counted here too.
- **Messages** holds every conversation, longest wait first.
- **Notifications** sends announcements by email and to phones that added the site, with a test email first, and is where the owner chooses what they hear about. **Promos** makes offers: a percentage off, dollars off when they spend enough (with optional bigger steps, and an order gets the highest it reaches), buy some and get the cheapest free, or a free gift, always by a code. The main promo is in the banner, and two can never share a day. A new one's email can wait for its first morning (`Core/Services/PromoMailing.cs`). Each customer gets one code or reward per pickup date, however many times they order for it, and a free bake is always the cheapest of everything they ordered for that date: adding a cheaper one later charges the difference. They can switch to another offer while adding to an order: it covers the whole date, the old one is paid back, and a reward's points return after the pickup. It is all worked out in `Core/Services/Promotions.cs`. An order that ends up free skips Stripe. **Loyalty rewards** is the points program (`Core/Services/Loyalty.cs`): paid orders earn, refunds take back, and a reward someone gets becomes a promo code only they can use, once. The reward is a free bake, the cheapest one, and `RewardMath` works out the example the owner sees next to its price. Both show as costs of their own in Financials.
- **Catalog** manages bakes: photos, prices, costs, recipes, order and up to five favorites, which are on the homepage when no pickup date is open.
- **Financials** shows sales, costs and estimated net, and is where payments taken outside the shop are recorded. A sale keeps the bake's cost from when it was made. Mark purchases already included in bake costs so they aren't deducted twice.
- **Seasons** has a page for each holiday: its look, its discount and its message. A message is off until the owner turns it on. It goes once a season to everyone who signed up for news and offers, after 9 AM once something can be ordered (`Core/Services/SeasonMessages.cs`). A season's discount is a promo that runs for the season's dates and is the main one.
- **Content & photos**, **Theme & logos** and **Store settings** change the site itself. Customers can review an order once it is picked up; **Content & photos** is where a review is approved before the homepage can show it (one at a time, picked at random). **Content & photos** also opens shop pages for changing words in place.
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

The site has its own pages for signing in, registering, confirming an email, resetting a password, two-step sign-in, changing email or password, pickup alerts, and downloading or deleting your data. They are in `AirbaseBakery.UI/Areas/Identity/Pages/Account`. The built-in Identity pages they replace are switched off in `RazorPagesConfiguration.cs`; add any other unused one to that list.

## CSS

Global CSS lives in `AirbaseBakery.UI/wwwroot/css/source`. Each build joins it with Bootstrap into `wwwroot/css/site.min.css`, which Git ignores. To add a file, list it as a `CssBundleSource` in `AirbaseBakery.UI/Build/Css.props`, at the position the cascade needs. Styles for one page go next to it in `.cshtml.css`.

