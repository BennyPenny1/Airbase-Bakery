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

Sections alternate cream, navy and cinnamon, so scrolling reads as a stack of ruled bakery tickets. Red has two jobs and a token for each: `--color-error` for form errors and destructive alerts, and `--color-cost` for money that went out or fell below zero. Cinnamon never means a cost.

## Typography

- **Brygada 1918** (`--font-1`) at 500: headings, bake names, FAQ questions and the text around each stamp. Storefront display headings are uppercase and tight.
- **Radio Canada Big** (`--font-2`): body text at 400, uppercase tracked labels and buttons at 500, prices at 700.
- **Instrument Sans** (`--font-3`), condensed at 700: the wordmark and the words inside stamps.

Labels are always uppercase with wide tracking; body text is sentence case. Sizes are the `.m-text` classes in `tokens.css`. Do not add a fourth face.

## Layout

Storefront sections run full width with no centered container; other pages and the owner tools use a plain container. Cells are separated by 1.5px rules rather than gaps. Side padding is `--gutter`. From 1024px a 220px rail with the menu is fixed to the left edge; below that it opens from the Menu button. A 68px bar stays at the top. Columns stack on phones.

Tables sit in `.table-responsive`, which scrolls sideways inside its own box. Add `.stack-table` to a table whose rows should wrap on phones instead, so the buttons at the end stay in view.

A long list of cards, such as My orders, shows 10 a page too, with `Partials/_ListPager` across the bottom.

A table that can grow long, or that is worth sorting, is a **data grid**: 10 rows a page, with "Page 2 of 6" between a back and a next button and a quiet "Show 10" beside it to see more at once, sorted by clicking a heading. "Every sale and cost" on Financials, the testimonials, All orders, ingredient prices, and the two lists on Notifications are the examples. To make one:

1. Wrap it in `<section data-grid id="...">` and give the table `data-page-size="@DataGrid.PageSize"`. Rows past the first page go in `<template data-grid-older>`. Load `data-grid.js` on the page.
2. Make each sortable heading with `Partials/_GridHead`, and give every row its value as `data-{key}`, blank when it isn't known. Put `Partials/_GridPager` under the table.
   A list that starts from the smallest, or from what still has to be done, has its chosen heading `Rising`. A link to one row (`#order-12`) opens the page it is on.
3. If it helps, add a `[data-grid-filter]` select and a `[data-grid-search]` box in a `.data-grid__bar` above.
4. Rows can hold boxes to type in, with one form around the table and one Save: it sends every page. Give those rows `data-words` for the search.
5. If comparing sizes matters, put a `.data-grid__measure` bar under each row's name, with `DataGrid.BarWidth`. It follows the column the table is sorted by.

The sorted heading and the biggest bar are cinnamon, the other bars navy, and that column's numbers are bold. Write money and percentages with `DataGrid.Amount` and `DataGrid.Percent`: below zero they get a minus and turn red. A cost column uses `DataGrid.Cost`, so money that went out always looks that way, and costs are red in the month graph too. Nothing else in the table competes with them. Don't add a dropdown that sorts too, or a choice the page already offers, such as the dates.

Everything a customer has is under **Account**: My orders, Messages, Rewards (while the program is on), Notifications and Settings are its tabs (`Partials/_AccountHeader`), and the rest, such as Password, opens from a row in Settings. A new message shows as a number on Account, on Menu on a phone, and on the Messages tab, so the numbers lead to it. Rewards is only in the menu itself for someone who isn't signed in.

Views of one page, and the pages of one section such as Account, are switched with `Partials/_PageTabs`: joined boxes with the open one filled in navy, even when there are only two. Never give a section a second side menu. To switch between a graph and a table in one card, use its buttons with `data-views`, `data-view-button` and `data-view` (see "Month by month" on Financials). Links and separate buttons are for going somewhere or doing something. Two things that don't belong together get their own pages instead of a switch.

## Elevation & Depth

There are no shadows. Depth comes from color fields that change from section to section, sticky layers and offset outlines.

## Shapes

Corners are square, apart from the pill-shaped bag and Menu buttons. Circles are only for round photo frames and rubber stamps.

## Motion

There is no animation library. All of it is in `wwwroot/css/motion.css`: headings rise line by line, rules draw from the left, stamps drop in, and a few homepage photos turn or open as the page scrolls. `little-drum-motion.js` adds `is-in` to `data-8b-motion` elements as they arrive. `season-scene.js` draws the movement behind the homepage heading during a season.

The homepage lineup follows the middle of the screen and nothing else: no hover, no focus. The picture is `position: sticky` with its center on that line, docks at the first and last rows, and makes one turn while it travels between them. The row crossing the line is lit with a deeper ground, a cinnamon name and a heavy rule. Photos are a stack in roll order; the script opens every photo up to the current one, so each opens over the one before it and closes again on the way back. Rows are never shorter than the docked picture.

Small movements, such as underlines, button fills and fold-outs, use `cubic-bezier(0.6, 0, 0.2, 1)` for 0.35 to 0.45 seconds. Color changes take 0.2 to 0.3 seconds with a plain `ease`.

The homepage asks people to turn on pickup alerts. Under that comes one approved review, picked at random, on the tinted ground (on plain parchment for a customer who already gets alerts and doesn't see the first part): a cinnamon quotation mark breaking a hairline, and the quote centered under it in Brygada italic.

With reduced motion on, nothing moves and every section shows its finished layout. Browsers without scroll-driven animations skip those scenes only.

## Components

- **`.m-btn`**: transparent with a cinnamon border and text; a cinnamon fill rises on hover. **`.m-btn-2`** is the cream version for dark grounds, **`.m-btn-outline`** the navy one. Forms and owner tools use Bootstrap's `.btn`, restyled in `components/buttons.css`. One filled button per task: the thing to click next.
- **Every square button fills the same way.** On hover its second color rises from the bottom in 0.45 seconds. The effect is written once, in `tokens.css`, and only the top of the color moves: never animate its size or position, which makes the bottom edge flicker. Start from `.btn` or `.m-btn`; a button with its own look is added to that list, sets its colors with `background-color` and names the hover ones with `--rise` and `--rise-ink`. Navy turns cinnamon, cinnamon turns navy, an outline fills with its own color, and delete turns red. Never write a separate hover color.
- **Dropdowns**: a plain `<select class="form-select">`. Its open list is styled once in `components/forms.css` (Chrome and Edge; other browsers show their own list), so pages never style options.
- **Photo uploads** in owner tools add `data-frame="4/3"` (the shape the site shows it in), which opens the shared framing popup (`photo-framer.js`). A photo keeps that one shape at every screen size, on the site, in previews and in emails: where space is short, make the whole photo smaller, never give it another `aspect-ratio`, `max-height` or fixed height. A list of photos to reuse adds `data-frame-into="#file-input"`, so a photo from elsewhere is framed for its new place. **Sliders** are `.form-range`, styled in `components/forms.css`.
- **Emails** (`EmailLayout`, `CustomerEmails`, `OwnerEmails`): every one, to customers and to the owner, goes in this order and skips what it doesn't need. Build new ones from these blocks, never from HTML of their own.
  1. The heading, then one short line, under "Hi Jordan," when the name is known (`Greet`). Words the owner wrote that already say hello get no second one.
  2. `Pickup`: the day set large, with the time, place and directions under it. For any email about a pickup day.
  3. `Table`: the bakes, and what they add up to.
  4. `Quote`: what a person wrote, such as a message, a note or a review.
  5. One thing to do. `Highlight`, the block filled with the Primary color, is for a day to pay by or a code; everything else is a `Button`. Never both.
  6. The owner's own message at the bottom, if there is one.
  7. Small print last, under a line.
  - An email to the owner is an `OwnerNews`, which also makes the plain text and what her phone shows.
  - A season's message keeps its border under the logo. No other email has one, and that is on purpose: don't remove it, or add one elsewhere.
- **Writing to customers** (`<message-editor for="Input.Words">`): the one editor for every message, whether she sends it or it goes out by itself. The boxes are on the left, what customers get is on the right, and its script comes with it. Never lay those out by hand.
  - The boxes are Subject, Big heading, Message, Message at the bottom, in that order and with the same limits on every page. The message box keeps its own height: it can be dragged taller, and never stretches to match the preview.
  - The preview has two buttons, Email and Phone. Phone is the notification itself, never the email made narrow, with the boxes for the owner's own title and text. A message she sends also has a switch to leave phones out; one that goes out by itself doesn't. A message that never goes to phones has no buttons. Phones are for news the customer needs; a receipt for what they just did is only emailed.
  - What a page needs different (usual words, {{ }} parts, no phone) goes in `options`. What only that page has, such as photos, goes between the tags and shows under the boxes. `<message-above>` shows over them, and `<message-note>` over the preview.
- **Colors to choose** (`Partials/_ColorPicker`, `color-picker.js`): a button with the color on it that opens the picker, joined to a box for its code. Never the browser's own `type="color"`. The hues, white and black inside the picker are the tool itself, so `color-picker.css` may write them with `hsl()`.
- **Fold-outs** (every `<details>`, from `components/fold.css` and `site.js`): a cinnamon `+` before the words. In 0.35 seconds, on the site's own curve, it turns into a `–` while the rest slides open and fades in, and back again when it shuts. With reduced motion on, it opens at once. Leave its room on the left, and don't underline the words. Only a button or a "Change" link inside a sentence goes without, with `class="no-fold"`. The contact page questions keep their round plus on the right. When only one of a set should be open, such as the pickup dates in the cart, give them the same `data-one-open`. A navy bar can be the summary; its plus is then the surface color.
- **A list she types** (a recipe's steps, `_RecipeText`): a numbered row for each, with the `☰` handle on the left, a box that grows with the text, a trash button, and "+ Add step" underneath. Enter starts the next row, and a pasted list becomes one row a line. Never one big box that counts lines.
- **Reordering**: drag and drop, and nothing else. Whatever can be put in another order has a `☰` handle (`Partials/_DragHandle`) as the first thing on its left, on phones too. Never add up and down arrows, or "Move up" buttons. Put `data-reorder` on the list and load `Sortable.min.js` and `reorder.js`; it saves after each move. Never explain it on the page: everyone knows the handle. It also works with the arrow keys for people who can't drag.
- **Notices** (`.alert`, from `components/status.css`): a tinted box with a 1.5px border in the same color, no icon and no side stripe. `.alert-info` (navy) is good to know, `.alert-warning` (cinnamon) needs attention, `.alert-danger` (red) went wrong. Start with a short `<strong class="alert__title">` in that color; the rest is navy, and one short sentence can go without a title. Use one only for something that matters right now. Don't put how something works in a notice, or say again what the page already says.
- **`.ruled-card`** (`components/ruled-card.css`): one bordered card for a long owner form, such as a bake or a season. Hairlines divide it into `__row`s, and into `__halves` with two `__cell`s that carry about as much each, so neither side runs on alone. A setting that turns on or off is a `__head`: its name and a few words on the left, its switch on the right. The same head works in a plain panel, so every switch looks alike.
- **`.save-bar`**: a hairline with the button that saves on the left, at the end of an owner form. Cancel, or a short note, comes after it.
- **Finishing a task**: on shop pages, the button that sends or saves is `.m-btn .m-btn--fill` (cinnamon). In the owner tools it is `.btn-primary` (navy).
- **Nothing here yet**: `.panel .ld-card`, centered, with the wings, one heading, one sentence and at most a button or two (`.align-self-center`, so it doesn't stretch).
- **How it went** (paid, sent, unsubscribed): the title is `.result-title`.
- **`.bakes-line`**: the bakes someone ordered or asked for, on one line as plain text, never as badges.
- **Codes** (`<code>`): in the site's own font, never monospace.
- **Tools that need setting up first**, such as the AI helper, are grayed out with a link to turn them on beside them, never hidden. Beside a tool, say in one line what it does there. The full list is on its own page, reached from Account settings.
- **Icon buttons**: pills for the bag and Menu; a circle of navy rises on hover.
- **Menu links**: small uppercase labels with an underline that draws; the current page is cinnamon and bold.
- **Link or button**, on owner and customer pages alike. Something that does something, such as Save, Send, Remove or Cancel, is always a button and never looks like a link: `btn btn-outline-primary btn-sm` for the small ones. One that repeats on every row of a list, such as Have it on the shopping list, or that is only a small extra, such as Adjust this photo, uses the quiet outline, `btn btn-outline-secondary btn-quiet btn-sm`. For something that takes you to another page, a text link is preferred, but a button is fine too, so don't change one to the other just to match this line. What is inside the menu and footer looks like the rest of the menu. Already settled: in a table, the name is plain text and Edit is a button at the end of the row; Leave a review and the jump buttons on Content & photos are buttons.
- **Pop-ups**: every question, warning and message in front of the page is the same box, `.ask`, and never the browser's own. A short question is the heading, what happens is plain text under it, and the buttons sit on the left under a line, with the one that goes ahead first. That one is navy, or red when it deletes or cancels something. A form that should ask first puts `data-confirm="Delete this? It can't be undone."` on its button: the question becomes the heading, the rest the text, and the button's own words the answer. Scripts call `askBakery`. Always write it as a question, and leave the second sentence out when there is nothing to add.
- **Remove and Delete** are always a trash can, never the word: `<button type="submit" trash="Delete @bake.Name"></button>`. The `trash` words are read aloud, shown on hover, and the first one is the answer when `data-confirm` asks first. Only a choice inside a dropdown menu, a checkbox that waits for Save, and deleting a whole account are written out.
- **How many can be ordered** starts at the bake's smallest order and goes up by its set size: 6 in sets of 4 is 6, 10, 14. Without a smallest order it starts at one set. When what's left is less than that, the bake shows as sold out. A date's total has to be one that orders of its bakes can add up to. A bake can have other numbers for private pickups (`Product.PrivateAmounts`). `OrderAmounts` decides all of it, and words it.
- **The box at the top right** (`.pop-note`): an approved request that waits for payment, a new message from the bakery, and how something went (`_Notice`, from `TempData.Success` and `TempData.Error`). Always the same small box under the bar, one at a time: how something went first, then the approved request, then the message. Navy on paper is good to know and closes by itself; an approved request and a message stay until they are closed or opened. Cinnamon needs attention and stays until it is closed. The owner's "Saved!" while editing text on the site is the one exception.
- **Closing something**: the X is `.close-x` with the `close` icon, in its own place beside the words and never on top of them.
- **Example text** in an empty box has to be readable on a phone. `site.js` makes a text box tall enough for it; in a one-line box, keep it under about 30 characters.
- **Text links** (`.m-link`, written once in `tokens.css`): the words keep their color, with a 1.5px line under them. On hover the line slips away to nothing, then draws itself back in. Never use it, or `.btn-link`, for a button that does something. A link in a row with buttons is `m-link small link-tap`, which makes it as easy to tap as they are. In a link that is a whole row, put `.m-link` on its name. No page gives a link an underline or a hover color of its own.
- **`.status-pill`** with `.status-{Status}`: one short state, such as Paid or Picked up.
- **`<stamp>`**: one word in a ruled box inside a ring.

## Do's and Don'ts

- Do keep to cream, navy and cinnamon; recolour only through the three CSS variables.
- Do keep corners square and rules 1.5px.
- Do keep stamps to one short word so it stays inside the ring.
- Don't add shadows, gradients or rounded cards.
- Don't add a second display face or lowercase tracked labels.
- Don't add an animation library or new scroll effects.
