# Airbase Bakery — Agent Instructions

## Design System (Mandatory)

All visual design, typography, spacing, hairlines, color roles, and component patterns are governed by [DESIGN.md](DESIGN.md) and implemented in [AirbaseBakery.UI/wwwroot/css/tokens.css](AirbaseBakery.UI/wwwroot/css/tokens.css).

Before creating or editing any Razor Page (`.cshtml`), layout, partial, stylesheet (`.css`), or UI script:

1. **Read [DESIGN.md](DESIGN.md) and [tokens.css](AirbaseBakery.UI/wwwroot/css/tokens.css).**
2. **Never hardcode hex colors** in `.cshtml`, `.css`, or UI `.js` files outside `tokens.css` defaults and `SiteThemeReader` / `ThemeModel` / `Program.cs` / `StoreEntities.cs` default palette definitions. Every color must reference the 3 admin-configurable Little Drum tokens (`--color-primary`, `--color-surface`, `--color-secondary`, their derived aliases, or `color-mix()` derivations from them).
3. **Keep the Admin Theme Editor (`/Owner/Theme`) in 1:1 parity with `DESIGN.md`**: all 3 core color tokens (`Primary / Ink` `#1E324A`, `Surface / Paper` `#F5F3EE`, `Secondary / Accent` `#B87D3B`) are editable by the owner and injected dynamically in `Pages/Shared/_Layout.cshtml` via `theme.ThemeCss()`.
4. **Use the locked Little Drum typography, spacing, hairlines, and radii**:
   - Fonts: `Brygada 1918` (`--font-1`), `Radio Canada Big` (`--font-2`), `Instrument Sans` (`--font-3`). Do not add a fourth family. Always apply `.tabular-nums` to prices, counts, dates, and financial KPIs.
   - Hairlines: `1.5px` (`--hairline`). Zero drop shadows.
   - Radii: `0px` square corners everywhere (`--radius-none`), pill buttons only for bag/menu icons (`--radius-pill`), and circles only for circular photo frames and rubber stamps.
5. **Reuse shared UI partials** under `AirbaseBakery.UI/Pages/Shared/Partials/` (`_TopBar.cshtml`, `_SidebarNav.cshtml`, `_Button.cshtml`, `_Badge.cshtml`, `_SectionHeader.cshtml`, `_Card.cshtml`, `_Footer.cshtml`) and preserve all configurable `SiteCopy` / `StoreSettings` / `ContactChannelConfig` content.
6. **Owner-editable text** is declared once, as a `SiteCopy` property with `[StringLength]` and `[Display]` (plus `[DefaultText]` when blank should show built-in text). Show it with `site-text-for`, or `<stamp>` for a rubber stamp, and add it to the owner form with `<site-copy-input>`. Do not repeat labels, limits, or default text in pages, scripts, or controllers.
7. **Seasons** are declared once, in `AirbaseBakery.Core/Models/Seasons.cs` (dates, banner text); each needs, under the same key, a movement in `AirbaseBakery.UI/Infrastructure/SeasonEffects.cs` and a border in `AirbaseBakery.UI/wwwroot/img/seasons/{key}.svg`. Bakes and settings store only a season's key.

## Build, CSS Bundling & Verification

- Global CSS sources live under `AirbaseBakery.UI/wwwroot/css/source/**` and are minified into `wwwroot/css/site.min.css` by NUglify via `AirbaseBakery.UI/Build/Css.props` and `Css.targets`. Keep `source/**` strictly NUglify-compatible standard CSS; place `@font-face` fallbacks, tokens, and modern scroll-driven animations in standalone `wwwroot/css/tokens.css` and `wwwroot/css/motion.css`.
- `_Layout.cshtml` loads `tokens.css`, `site.min.css`, `motion.css`, `AirbaseBakery.UI.styles.css`, and the dynamic admin theme `<style>` block.
- Fonts are self-hosted in `wwwroot/fonts` (declared in `tokens.css`), so the `SecurityConfiguration.cs` CSP allows no font CDN. Keep it compatible with Stripe Elements.
- Photos: use `MediaController.MediaUrl(path, width)` / `SrcSet(path)` so pages load a resized WebP, not the original.
- **Pre-deployment migration policy:** This application is not yet deployed to production. **Do NOT add incremental EF Core migrations** when models change. Instead, delete existing migration files/snapshots in `AirbaseBakery.Core/Data/Migrations/` and `AirbaseBakery.Core/Data/SqlServerMigrations/` and regenerate a single `InitialCreate` migration for both SQLite (`StoreDbContext`) and SQL Server (`SqlServerStoreDbContext`).
- Verify changes with `dotnet build` and `dotnet test --filter "Category!=Live"`.
