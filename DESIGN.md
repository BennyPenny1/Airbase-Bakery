---
version: alpha
name: "Airbase Bakery — Little Drum design system"
description: "Multi-page bakery storefront in a printed-ticket look: cream paper, navy ink, cinnamon stamps and hairline rules. Adapted from Little Drum by 8B."
colors:
  primary: "#1B2F4B"
  secondary: "#A34E24"
  surface: "#FBF6EC"
  on-surface: "#1B2F4B"
  on-primary: "#FBF6EC"
  on-secondary: "#FBF6EC"
typography:
  headline-display:
    fontFamily: Brygada 1918
    fontSize: 86.4px
    fontWeight: 500
    lineHeight: 0.94
    letterSpacing: 0.005em
  headline-lg:
    fontFamily: Brygada 1918
    fontSize: 76.8px
    fontWeight: 500
    lineHeight: 0.94
    letterSpacing: 0.005em
  headline-md:
    fontFamily: Brygada 1918
    fontSize: 30.4px
    fontWeight: 500
    lineHeight: 0.94
    letterSpacing: 0.005em
  title-md:
    fontFamily: Brygada 1918
    fontSize: 21.6px
    fontWeight: 500
    lineHeight: 1.3
  body-md:
    fontFamily: Radio Canada Big
    fontSize: 16px
    fontWeight: 400
    lineHeight: 1.55
  label-kicker:
    fontFamily: Radio Canada Big
    fontSize: 13px
    fontWeight: 500
    lineHeight: 1.3
    letterSpacing: 0.16em
  label-md:
    fontFamily: Radio Canada Big
    fontSize: 13px
    fontWeight: 500
    lineHeight: 1.35
    letterSpacing: 0.1em
  price:
    fontFamily: Radio Canada Big
    fontSize: 24px
    fontWeight: 700
    lineHeight: 1.1
    letterSpacing: 0.07em
  button:
    fontFamily: Radio Canada Big
    fontSize: 15px
    fontWeight: 500
    lineHeight: 1.1
    letterSpacing: 0.06em
  wordmark:
    fontFamily: Instrument Sans
    fontSize: 38.4px
    fontWeight: 700
    lineHeight: 0.9
    letterSpacing: 0.01em
rounded:
  none: 0px
  full: 9999px
spacing:
  hairline: 1.5px
  rail: 220px
  bar: 68px
  gutter: 56px
  section-gap: 120px
components:
  button-primary:
    backgroundColor: transparent
    textColor: "{colors.secondary}"
    typography: "{typography.button}"
    rounded: "{rounded.none}"
    padding: 9px 16px 8px
    height: 44px
  button-on-ink:
    backgroundColor: transparent
    textColor: "{colors.on-primary}"
    typography: "{typography.button}"
    rounded: "{rounded.none}"
    padding: 9px 16px 8px
    height: 44px
  icon-button:
    backgroundColor: transparent
    textColor: "{colors.primary}"
    typography: "{typography.label-md}"
    rounded: "{rounded.full}"
    height: 44px
  nav-link:
    backgroundColor: "{colors.surface}"
    textColor: "{colors.primary}"
    typography: "{typography.label-md}"
  stamp-word:
    backgroundColor: "{colors.surface}"
    textColor: "{colors.primary}"
    typography: "{typography.wordmark}"
    rounded: "{rounded.none}"
---

# Little Drum design, as used by Airbase Bakery

If a value above differs from `wwwroot/css/tokens.css`, the stylesheet is right.

## Overview

Paper that has been through a print shop. Every section is a ruled ticket: hairlines divide it into cells, kicker labels sit above big serif capitals, and round rubber stamps carry a single word. The feeling is warm, exact and a little old-fashioned, never glossy.

## Colors

Three colours do all the work, and the page never adds a fourth.

- **Navy `#1B2F4B` (`--color-primary`, `--color-on-surface`)**: text and hairlines on cream, the ground of the 3-panel hero and contact/pickup footer band, and the fill of the bag and Menu buttons on hover.
- **Cream `#FBF6EC` (`--color-surface`, `--color-on-primary`, `--color-on-secondary`)**: the paper ground of the site, plus text and rules on navy and cinnamon, and the hover fill of light buttons.
- **Cinnamon `#A34E24` (`--color-secondary`)**: kicker labels, outlined buttons, highlight figures, the ground of the 4-step ordering section, the active cinnamon roll row, and the active sidebar navigation link.

Sections alternate cream, navy and cinnamon, so scrolling reads as a stack of ruled bakery tickets. Minimal system error styling is reserved strictly for form validation errors and destructive alerts.

## Typography

- **Brygada 1918** (`--font-1`) at 500: headings, bake names, FAQ questions and the text around each stamp. Storefront display headings are uppercase and tight.
- **Radio Canada Big** (`--font-2`): body text at 400, uppercase tracked labels and buttons at 500, prices at 700.
- **Instrument Sans** (`--font-3`), condensed at 700: the wordmark and the words inside stamps.

Labels are always uppercase with wide tracking; body text is sentence case. Sizes are the `.m-text` classes in `tokens.css`. Do not add a fourth face.

## Layout

Storefront sections run full width with no centered container; other pages and the owner tools use a plain container. Cells are separated by 1.5px rules rather than gaps. Side padding is `--gutter`. From 1024px a 220px rail with the menu is fixed to the left edge; below that it opens from the Menu button. A 68px bar stays at the top. Columns stack on phones.

Tables sit in `.table-responsive`, which scrolls sideways inside its own box. Add `.stack-table` to a table whose rows should wrap on phones instead, so the buttons at the end stay in view.

## Elevation & Depth

There are no shadows. Depth comes from color fields that change from section to section, sticky layers and offset outlines.

## Shapes

Corners are square, apart from the pill-shaped bag and Menu buttons. Circles are only for round photo frames and rubber stamps.

## Motion

There is no animation library. All of it is in `wwwroot/css/motion.css`: headings rise line by line, rules draw from the left, stamps drop in, and a few homepage photos turn or open as the page scrolls. `little-drum-motion.js` adds `is-in` to `data-8b-motion` elements as they arrive. `season-scene.js` draws the movement behind the homepage heading during a season.

The homepage lineup follows the middle of the screen and nothing else: no hover, no focus. The picture is `position: sticky` with its center on that line, docks at the first and last rows, and makes one turn while it travels between them. The row crossing the line is lit with a deeper ground, a cinnamon name and a heavy rule. Photos are a stack in roll order; the script opens every photo up to the current one, so each opens over the one before it and closes again on the way back. Rows are never shorter than the docked picture.

With reduced motion on, nothing moves and every section shows its finished layout. Browsers without scroll-driven animations skip those scenes only.

## Components

- **`.m-btn`**: transparent with a cinnamon border and text; a cinnamon fill rises on hover. **`.m-btn-2`** is the cream version for dark grounds, **`.m-btn-outline`** the navy one. Forms and owner tools use Bootstrap's `.btn`, restyled in `components/buttons.css`. One filled button per task: the thing to click next.
- **Dropdowns**: a plain `<select class="form-select">`. Its open list is styled once in `components/forms.css` (Chrome and Edge; other browsers show their own list), so pages never style options.
- **Photo uploads** in owner tools add `data-frame="4/3"` (the shape the site shows it in), which opens the shared framing popup (`photo-framer.js`). A photo keeps that one shape at every screen size, on the site, in previews and in emails: where space is short, make the whole photo smaller, never give it another `aspect-ratio`, `max-height` or fixed height. A list of photos to reuse adds `data-frame-into="#file-input"`, so a photo from elsewhere is framed for its new place. **Sliders** are `.form-range`, styled in `components/forms.css`.
- **Icon buttons**: pills for the bag and Menu; a circle of navy rises on hover.
- **Menu links**: small uppercase labels with an underline that draws; the current page is cinnamon and bold.
- **`.status-pill`** with `.status-{Status}`: one short state, such as Paid or Ready.
- **`<stamp>`**: one word in a ruled box inside a ring.

## Do's and Don'ts

- Do keep to cream, navy and cinnamon; recolour only through the three CSS variables.
- Do keep corners square and rules 1.5px.
- Do keep stamps to one short word so it stays inside the ring.
- Don't add shadows, gradients or rounded cards.
- Don't add a second display face or lowercase tracked labels.
- Don't add an animation library or new scroll effects.
