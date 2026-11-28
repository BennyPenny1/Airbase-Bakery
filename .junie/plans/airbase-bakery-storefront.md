---
sessionId: session-261127-232052-puq8
---

# Requirements

### Storefront and owner experience
- Refresh the responsive storefront with olive green as the primary color and a warmer, more visibly military-family-inspired bakery identity; preserve accessibility and existing faith and family character.
- Add a slideshow at the bottom of the homepage with separately managed photos. Owners can add, remove and reorder gallery images; handle an empty gallery gracefully and provide accessible controls.
- Fix the products database error and support a reliable first run and deployment without losing existing data.
- Preserve customer accounts, owner authorization, USD Stripe checkout, free pickup, configurable three-day default notice and blocked dates, contact-first delivery and early orders, custom requests, and paid-order notifications.
- Maintain a committed requirements document reflecting these requirements and the existing business decisions.

### Hosting and tooling
- Target Azure App Service, Azure SQL, Azure Blob Storage, Key Vault and Azure Communication Services email; retain Stripe for payments. Avoid committing secrets and document service costs, prerequisites and configuration.
- Use NUnit and Awesome Assertions for tests and Serilog for application logging.

# Technical Design

### Current implementation and decisions
- `Program.cs` configures EF Core SQLite, Identity and Razor Pages; `CatalogModel.OnGetAsync` queries `Products`. The reported `no such table: Products` means the active database lacks that table: missing migrations or a different SQLite path are likely, not yet proven. `README.md` currently requires manual migration, while `IdentityTests` explicitly migrates an in-memory database.
- Keep the single Razor Pages application and existing owner policy. Use SQLite for local development and tests, Azure SQL for deployed data; maintain provider-specific migrations and a controlled, one-time deployment migration process. Do not delete, recreate or silently overwrite existing databases. Document backup and explicit migration of any existing SQLite data, including Identity and orders, before switching providers.
- Store product and gallery images in private Azure Blob Storage in production, with a local development implementation; retain `ProductImages` upload validation and authorized access semantics. Use Azure Communication Services email for paid-order notifications, preserving retry and status tracking. Stripe Checkout and signed webhook behavior remain unchanged.
- Configure Serilog through the existing `ILogger<T>` abstraction, with structured console output for App Service and Azure Monitor/Application Insights integration; never log secrets or payment payloads. Persist Data Protection keys across instances in protected Azure storage, with Key Vault protection and managed identity where supported.

### Components and files
- Update `AirbaseBakery/Program.cs`, `AirbaseBakery.csproj`, configuration, `Data/StoreDbContext.cs` and provider-specific `Data/Migrations/` for database providers, safe initialization and deployment. Use a deterministic local database path, apply migrations in development before requests and fail clearly on migration errors; apply production migrations as an explicit deployment step, not concurrently on app startup.
- Update `Services/ProductImages.cs`, `Pages/Catalog.cshtml.cs` and owner product handlers for asynchronous image storage; add blob/local storage services. Add a gallery entity and migrations, owner-only management page, and homepage gallery query/rendering in `Pages/Index.cshtml.cs` and `Index.cshtml` with existing Bootstrap carousel or equivalent keyboard-accessible controls, alt text and reduced-motion behavior.
- Update `wwwroot/css/site.css`, shared layout and homepage/about/catalog presentation for consistent olive styling, readable contrast and mobile layouts.
- Replace SMTP implementation in `Services/OrderNotifications.cs` with Azure Communication Services while retaining paid-only retry semantics; configure Azure credentials through managed identity or Key Vault references. Configure Serilog in `Program.cs`.
- Convert `AirbaseBakery.Tests/IdentityTests.cs`, `CheckoutTests.cs` and the test project from xUnit to NUnit and Awesome Assertions without removing coverage. Add tests for first-run migration, provider compatibility, gallery authorization and storage, email and logging behavior.
- Add `REQUIREMENTS.md`; update `README.md` with Azure provisioning, local setup, migration and existing-data transfer, backup/restore, secrets, email domain verification, Stripe webhook and launch checklist. No real Azure resources, account credentials or domain are assumed available.

### Architecture
```mermaid
graph LR
Users --> App[Razor Pages on App Service]
App --> DB[Azure SQL]
App --> Blob[Private Blob Storage]
App --> Vault[Key Vault]
App --> Email[Azure Communication Services]
App --> Monitor[Azure Monitor]
App --> Stripe[Stripe Checkout]
Stripe --> Webhook[Verified webhook]
Webhook --> DB
Webhook --> Email
```

### Risks and validation
- SQLite and SQL Server migrations differ; verify fresh schemas for each provider and document tested transfer rather than treating SQLite migrations as SQL Server migrations. Production migration requires backup, deployment coordination and rollback instructions.
- Test a clean local startup and catalog request, plus existing database preservation and wrong-path diagnostics. Validate owner-only gallery changes, image limits, empty/single/multiple slides, responsive layouts and accessibility.
- Run the full converted test suite, checking existing payment, permissions and notification regressions. Use fakes for Azure integrations and perform Azure SQL/Blob/email/Stripe integration smoke tests only when credentials and resources are available; report unverified external dependencies.

# Paused Implementation Steps (reference only)

### Step 1: Repair database setup and establish Azure SQL support
Fresh local and Azure databases can be initialized safely before catalog access.
- Diagnose the actual SQLite path and migration state behind the reported error; prevent recurrence with deterministic development initialization and clear diagnostics.
- Add SQL Server provider configuration and separate migrations, preserving existing data and documenting explicit deployment migration and transfer procedures.
- Validate clean local catalog startup and both provider migration paths, using Azure SQL only when available.

###   Step 2: Convert tests and configure structured logging
The existing regression suite uses NUnit and Awesome Assertions, and application logs use Serilog.
- Convert both test files and dependencies without dropping coverage; add relevant migration regressions.
- Configure structured Serilog output and Azure monitoring with secret-safe logging; validate configuration and run the suite.

###   Step 3: Deliver olive branding and owner-managed homepage gallery
The storefront has a military-family-inspired olive theme and an independently managed homepage slideshow.
- Update shared styles and pages, ensuring responsive contrast and accessible controls.
- Add gallery persistence, owner-authorized image management and homepage rendering; cover empty and populated galleries and access control.

###   Step 4: Integrate Azure storage, email and secure hosting
Production images, paid-order notifications and application secrets use Azure services while Stripe remains the payment provider.
- Implement private Blob image storage for products and gallery, persistent protected Data Protection keys, Key Vault configuration and Azure Communication Services email with retry behavior.
- Test storage and notification failure paths with fakes; smoke-test real integrations only when configured.

###   Step 5: Document requirements and deployment
The repository records agreed product requirements and practical Azure launch instructions.
- Create `REQUIREMENTS.md` covering preserved storefront behavior and all new decisions.
- Update `README.md` for Azure resources, costs, configuration, migration, backups, domain email and end-to-end verification; mark external setup that remains unverified.


# Agent Handoff: Current Context

### Purpose and status
The user asked to pause implementation and provide a substantial handoff for another agent. The original storefront was implemented earlier; the Azure/branding follow-up above was approved, then implementation began but was interrupted. Do not treat its delivery steps as complete. Inspect the current working tree and any ongoing delegated work before resuming; preserve uncommitted changes and do not assume that previous test results cover current code. This plan file is the immediate handoff; a durable repository document remains a future deliverable.

### Business and product decisions
- Airbase Bakery is a small home cinnamon-roll bakery in the Mildenhall/St Edmunds area of England, run by a stay-at-home mother and military spouse. Branding should convey military-family life, Christian faith and warmth; prioritize olive green over the original brown palette.
- Sell varied cinnamon-roll flavors in USD through Stripe. Customers have accounts, choose product quantities and request a pickup date. Free pickup is the only online checkout fulfillment. Default notice is three calendar days in UK time; the owner can change notice and block/reopen dates. For earlier orders, direct customers to contact the bakery.
- Delivery means the owner may deliver personally, but customers must contact her *before* ordering; do not accept delivery checkout, calculate a radius, or collect delivery fees online. The earlier 10-mile suggestion was superseded by this decision.
- Include a final catalog card for custom-order requests, opening a form for contact details, approximate date and description. Encourage sign-in but do not require it. Owners review requests in their dashboard.
- Contact Facebook: https://www.facebook.com/p/Airbase-Bakery-61594986096476/. The business email and domain are not yet established; use placeholders/configuration and provide DNS/provider setup steps. Mildenhall is not a verified pickup address; do not present it as one.
- Owner access is a password-protected Identity account with server-enforced owner authorization; public registration must not grant owner permissions. Owner tools cover listings and images, availability, orders and custom requests. Paid orders should appear in the dashboard and trigger retryable email notifications.
- Add an independently owner-managed product-photo slideshow at the bottom of the landing page, not automatically sourced from listings. Support accessible controls, empty state and image management.

### Hosting and technology decisions
- Use one ASP.NET Core Razor Pages application for simplicity, EF Core and Identity. User selected Azure managed services: App Service, Azure SQL, Blob Storage, Key Vault and Azure Communication Services email; Stripe remains the payment provider. Use modest service tiers appropriate to low traffic, but avoid promising fixed costs. Retain SQLite for local development and tests.
- Convert tests from xUnit to NUnit with Awesome Assertions; use Serilog for logging. Maintain a committed requirements document and deployment/setup instructions. No Azure credentials, verified email domain or Stripe account are assumed available.
- Stripe payments require server-priced order snapshots, signature-verified idempotent webhooks, and payment status independent of redirect/fulfillment. Never expose secrets; protect persistent Data Protection keys and private images.

### What exists and what is uncertain
- Root contains `AirbaseBakery`, `AirbaseBakery.Tests`, `AirbaseBakery.sln`, and `README.md`. `Pages/Catalog.cshtml.cs` queries available `Products`; owner pages use the `Owner` policy. `Data/StoreDbContext.cs` and `Models/StoreEntities.cs` represent products, notice settings, blocked dates, orders/items, Stripe events and custom requests. `Services/PickupOrders.cs`, `StripeCheckout.cs`, `StripeWebhook.cs`, `OrderNotifications.cs` and `ProductImages.cs` implement the existing workflows.
- The user reported `SQLite Error 1: no such table: Products` in `CatalogModel.OnGetAsync`. This proves the active database lacked the table; missing migrations or a different database path are plausible, not conclusively diagnosed. Preserve existing database files and data.
- At the handoff snapshot, `Program.cs` includes content-root-relative SQLite paths, development SQLite migrations, a `--migrate-database` operation, and SQL Server provider selection. `Data/SqlServerMigrations/` exists alongside SQLite migrations. A delegated database task was pending without a completion report; these changes are in progress and their correctness, tests and safe migration behavior are unverified. Check the actual working tree again before relying on them.
- `README.md` still describes manually applying SQLite migrations and SMTP; it may be stale relative to in-progress changes. It documents bootstrap, upload restrictions, Stripe setup and existing launch caveats. ImageSharp release licensing is documented there. `AirbaseBakery.Tests/AirbaseBakery.Tests.csproj` was last observed using xUnit; do not claim the requested test conversion is complete.
- Earlier implementation reported 10 tests passing, but that report predates the Azure follow-up and does not validate the current working tree. Real Stripe, email and Azure deployment have not been verified. Identity email confirmation and password-reset delivery are not configured per README.

### Next-agent priorities
1. First reconcile any in-flight database work, current source, migration status and test results. Do not discard changes or assume delegated work finished; verify the catalog fix and preserve SQLite data.
2. Resume the paused implementation steps above only after reconciliation: provider-specific migration safety and documented data transfer; NUnit/Awesome Assertions and Serilog; olive branding and separate gallery; Azure storage, email and secure hosting; requirements and operations documentation.
3. Keep production migrations explicit and coordinated, with backup/restore and rollback guidance. Test locally and with fakes where possible; report Azure SQL, Blob, ACS, Stripe and domain setup as unverified unless actually exercised.

# Current Delivery Steps: Handoff Documentation

### Step 1: Consolidate requirements and implementation status
A durable handoff document records the business decisions and current work accurately.
- Create a repository handoff document from the context above, referring to `REQUIREMENTS.md` as a planned separate requirements deliverable.
- Reconcile `Program.cs`, migrations, `README.md`, tests and any pending delegated work before marking implementation or validation complete.
- Record the reported catalog error, superseded delivery-radius decision and outstanding external credentials without including secrets.

### Step 2: Give the next agent a safe continuation path
The handoff identifies specific next actions and evidence needed to resume the paused implementation.
- Link the preserved Azure/branding implementation plan and identify the first incomplete milestone.
- List setup, migration, test commands and operational risks, labeling stale or unverified instructions clearly.
- Distinguish reported earlier test results from checks actually performed on the current working tree.
