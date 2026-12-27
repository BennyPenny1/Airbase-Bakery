# Airbase Bakery — Agent Instructions

## Design System (Mandatory)

All visual design, typography, spacing, hairlines, color roles, and component patterns are governed by [DESIGN.md](DESIGN.md) and implemented in [AirbaseBakery.UI/wwwroot/css/tokens.css](AirbaseBakery.UI/wwwroot/css/tokens.css).

Before creating or editing any Razor Page (`.cshtml`), layout, partial, stylesheet (`.css`), or UI script:

1. **Read [DESIGN.md](DESIGN.md) and [tokens.css](AirbaseBakery.UI/wwwroot/css/tokens.css).**
2. **Never hardcode hex colors** in `.cshtml`, `.css`, or UI `.js` files outside `tokens.css` defaults and the palettes in `AirbaseBakery.Core/Models/SitePalette.cs`. Every color must reference the 3 admin-configurable Little Drum tokens (`--color-primary`, `--color-surface`, `--color-secondary`, their derived aliases, or `color-mix()` derivations from them).
3. **Keep the Admin Theme Editor (`/Owner/Theme`) in 1:1 parity with `DESIGN.md`**: all 3 core color tokens (`Primary / Ink` `#1B2F4B`, `Surface / Paper` `#FBF6EC`, `Secondary / Accent` `#A34E24`) are editable by the owner and injected dynamically in `Pages/Shared/_Layout.cshtml` via `theme.ThemeCss()`.
4. **Use the locked Little Drum typography, spacing, hairlines, and radii**:
   - Fonts: `Brygada 1918` (`--font-1`), `Radio Canada Big` (`--font-2`), `Instrument Sans` (`--font-3`). Do not add a fourth family. Always apply `.tabular-nums` to prices, counts, dates, and financial KPIs.
   - Hairlines: `1.5px` (`--hairline`). Zero drop shadows.
   - Radii: `0px` square corners everywhere (`--radius-none`), pill buttons only for bag/menu icons (`--radius-pill`), and circles only for circular photo frames and rubber stamps.
5. **Reuse shared UI partials** under `AirbaseBakery.UI/Pages/Shared/` and its `Partials/` folder, and preserve all configurable `SiteCopy` / `StoreSettings` / `ContactChannelConfig` content.
6. **Owner-editable text** is declared once, as a `SiteCopy` property with `[StringLength]` and `[Display]` (plus `[DefaultText]` when blank should show built-in text). Show it with `site-text-for`, or `<stamp>` for a rubber stamp, and add it to the owner form with `<site-copy-input>`. Do not repeat labels, limits, or default text in pages, scripts, or controllers.
7. **Seasons** are declared once, in `AirbaseBakery.Core/Models/Seasons.cs` (dates, banner text); each needs, under the same key, a movement in `AirbaseBakery.UI/Infrastructure/SeasonEffects.cs` and a border in `AirbaseBakery.UI/wwwroot/img/seasons/{key}.svg`. Bakes and settings store only a season's key.
8. **Orders and messages:** change an order's progress only through `OrderProgress`, send conversation messages only through `Conversations`, and write customer emails in `CustomerEmails`. What a customer orders later for the same date is its own payment but one handover: group, count, label and hand over orders through `Handover`. Anything new that waits on someone belongs in `Attention`, so the menu, header and dashboard agree.
9. **Use the same words everywhere**, in pages and emails: a **pickup date** is a day opened to everyone; a **private pickup** is a day, time or place for one customer; a **custom bake** is something that isn't on the menu; asking for one is a **custom bake request**; all of those asks together are **requests**. Don't write "custom order", "custom date" or "next order request".

## Build, CSS Bundling & Verification

- Global CSS sources live under `AirbaseBakery.UI/wwwroot/css/source/**` and are minified into `wwwroot/css/site.min.css` by NUglify via `AirbaseBakery.UI/Build/Css.props` and `Css.targets`. Keep `source/**` strictly NUglify-compatible standard CSS; place `@font-face` fallbacks, tokens, and modern scroll-driven animations in standalone `wwwroot/css/tokens.css` and `wwwroot/css/motion.css`.
- `_Layout.cshtml` loads `tokens.css`, `site.min.css`, `motion.css`, `AirbaseBakery.UI.styles.css`, and the dynamic admin theme `<style>` block.
- Fonts are self-hosted in `wwwroot/fonts` (declared in `tokens.css`), so the `SecurityConfiguration.cs` CSP allows no font CDN. Keep it compatible with Stripe Elements.
- Photos: use `MediaController.MediaUrl(path, width)` / `SrcSet(path)` so pages load a resized WebP, not the original.
- **Shop pages are for customers.** The owner never sees them as an admin (`AdminModeMiddleware`), so don't add owner buttons to them. Only editing links, shown when `AdminModeMiddleware.IsEditing`, belong there.
- **Branches:** work on `dev`, or a branch from it. Pushing `dev` only runs the tests. Pushing `main` runs them and then puts the site live, so merge to `main` only when the owner says to publish.
- **Database:** the site is live, with real orders in it. Never edit, delete or recreate a migration that has reached `main`, and never erase the live database. Every model change is a new migration for both contexts, with a name that says what it does; the commands and rules are in [README.md](README.md#database-changes).
- Verify changes with `dotnet build` and `dotnet test --filter "Category!=Live"`.
