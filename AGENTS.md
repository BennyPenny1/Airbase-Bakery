# Airbase Bakery — Agent Instructions

## Design System (Mandatory)

All visual design, typography, spacing, radii, elevation, color roles, and component patterns are governed by [DESIGN.md](DESIGN.md) and implemented in [AirbaseBakery.UI/wwwroot/css/tokens.css](AirbaseBakery.UI/wwwroot/css/tokens.css).

Before creating or editing any Razor Page (`.cshtml`), layout, partial, stylesheet (`.css`), or UI script:

1. **Read [DESIGN.md](DESIGN.md) and [tokens.css](AirbaseBakery.UI/wwwroot/css/tokens.css).**
2. **Never hardcode hex colors** in `.cshtml`, `.css`, or UI `.js` files outside `tokens.css` defaults and `SiteThemeReader` / `ThemeModel` / `Program.cs` default palette definitions. Every color must reference one of the 14 admin-configurable Okapi color tokens (`--color-1` through `--color-14`, semantic `--ok-*` aliases, or `color-mix()` derivations from them).
3. **Keep the Admin Theme Editor (`/Owner/Theme`) in 1:1 parity with `DESIGN.md`**: all 14 color tokens (`Primary`, `Secondary`, `Tertiary`, `Neutral`, `AccentSunflower`, `AccentButter`, `AccentOrange`, `AccentFuchsia`, `AccentIce`, `AccentCyan`, `AccentBlush`, `AccentLavender`, `Wine`, `Midnight`) are editable by the owner and injected dynamically in `Pages/Shared/_Layout.cshtml` via `SiteThemeReader.ThemeCss()`.
4. **Use the locked Okapi typography, spacing, and radii**:
   - Fonts: `Bricolage Grotesque` (`--font-1`), `Host Grotesk` (`--font-2`), `Playpen Sans` (`--font-3`). Do not add a fourth family. Always apply `.tabular-nums` to prices, counts, dates, and financial KPIs.
   - Spacing: 4px/8px scale (`--sp-1` through `--sp-16`, `--space-1`, `--space-2`).
   - Radii: `--radius-sm` (10px), `--radius-md` (18px), `--radius-lg` (`clamp(28px, 4vw, 52px)`), and `--radius-pill` (9999px).
5. **Reuse shared UI partials** under `AirbaseBakery.UI/Pages/Shared/Partials/` (`_Button.cshtml`, `_Badge.cshtml`, `_SectionHeader.cshtml`, `_Card.cshtml`, `_Navbar.cshtml`, `_Footer.cshtml`) and preserve all configurable `SiteCopy` / `StoreSettings` / `ContactChannelConfig` content.

## Build, CSS Bundling & Verification

- Global CSS sources live under `AirbaseBakery.UI/wwwroot/css/source/**` and are minified into `wwwroot/css/site.min.css` by NUglify via `AirbaseBakery.UI/Build/Css.props` and `Css.targets`. `wwwroot/css/tokens.css` is loaded first in `_Layout.cshtml`, followed by `site.min.css`, `AirbaseBakery.UI.styles.css`, and the dynamic admin theme `<style>` block.
- Keep `SecurityConfiguration.cs` CSP compatible with Google Fonts (`https://fonts.googleapis.com` in `style-src` and `https://fonts.gstatic.com` in `font-src`) and Stripe Elements.
- Database model changes require EF Core migrations for both SQLite (`StoreDbContext`) and SQL Server (`SqlServerStoreDbContext`).
- Verify changes with `dotnet build` and `dotnet test --filter "Category!=Live"`.
