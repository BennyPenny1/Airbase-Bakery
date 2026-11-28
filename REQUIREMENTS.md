# Airbase Bakery: Requirements

Living record of agreed product and technical decisions. Update it when a decision changes.

## Business

- Run by one person: customer-facing copy uses "I / me / my", never "we / us / our".
- Small home cinnamon-roll bakery in the Mildenhall / Bury St Edmunds area of England, run by a stay-at-home mom and US military spouse.
- Brand: military-family life, Christian faith and warmth. **Olive green** is the primary color (khaki and brass accents); no longer the original brown palette.
- Contact: Facebook <https://www.facebook.com/p/Airbase-Bakery-61594986096476/>. Email <CarmenMarie@AirbaseBakery.com>. Contact methods are a configurable list (`Contact:Channels`).
- Logo, favicon and theme colors are configurable (`Branding`); the privacy notice follows UK GDPR and is filled from `Privacy` settings.
- No pickup address is published. Mildenhall is **not** a verified pickup address; the location is agreed with customers directly.

## Storefront

- Varied cinnamon-roll flavors sold in **USD** via **Stripe Checkout**.
- **Cart**: anyone can add bakes to a cart (kept in an encrypted cookie for 14 days); quantities 1–100 per item, up to 50 items. Prices always come from the database.
- **Checkout requires a customer account.** The cart survives sign-in/registration.
- **Free pickup is the only online fulfillment.** Customers choose a pickup date.
- **Minimum notice**: 3 calendar days by default (UK time), configurable by the owner. The owner can block single days or ranges.
- Earlier-than-notice orders and **delivery** must be arranged by contacting the bakery *before* ordering. No delivery checkout, radius or fee online (the earlier 10-mile idea was superseded).
- **Custom orders**: a final catalog card opens a request form (name, email, approximate date, description). Sign-in encouraged, not required. Requests are reviewed by the owner.
- **Homepage slideshow** at the bottom of the landing page, managed separately from product listings: accessible controls, a pause button, no auto-advance for reduced-motion users, hidden when empty.
- Responsive, accessible (WCAG AA contrast, keyboard navigation, alt text required for slideshow photos).

## Owner

- Single owner account with server-enforced `Owner` role; public registration never grants it.
- The owner account is **seeded automatically** from configuration when no owner exists (dev credentials locally, Key Vault in production). Existing customer accounts are never promoted.
- Owner tools must be **very easy to use**: dashboard with "needs attention" counts and upcoming pickups; bakes with photos, **prices in dollars**, one-click show/hide; pickup notice and days off (ranges); orders with one-click *ready* / *collected*; custom requests with reply-by-email and *handled*; homepage photo upload, reorder and remove. Every action confirms with a message.
- Paid orders appear in the dashboard and trigger an email to the owner; failed emails are recorded and retryable.

## Payments

- Orders snapshot server-side prices. Payment status changes only through **signature-verified, idempotent** Stripe webhooks; the redirect never confirms payment. Amount and currency are checked against the order.

## Technology

- One ASP.NET Core Razor Pages application split into `AirbaseBakery.Core` (backend) and `AirbaseBakery.UI` (frontend/host); EF Core and ASP.NET Core Identity.
- SQLite for local development and tests; **Azure SQL** in production, with separate provider migrations applied as an explicit deployment step.
- Azure hosting: **App Service, Azure SQL, Blob Storage** (private images, Data Protection keys), **Key Vault, Azure Communication Services Email**; managed identity throughout. Modest tiers for low traffic; costs documented, not promised.
- Logging: **Serilog** (structured JSON in production; never log secrets or payment payloads).
- Tests: **NUnit + Awesome Assertions**.
- No secrets in source control.
