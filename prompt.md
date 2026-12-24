You are pivoting the UI redesign of this ASP.NET Core Razor Pages (`.cshtml`) application from our previous template attempt to a new direction built off the **Little Drum** reference (`DESIGN.md` and `index.html`), adapted for **Airbase Bakery** as a **multi-page site** with a locked-in **3-color soft Air Force** base palette, dynamic admin theme overrides, and a tailored landing page.

**Core Principle — Strict Functional Parity:**
This is a visual and structural redesign, not a feature rewrite or simplification. Every existing page, component, form, modal, pickup-date selector, cart, checkout flow, filter, table, and admin workflow must maintain **full functional parity** with the current app. Adopt Little Drum's visual language (fixed left vertical sidebar rail, typography, `1.5px` hairline-ruled ledger grids, three-line heading lockups, `0px` square corners, zero shadows, and CSS scroll-driven motion), but never strip out fields, actions, validation, JavaScript behaviors, or backend bindings to match static template markup.

Follow these phases in order—do not skip ahead.

### Phase 0: Backtrack Previous Template Work
1. Run `git status` and inspect recent `git log -n 5` to identify any files left over from the previous UI template attempt (e.g., old `DESIGN.md`, `_design-ref/`, previous template CSS/tokens, or half-migrated partials).
2. Cleanly remove or reset those previous template artifacts:
   - Delete any existing `_design-ref/` folder and old `DESIGN.md`.
   - Revert or strip out previous template-specific CSS rules, Google Font imports, and hardcoded template styling from `wwwroot/css/` and `Pages/Shared/_Layout.cshtml`.
   - **Do NOT revert or delete** backend C# logic, `PageModel` handlers, services, database entities, or EF Core migrations—preserve all working app functionality and existing Admin Theme Editor plumbing.
3. Run `dotnet build` to confirm a clean baseline before pulling the new reference.

### Phase 1: Fetch the Little Drum Reference Files
Download the Little Drum `DESIGN.md` and `index.html` into the repo (use `curl.exe` on Windows PowerShell, or `curl` on bash):
1. Create a temporary `_design-ref/` directory in the repo root.
2. Download `DESIGN.md` to the repo root:
   `curl.exe -fsSL https://8b.com/templates/little-drum/DESIGN.md -o DESIGN.md`
3. Download Little Drum's `index.html` into `_design-ref/index.html`:
   `curl.exe -fsSL https://raw.githubusercontent.com/8bsite/coffee-roaster-website-template/main/index.html -o _design-ref/index.html`
4. Verify both files downloaded and are non-empty before proceeding.

### Phase 2: Inspect the Repo & Inventory Existing Functionality
1. Check how CSS and JS are configured (`wwwroot/css/`, `wwwroot/js/`, Tailwind, Bootstrap, etc.).
2. Read `DESIGN.md` in the repo root and `_design-ref/index.html` (pay special attention to the CSS scroll-driven animations, `<style data-8b-part="motion">`, and the inline motion script).
3. Map all existing pages under `Pages/`, `Pages/Shared/_Layout.cshtml`, and locate:
   - All top-level routes and navigation items (including any role-gated Admin links) for the multi-page sidebar navigation.
   - How **pickup dates** and **available cinnamon rolls / products per pickup** are queried and displayed.
   - How **cart, checkout, order confirmation, newsletter/drop alerts, and contact** work.
   - The **Admin Theme Editor** page, its `PageModel`, and whatever model/entity/service stores theme colors.
4. Inventory all existing interactive features across the app so nothing is lost during the refactor.

### Phase 3: Lock Down Design Tokens & 3-Color Air Force Bakery Palette
Follow Little Drum's `DESIGN.md` strictly: **three colors do all the work—never add a fourth brand color.** Keep Little Drum's typography (`Brygada 1918`, `Radio Canada Big`, `Instrument Sans`), `0px` square corners (pills only for icon/menu buttons), `1.5px` hairline rules, and zero drop shadows.

1. Create `wwwroot/css/tokens.css` with Little Drum's 3-color token system set to the Airbase Bakery defaults:

    :root {
      /* Core 3-Color System (Admin Configurable) */
      --color-primary: #1E324A;       /* Heritage Air Force Slate-Navy (ink, hairlines, dark grounds) */
      --color-surface: #F5F3EE;       /* Warm Flight-Log Parchment (paper ground, text on dark/accent) */
      --color-secondary: #B87D3B;     /* Aviation Wing Brass (kickers, outlined buttons, active nav, accent grounds) */

      /* Derived Aliases (match DESIGN.md) */
      --color-on-surface: var(--color-primary);
      --color-on-primary: var(--color-surface);
      --color-on-secondary: var(--color-surface);

      /* Layout & Structure */
      --hairline: 1.5px;
      --rail-width: 220px;
      --bar-height: 68px;
      --gutter: clamp(18px, 4.5vw, 56px);
    }

   (Keep minimal fixed system status colors strictly for form validation errors/alerts if needed—never for page sections or decor.)
2. Wire Google Fonts (`Brygada 1918`, `Radio Canada Big`, `Instrument Sans`) into `Pages/Shared/_Layout.cshtml`, and apply `font-variant-numeric: tabular-nums` on all prices, quantities, and dates/times.
3. Update the `colors:` block and `## Colors` section of `DESIGN.md` to reflect these 3 Airbase Bakery defaults.
4. Wire dynamic theme injection in `Pages/Shared/_Layout.cshtml`:
   - Load `tokens.css` first, then render an inline `<style>:root { --color-primary: ...; --color-surface: ...; --color-secondary: ...; }</style>` block populated from the admin's saved theme settings so saved colors override defaults at runtime.
5. **Hard rule:** Never hardcode hex colors, shadows, rounded cards, or arbitrary font sizes in `.cshtml` or `.css` files.

### Phase 4: Update the Admin Theme Editor
1. Update the theme settings model/storage (preserving existing persistence patterns and EF Core migrations if used) so the **3 core tokens** (`Primary / Ink`, `Surface / Paper`, `Secondary / Accent`) are configurable by the admin.
2. Update the Admin Theme Editor Razor Page to show a labeled color picker (`<input type="color">` + hex input) for each of the 3 colors, a live preview swatch showing how they pair (`Primary on Surface`, `Surface on Primary`, `Secondary on Surface`), and a **"Reset to Defaults"** button that restores `#1E324A`, `#F5F3EE`, and `#B87D3B`.

### Phase 5: Build Shared Multi-Page Chrome & the Landing Page
Create reusable, strongly-typed Partial Views (`Pages/Shared/Partials/`) and/or View Components (`Pages/Shared/Components/`) for `_TopBar.cshtml`, `_SidebarNav.cshtml`, `_Button.cshtml`, `_SectionHeader.cshtml`, and `_Footer.cshtml`.

#### Multi-Page Navigation Shell (`_Layout.cshtml` + `_SidebarNav.cshtml`)
Unlike Little Drum (which is a single-page site using `#anchor` links), **Airbase Bakery is a multi-page Razor Pages app**:
- Keep Little Drum's fixed `220px` left sidebar rail (on desktop `>= 1024px`) and `68px` top bar (with wordmark, live cart/bag button with item count, and mobile Menu toggle `< 1024px`).
- Wire the left sidebar rail as **real multi-page site navigation** using `asp-page` links to the app's actual Razor Pages (e.g., Home, Order / Menu, Pickup Schedule, About / Contact, Account, and Admin links when authorized).
- Highlight the **active route** in `--color-secondary` and bold based on the current Razor Page path (not scroll-spy).
- At the bottom of the left rail, display a compact **Next Pickup** note pulled from live pickup data (e.g., `NEXT PICKUP` + upcoming date/time, or fallback text if none scheduled).

#### Landing Page (`Pages/Index.cshtml`) — 5 Bands
Explicitly **omit** Little Drum's "Three Farms" and "At the Counter" sections, and structure the landing page into these 5 bands:

1. **Band 1 — 3-Panel Hero (Primary / Air Force Navy ground):**
   - **Left Panel:** Crisp Airbase Bakery headline lockup (e.g., kicker `BAKED TO ORDER`, stacked serif headline `FRESH / FROM THE / HANGAR`, short intro on small-batch cinnamon rolls baked for scheduled pickups, and an outlined CTA button linking via `asp-page` to the ordering/menu page).
   - **Middle Panel (`NEXT PICKUP TICKET`):** Replaces `BATCH TICKET 214` with **live data** from the next upcoming pickup date in the database (Pickup Date, Pickup Window, Location, Available Flavors count, Order Cutoff—falling back gracefully if no pickup is currently scheduled).
   - **Right Panel:** Vertical bakery/cinnamon-roll hero photo (using existing repo imagery or a clean placeholder wired to existing assets) with an uppercase caption underneath.

2. **Band 2 — Next Pickup Menu ("On the Tray" / Surface Parchment ground):**
   - Adapt Little Drum's "This Week" ledger list + sticky circular photo frame.
   - **Dynamic Data:** Populate this list dynamically from the **cinnamon rolls available for the next upcoming pickup date** so it updates automatically as pickup dates and menus change. Each hairline-ruled row shows the roll name, flavor/notes sub-label in `--color-secondary`, short description, flush-right `tabular-nums` price, and a working `ADD TO BAG` / order action wired to the existing cart/order flow.
   - **Dynamic Circular Top-Down Photo Frame:** Display top-down product photos of each cinnamon roll in the sticky circular frame. Do **not** hardcode Little Drum's 5-item `:nth-of-type` CSS limit—make the active-row highlight and rotating circular photo switch work dynamically for *any* number of available rolls (e.g., via lightweight `IntersectionObserver` / hover + CSS transitions, respecting `prefers-reduced-motion`).

3. **Band 3 — 4-Step Ordering Process (Secondary / Brass Accent ground):**
   - Adapt Little Drum's 4-step "Thursday is Roast Day" stamped-ticket section into **How Ordering Works**, keeping the 4-cell ruled layout and dropping rubber-stamp animations:
     1. **Step 1 — Pick a Pickup Date:** Choose an upcoming bake date from the schedule (stamp: `DATE`).
     2. **Step 2 — Choose Rolls & Checkout:** Pick your cinnamon rolls from that bake's lineup and reserve your box online (stamp: `BOXED`).
     3. **Step 3 — Pull Up Your Confirmation:** Head to the pickup location during your window with your order confirmation ready (stamp: `CHECKED`).
     4. **Step 4 — Enjoy:** Take them home warm and dig in (stamp: `WARM`).

4. **Band 4 — Drop Alerts / Next Bake Updates (Surface Parchment ground, replacing "Bring the Tin Back"):**
   - Preserve Little Drum's signature **rolling circular image + rubber-stamp animation** along the bottom hairline rule—using a circular top-down cinnamon roll photo instead of a coffee tin and a round stamp reading `DROP`.
   - **Left side:** Three-line lockup (`STAY IN THE LOOP` / `NEVER MISS A DROP` / `NEXT BAKE ALERTS`), brief copy about getting notified before new pickup dates open, and CTA/form.
   - **Right side:** 3 hairline-ruled highlight rows (e.g., Bake Cadence, Pre-Order Cutoff, Pickup Window—driven by live/configured app data where available).
   - **Wiring:** If the app already has a newsletter, email-list, or notification signup, wire the form/CTA directly to it. If not, either add a minimal working drop-alert signup or link cleanly to the existing Contact/Schedule page—never leave a fake or dead button.

5. **Band 5 — Contact & Pickup Footer (Primary / Air Force Navy ground):**
   - Clean closing band with pickup location/hours, contact info/form (preserving any existing contact functionality), and multi-page footer links.

### Phase 6: Refactor Remaining Pages & Verify Parity
1. Update **all other `.cshtml` pages** (full menu/pickup selector, product details, cart, checkout, order confirmation, contact, account, and admin pages) to inherit the shared `_Layout.cshtml`, `tokens.css`, hairline ledger tables/cards, and reusable partials—giving the entire multi-page app one cohesive system.
2. Preserve all existing Razor Tag Helpers, `PageModel` handlers, routes, client-side JS hooks, and bindings (`asp-for`, `asp-page`, `asp-page-handler`, `asp-route-*`, `asp-validation-for`, anti-forgery tokens).
3. Run `dotnet build` and fix any Razor/C# compilation errors.
4. Audit all modified `.cshtml` and `.css` files to confirm:
   - Zero hardcoded hex colors slipped outside `tokens.css` and the 3-color theme defaults.
   - Zero leftover previous-template or coffee-roaster demo text/assets remain.
   - Every feature, form field, button, modal, and interactive behavior from your Phase 2 inventory is intact.
5. Delete `_design-ref/` once extraction is complete (keep the updated `DESIGN.md`).
6. If browser/Playwright tools are available, start the app, inspect desktop (`1440px`) and mobile (`390px`) viewports across multiple pages (not just Home), verify the multi-page sidebar nav, live Next Pickup hero ticket, dynamic cinnamon roll menu, and ordering flow end-to-end, and confirm that editing the 3 colors in the Admin Theme Editor updates the live site and "Reset to Defaults" restores `#1E324A`, `#F5F3EE`, and `#B87D3B`.
