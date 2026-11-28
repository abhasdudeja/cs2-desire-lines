# The game's UI engine is not a browser: what breaks, the rules, the checklist

The panel is a React UI module that runs inside **Coherent cohtml** (the game's HTML renderer). It looks right in Chrome or Edge (the browser preview, `docs/OD_UI.md` section 6) and was wrong in the game.
The browser preview therefore proves nothing about these points; `ui/test/cohtml.test.js` is the guard. This file is the knowledge behind that test.

## 1. Evidence: the first look inside the game (2026-11-28)

A screenshot of the panel in the game (a build of this panel code, table tab, 1080p; kept by the owner as `game_after_relaunch.png`, about 2 MB so not committed) showed, with the same code that looks fine in a browser:

| What was seen | Cause | Fix in the code |
|---|---|---|
| The OD table drawn as ONE VERTICAL LIST, every cell on its own line (headers `#`, `Origin`, `Destination`, `Trips`, ... one under the other, then the rows' cells one under the other) | cohtml does no table layout: `<table>`, `<tr>`, `<td>` are not laid out as a grid | Flex rows (`ui/src/ui/grid.js`), no table element anywhere |
| Empty boxes for the dropdown arrow, the sort arrow after `Trips`, the swap icon of `Swap origin / destination`, and the separator in `388 pairs, 23,243 trips (middle dot) latest day` | the game's font has no glyph for the black triangles, the up-down arrows and the middle dot (and so, presumably, not for the check mark, cross, arrows and ellipsis sign either) | CSS shapes (`od-chev`, `od-tick`, `od-swap`, `od-cross`, `od-sep`) or ASCII |
| `388pairs, 23,243trips` | a text node that follows an element loses its leading space (`<b>388</b> pairs`); a trailing space before an element is kept | `h()` in `jsx.js` and `tRich` in `i18nUi.js`, section 3 |
| The colour dot of `Pedestrian` in the Main mode column on its own line above the word | `float: left` on the dot did not float | the dot and the text are items of a flex row (`od-mode`) |
| Player.log: `Unable to parse declaration: align-items - start`, earlier `display - inline-block` / `inline-flex` | cohtml parses only part of the CSS value vocabulary | the lint (section 2) |
| The mouse wheel did not scroll `overflow-y: auto` boxes | cohtml scrolls only with its own component | `ui/src/ui/ScrollArea.js` uses the game's `Scrollable` (earlier fix, kept) |
| Earlier (same day): `63% . 88 arcs` drawn on four lines | every React text node is laid out on its own | `h()` merges adjacent strings into one text node (earlier fix, kept) |

Installed workshop mods were read for further evidence (bundles in the game's `.cache/Mods/pdx_mods`): they draw inline `<svg>` with `viewBox`, paths and polygons sized in `rem` (BetterTransitView),
use `text-overflow: ellipsis` and `linear-gradient` (Traffic Tool Essentials), `Scrollable` (several) and `transform`. None of them draws SVG `<text>`. `gap` appears in some (how it renders is
unverified); one also writes `inline-flex`, which the game's log reports as unparseable.

## 2. The rules (and the lint that enforces them)

`cd ui && node --test test/cohtml.test.js`. A justified exception goes into `ui/test/cohtml.allow.json` (`rule`, `file`, optional `contains`, a `why`); an entry that nothing triggers any more fails the test.

| Rule | Fails on | Use instead |
|---|---|---|
| `table-element` | `<table> <thead> <tbody> <tfoot> <tr> <td> <th> <caption> <colgroup> <col>` in a component, or a CSS selector on one | `Grid`, `GridHead`, `GridRow` (`ui/grid.js`): a flex row per row, a block cell per column with `flex: 0 0 Nrem` or `flex: G 1 0`, `min-width: 0; overflow: hidden; text-overflow: ellipsis; white-space: nowrap`, numbers `text-align: right` |
| `display` | any `display` other than `flex`, `block`, `none`: `inline`, `inline-block`, `inline-flex`, `table*`, `grid`, `contents`, `list-item`, ... (JS style props and CSS strings) | a flex row; the default `inline` of `span` / `b` is fine, never write it |
| `flex-align` | `align-items`, `align-self`, `align-content`, `justify-*` with `start`, `end`, `left`, `right`, `self-start`, `self-end` | `flex-start`, `flex-end`, `center`, `space-between`, `stretch` |
| `sticky` | `position: sticky` | nothing sticky (the header row is simply the first row) |
| `gap` | `gap`, `row-gap`, `column-gap` (unverified for flex in cohtml) | margins on the children |
| `float` | `float: left / right` | a flex row |
| `pseudo-element` | `::before`, `::after`, `:before`, `:after` (so also `content: "glyph"`) | a real element |
| `svg-text` | `<text>`, `<tspan>`, `<textPath>` | an HTML label over the SVG (`ui/chartBox.js`: `ChartBox` + `Lab`) |
| `native-input` | `<input> <select> <textarea>` | the panel's own dropdowns and chips (typing into the game UI also fires game hotkeys) |
| `intl` | `Intl`, `toLocaleString`, `toLocaleDateString`, `toLocaleTimeString` | `lib/i18n.js` and `lib/format.js` (the wiki says cohtml's JS has no `Intl`) |
| `non-ascii` | in JS (comments excepted), the language files and the C# strings: any character that is not ASCII or an accented Latin letter (`U+00C0` to `U+00FF` without the multiplication and division signs, plus `U+0152`, `U+0153`, `U+0178`); `\uXXXX` escapes are decoded | ASCII (`-`, `->`, `...`, `x`), or a drawn shape |

Characters that are NOT allowed, with the reason: `U+00B7` middle dot (seen as a box), `U+25BC` and `U+25B2` triangles (seen), `U+21C5` (seen), `U+2713` check and `U+2715` cross, `U+2192 U+2190 U+2194 U+2191` arrows,
`U+2026` ellipsis sign, `U+2013` and `U+2014` dashes, `U+00A0` no-break space (unknown, so avoided: French uses a plain space before `%` and `:` and as thousands separator).
The French letters are assumed fine because the owner confirmed accents render; a check in the game with the French language is still open (section 5).
The one allow-list entry: the pseudo-locale in `lib/i18n.js` (preview and tests only).

## 3. Whitespace at element boundaries

* **Never rely on a space at the start of a text node that follows an element.** `h()` (the JSX factory, `ui/jsx.js`) rewrites such a string child: the leading whitespace is cut and becomes `margin-left: 0.3em`
  on a span (`od-sp`) that holds the rest of the text. A trailing space before an element is left alone (seen to be kept).
* Texts built from the catalogue with elements inside (`tRich`, for example `{PAIRS} pairs` with a bold number) are a flex row (`od-rich`): each element and each text piece is a flex item, the leading and trailing
  space of a piece is a margin of its item. Margins on flex items are the reliable case.
* Adjacent strings and numbers are merged into one text node (earlier fix): do not build a line from several strings expecting them to sit side by side as separate nodes.
* Separators between parts of a line are a drawn rule (`<Sep />`) or a hyphen inside the text, never a middle dot.

## 4. Checklist: adding a component

1. Layout: flexbox only (`display: flex`, `flex-direction`, `flex: 0 0 Nrem` / `flex: G 1 0`, `min-width: 0` on a shrinking item). No table, grid, inline-block, inline-flex, float, sticky, gap. Sizes in `rem`.
2. A table is `Grid` + `GridHead` + `GridRow` with a column list (`{ id, w | grow, num, label, sort }`); the same column list for the header and every row.
3. Text: ASCII and French accents only. An arrow, a check, a cross, a triangle is a CSS shape (`Chev`, `Tick`, `CrossIcon`, `SwapIcon`, `Sep` in `widgets.js`) or ASCII (`->`).
4. Text with an element inside: `tRich`, or make the parts flex items; a text that starts with a space after an element is handled by `h()` but prefer a margin class.
5. Charts: shapes in `ChartBox` (1 SVG unit = 1 rem), labels as `Lab` (HTML). No `<text>`.
6. Scrolling: `ScrollArea` (the game's `Scrollable`), never `overflow: auto` alone.
7. No native input / select; no `Intl`, `toLocaleString`; no pseudo-elements.
8. Run `cd ui && npm run build && node --test`; the lint test must stay green without a new allow-list entry. Then look at the new screen in the game, not in the preview.
9. Each text node is laid out on its own: do not depend on inline formatting of mixed text and elements; use flex items.

## 5. What could not be verified without the game (to capture and check)

Everything above was derived from the first screenshot and from reading the code; the game was not opened for this change. Unverified:

* The flex table: that the rows line up (fixed `flex: 0 0 Nrem` plus `flex: G 1 0` cells), that `text-overflow: ellipsis` works in a block cell, and that the sort chevron sits well next to the header text.
* The drawn shapes: `transform: rotate()` on a small bordered box (the chevron, the check, the cross, the swap icon); `border-right` + `border-bottom` rendering with 2 rem lines at 1080p and 4K.
* `h()` / `tRich`: that an inline span with `margin-left` and a flex item with `margin-left` give the expected 0.3 em gap (the summary line `388 pairs, 23,243 trips`).
* Charts: that inline SVG shapes (lines, circles, polygons with `stroke-opacity`, `stroke-dasharray`) render, that the HTML labels sit on the right spots over them (the spider and radar have a fixed rem size, 540 x 470 and 452 x 452), that the labels' `pointer-events` pass the mouse to the shapes under them and that a label's own hover / click works.
* `title` attributes (tooltips on buttons, rows and chips) are the browser's native tooltips; cohtml probably shows none (the game has its own `Tooltip` component, used only for the toolbar button). Texts that only exist in a tooltip: Table.LinkTip, the measure tips, the swap tip, the delete tips.
* `position: fixed` of the dropdown click-catcher inside the game's `Panel` (it may be transformed), `position: absolute` dropdown lists inside `Scrollable`.
* French: accented letters in the game's font; the plain-space thousands separator.
* `localeCompare` is used for sorting names (`lib/aggregate.js`); it works without `Intl` in the engines seen so far, but it was not looked at in the game with accented names.
* The legend card (`OverlayLegend`), the first-run banner, the empty state and the road-flow section were only read for the problem classes of this file: they use flex, margins, no tables, no glyphs; the legend ticks of the flow section were changed from `transform: translateX(-50%)` to a negative margin.

Screens to capture in the game (1080p; then 4K and French for the first three): the OD table with the default split and with two split dimensions and a sorted column; the summary line; a dropdown open (zone list with check marks); Spider map with partner labels, hovering a label; Radar;
Compare days (gains, losses, table); Recorder and data with the Cities list and a delete confirm; World tab with the road-flow section and its legend; the legend card with an overlay on and the panel closed; the first-run banner; the empty state of a new city.
