# OD panel: the in-game origin-destination explorer

> Origin: this document was written in the research repository this mod was extracted from (commit af807a2, tag `od-fork-point`). Paths, names and commands are updated for this repository; where a passage still talks about the lab (its HTTP bridge, Python tools or saves) it is kept as history and is marked as such.

Written 2026-11-28 with the game closed. The C# compiles (`dotnet build src/CS2Od -c Release`, 0 errors), the JS unit tests and the game-free C# self test pass, and the
panel was exercised in the browser preview (screenshots at 1080p and 4K proportions). Section 9 lists what was still unverified in the game when this was written (see `OD_LIVE_TEST_REPORT.md` for the first live run) and section 10 is the live test.

An in-game window (toolbar button at the top left + a hotkey) on top of the OD recorder and store (`OD_STORE.md`, `src/CS2Od/Od/`):

* **Filters**: day (and a range), time of day in 2-hour slices, origin zones and destination zones (districts), travel mode, purpose, **origin typology** and **destination typology**
  (`res_high -> commercial`, `outside -> res_low`, ... with a one-click swap of origin and destination), transit line, minimum trips, top N, direction, measure, intra-zone on/off.
* **Views**: ranked OD table (sortable, trips, share, mode split, optional split by purpose / types / line / time) · spider (desire-line) map · radar · day A against day B
  (gain/loss lists, mode shift, delta table) · recorder status and on/off switch.
* **Export** of the current view to CSV and JSON under `<persistentDataPath>/ModsData/CS2Od/od_exports/`, the path is shown in the panel.
* All texts come from the language files (`ui/locales/`), see [LOCALISATION.md](LOCALISATION.md); the English wording quoted in this document is the en-US catalogue.
* Remembers the last filters for the session (JS module state + C# static + the JS store re-reads them after a UI reload), degrades to messages (never an exception) when
  there is no data, no zone or no module, scales with the game's `rem` (1080p and 4K look the same).

## 1. Files

| Part | Path | Notes |
|---|---|---|
| Data seam | `src/CS2Od/Ui/IOdUiData.cs` | days / cities / matrix / spider / compare / status / set_recorder, all JSON text in and out |
| Real data | `OdUiDataReal.cs` + `OdUiDataService.cs` | `CS2Od.OdService.Instance` through the query dictionary of its reads (`OdUiQuery.Parse`) |
| Demo data | `OdUiDataSynthetic.cs` | a deterministic demo city (10 districts + outside, days 20..23, gravity model) loaded into an in-memory `OdStore`; the real OD query code runs over it, so every filter behaves like the real thing |
| UI system | `OdUiSystem.cs` | `UISystemBase` at `SystemUpdatePhase.UIUpdate`, bindings below, hotkey poll, export writer |
| Settings | `OdUiSettings.cs` | options page "Desire Lines": recorder, classes, overlay defaults, hotkey (Ctrl+Shift+O), data buttons, hidden "Demo data"; see `OPTIONS.md` |
| First-run notice | `OdNoticeUiSystem.cs`, `ui/src/ui/FirstRunBanner.js`, `ui/src/lib/notice.js` | banner at the top of the panel + one-time game notification; bindings group `CS2OdNotice` (`Dismiss()`, `OpenOptions()`, values `pending`, `info`) |
| Registration | `OdUiRegistration.cs`, called from `Mod.cs`; the `OdUiCopyDist` target in `CS2Od.csproj` | all wrapped in try/catch: a failure costs the panel, never the mod |
| Export | `OdUiExport.cs` | game-free, sanitised file names, atomic write, 32 MB cap |
| Front end | `ui/` | `src/lib` pure logic, `src/ui` React components, `src/host` game and preview hosts, `locales/` (the texts, one JSON per language, see `LOCALISATION.md`), `build.mjs`, `test/`, `preview/`, `tools/OdUiHost` |
| Tests | `ui/test/*.test.js` (40), `tests/test_od_ui.py` | the JS tests run on REAL replies of the OD module (fixtures dumped by `OdUiHost --selftest --dump`) |

## 2. Architecture

```
 game UI (cohtml)                                                    mod (C#, main thread)
 CS2Od.mjs  --trigger Request(seq, kind, filterJson)-->  OdUiSystem --> IOdUiData --> OdService.Instance (real)  or  synthetic OdService
   store.js     <--value binding matrix/spider/... (envelope)--          (envelope = {"seq","kind","ms","source","body":<od_* body>})
```

* `src/lib/store.js` is the state machine (framework free, tested with a fake host): filters, the newest answer per read, **one request in flight per binding** (a newer request
  of the same kind waits, the newest wins; a catalog request goes first), stale `seq` dropped, a 12 s watchdog, debounced re-reads (220 ms) and persistence (500 ms).
* `src/lib/*.js` are pure: `filters.js` (model, `toQuery`), `aggregate.js` (table grouping, shares, compare lists), `spiderLayout.js` (node/edge geometry, strands per mode, label
  separation), `radar.js` (axes, geometry), `csv.js`, `views.js` (selectors and export text), `format.js`.
* The **Grid** tab (0.9.1, `ui/GridView.js`, `lib/gridModel.js`, `lib/gridLayout.js`) is the small-multiples spider: one small map per zone, so every zone's top partners are visible at once.
  It reads the OD table's matrix with every row asked for (`top` 5000, no extra server read; the store sends it with purpose "grid", so the answer sits in `state.matrix` like the table's)
  and builds the cells in the browser. Rules: ONE line-width scale for all cells (the biggest partner value of the whole city), the SAME map layout in every cell (all zones at their map
  positions as faint dots, the cell's zone as a ring), at most 3 labels per map, zones without a position (outside) on a dock at the right edge, trips with an unknown (`?`) end left out and counted
  in a note, 12 zones at first and "Show more". Click a cell: that zone becomes the centre of the Spider tab. Direction follows the Spider tab's switch. Export: CSV / JSON of zone, partner, value, out, in, mode split.
* `src/ui/*` only draw. Plain DOM + flexbox + inline SVG shapes, **no `<table>`, no symbol glyphs, no SVG text, no native `<select>` or text input** (the game's UI engine is not a browser: read [COHTML_NOTES.md](COHTML_NOTES.md) before adding a component) (typing into the game UI would also fire game hotkeys): dropdowns are
  our own, numbers are picked from lists. The frame is the game's `Panel` (draggable, header, close) when `window["cs2/ui"].Panel` exists, else a plain box (the preview).
* The panel only ever calls `IOdUiData`. It opens no port and never writes game state (a test greps for both).

## 3. Data contract (what `IOdUiData` takes and returns)

Filter = a flat JSON object whose keys are the query parameters of the OD reads (`OD_STORE.md` section 4); a value may be a string, number, boolean or an array (arrays are
joined with `,`, zone lists with `;`). Reply = the **body** of the matching read, or `{"error":"...","kind":"bad_request|unavailable|internal"}`. `IOdUiData` never throws.

| Call | Filter keys used by the panel | Reply |
|---|---|---|
| `Days()` | none | `od_days` body (days with trips, closed flag, per-class coverage, `slice_labels`, `current_day`) |
| `Matrix(f)` | `day, slice, class, purpose, o_type, d_type, line, origin, dest, measure, min, by, top, internal` | `od_matrix` body: `rows` (pair x `by` dimensions, `trips est pax value share share_of_origin dominant_mode`), `zones` (name, kind, x, z, out, in, internal), `totals`, `truncated` |
| `Spider(f)` | the above + `zone, direction, top_n, radar` | `od_spider` body: `centre`, `out` / `in` partner lists (trips, mode split, share, x/z, distance, bearing), `radar` block with axes `modes purposes time_of_day compass typology` |
| `Compare(f)` | `day_a, day_b` + shared filters, `top, sort, per_day` | `od_compare` body: `a`/`b` totals, `rows` (a, b, delta, delta_pct, share_a/b, share_delta_pp), `mode_share`, `zones.gained/lost` |
| `Status()` | none | `od_status` body |
| `SetRecorder(r)` | `enabled, interval_game_minutes, classes, keep_days, max_disk_mb, flush, run_now, delete_city + confirm` | recorder-settings body (settings, `applied`, `status`) |

The panel's own filter model (`src/lib/filters.js`, `DEFAULT_FILTER`) and its mapping:

| Panel field | Query key | Notes |
|---|---|---|
| `day {from,to}` | `day` | `latest`, `N`, `N-M`, `all`; compare uses `cmpA` / `cmpB` -> `day_a` / `day_b` (defaults: the two latest CLOSED days) |
| `sliceFrom, sliceTo` | `slice` | `N` or `N-M`, 0..11 (two game hours each); omitted when the whole day |
| `origins`, `dests` | `origin`, `dest` | district names; `outside` is a zone too |
| `anyZones` | `any_zone` | the "Whole district" filter: trips that start OR end there, trips inside included; applies to every view, the arcs and the road flow. With exactly ONE district it and `centre` are kept equal (`store.setFilter` / `setCentre`), so the previous / next buttons move the road flow too |
| `oTypes`, `dTypes` | `o_type`, `d_type` | `res` (any residential), `res_low res_medium res_high res_row res_mixed commercial industrial office service transit_stop transit_station outside other` |
| `classes`, `purposes` | `class`, `purpose` | modes; purpose groups `work school shopping home leisure service other` |
| `line` | `line` | substring of a line name (the dropdown lists the names read with `by=line`) |
| `minTrips`, `tableTop`, `internal`, `measure` | `min`, `top`, `internal`, `measure` | |
| `groupBy` | `by` (always starts with `class`) | extra table dimensions: `purpose o_type d_type line slice` |
| `centre`, `direction`, `topN`, `radarAxis` | `zone`, `direction`, `top_n` | `radarAxis` is client side (`typology modes purposes time_of_day compass partners`) |

## 4. Bindings (group `CS2Od`)

| Name | Direction | Type | Meaning |
|---|---|---|---|
| `panelOpen` | C# to JS | bool | window open (hotkey and button both flip it) |
| `source` | C# to JS | string | `real` or `synthetic` (the panel shows a DEMO DATA badge) |
| `state` | C# to JS | string | last saved filters JSON (survives a city reload within the session) |
| `days`, `cities`, `matrix`, `spider`, `compare`, `status`, `recorder` | C# to JS | string | envelope `{"seq","kind","ms","source","body"}` of the newest answer of that read |
| `exportResult` | C# to JS | string | envelope with `body` = `{"ok","kind","path","bytes"}` or `{"ok":false,"error"}` |
| `Toggle()`, `SetOpen(bool)` | JS to C# | trigger | window |
| `Request(int seq, string kind, string filterJson)` | JS to C# | trigger | `kind` = days / cities / matrix / spider / compare / status / recorder |
| `Export(int seq, string kind, string stem, string content)` | JS to C# | trigger | `kind` = csv / json; the C# side adds a timestamp and the extension |
| `SaveState(string)`, `SetDemo(bool)` | JS to C# | trigger | remember filters / force the demo city |

Why `seq`: a newer answer of the same kind must not be replaced by a late older one, and after a UI reload the binding still holds the last value; the store starts its counter at a
random offset, drops anything that is not its in-flight `seq`, and drops stale replays.

## 5. Real and demo data, and how the real store is wired (done)

**Superseded by `OPTIONS.md` section 5:** the demo city is only shown when the hidden advanced option "Demo data" is on; with no running store the panel shows an empty state. The text below is the original design.

`OdUiSystem.Data` picks per call: the demo city when the options page says "Always show demo data", when `SetDemo(true)` was sent from the Recorder tab, or when
`CS2Od.OdService.Instance` is null (no city yet / module not created); otherwise `OdUiDataReal`. The `source` binding changes when the choice changes and the panel resets its data.

To wire a different store (or a changed OD API) behind the panel: implement `IOdUiData` (six methods returning JSON text; return `OdUiQuery.Error(kind, message)` on failure),
and change the two `new OdUiDataReal()` / `new OdUiDataSynthetic()` lines in `OdUiSystem.Data`. For the OD module nothing else is needed: `OdUiDataService` turns the filter JSON
into the query dictionary and calls `OdService.Matrix(q)` / `Spider(q)` / `Compare(q)` / `Days()` / `Status()` / `Set(q)`, the same methods the typed API calls.

## 6. Build, deploy, preview, test

```
cd ui
npm install            # esbuild 0.25, react 18.3.1 + react-dom (preview and tests only)
npm run build          # dist/CS2Od.mjs  (ES module, banner "Id: CS2Od", default export register(moduleRegistry))
npm test               # node --test test/*.test.js   (about 140 tests, ~1 s; test/cohtml.test.js is the game-UI compatibility lint)
npm run build:preview && npm run preview     # browser preview on http://127.0.0.1:5178/preview/index.html (needs dotnet; ?scale=2 for 4K, ?fresh=1, ?latency=300, ?view=<tab>, ?locale=fr-FR|pseudo; screenshots: LOCALISATION.md section 8)
dotnet build src/CS2Od -c Release        # DLL; the `OdUiCopyDist` target copies dist/** into the output, the toolchain's DeployWIP then copies it into Mods/CS2Od
python -m unittest tests.test_od_ui          # node tests + bundle banner + C# host self test + wiring checks
```

* **Deploy**: `Mods/CS2Od/CS2Od.mjs` next to `CS2Od.dll`. The `OdUiCopyDist` target in `CS2Od.csproj` runs before the toolchain's post processor and `DeployWIP`,
  and is skipped silently when `dist/CS2Od.mjs` does not exist (a machine without Node still builds the DLL; the panel then just has no front end). Build the UI first.
  If you ever need the manual step: copy `ui/dist/CS2Od.mjs` to `%LOCALAPPDATA%Low/Colossal Order/Cities Skylines II/Mods/CS2Od/`.
* **Careful**: `dotnet build src/CS2Od` deploys into the live Mods folder (`RemoveDir` + copy) whenever `CSII_LOCALMODSPATH` is set; pass `-p:LocalModsPath=<scratch>` to build
  without touching it.
* **Why esbuild and not the official webpack template**: the toolchain in `.cache/Modding` ships only `Mod.props`, `Mod.targets` and the Unity project; the UI template is not installed. The
  installed mods (`.cache/Mods/pdx_mods`: LineTool, FindIt, BetterTransitView, InfoLoom, Anarchy, ...) ship plain ES modules that read `window.React` and `window["cs2/api"|"cs2/ui"|"cs2/l10n"|"cs2/bindings"|"cs2/modding"]`
  and `export { hasCSS, default }`; the game log (`Logs/Modding.log`) shows it registering them as "UI Module {m_ModuleId ...}" from the banner comment. esbuild produces exactly that shape
  from one dependency and builds offline. Gaps against the official template: no TypeScript types for `cs2/*`, no webpack public path (`coui://ui-mods/`), no scss modules. None is needed here.

## 7. What was verified in installed mods (so it is not guesswork)

* UI module registration: `export default function(registry){ registry.append("GameTopLeft", Component) }` (BetterTransitView, InfoLoom, others); `hasCSS` false means no sidecar `.css`.
* Bindings: `window["cs2/api"].bindValue(group, name, fallback)` + `.subscribe(cb)` (-> `{value, dispose}`), `trigger(group, name, ...args)`; C#: `UISystemBase`, `ValueBinding<T>`,
  `TriggerBinding<T1..T4>`, `AddBinding`, registered with `updateSystem.UpdateAt<T>(SystemUpdatePhase.UIUpdate)` (the enum value 22 BetterTransitView passes).
* Game components used by mods: `Panel` (`draggable`, `onClose`, `header`, `initialPosition {x,y}` as screen fractions, `className`), `Button` (`variant="floating"`, `src`, `selected`,
  `onSelect`), `Tooltip`. Sizes are in `rem` (the game scales the root font size).
* Hotkey: `ModSetting` + `[SettingsUIKeyboardAction(name, ActionType.Button, usages...)]` + `[SettingsUIKeyboardBinding(BindingKeyboard.X, name, ...)]` on a `ProxyBinding`
  property, `RegisterKeyBindings()`, `GetAction(name)`, `shouldBeEnabled = true`, read with `IsPressed()` and edge detection (BetterTransitView, Anarchy).
* The toolbar button shows the game's own icon `Media/Game/Icons/Pathways.svg` (used by an installed mod, so the path exists; the map pin it replaced was shared with other mods' buttons and hard to tell apart); no image file ships. Hover tooltip: "Origin-destination analysis (OD panel)".

## 8. Limits (by design)

* The window exists only in a loaded city (`GameMode.Game`); the main menu has no button.
* Tables show 150 rows and 200 more per click; the matrix read is capped at 5000 rows (`truncated` is shown). Large day ranges with many split dimensions are heavy: that is a store cost, not the UI's.
* Compare has no per-slice A/B. A day in progress is partial; compare defaults to the two latest closed days.
* Zone names are the recorder's (district names, `cell_ix_iz` labels, `outside`); the spider needs zones with coordinates (districts and cells have them; a zone without goes on a ring).
* No text input anywhere on purpose; the transit line is chosen from the names the store holds.

## 9. Unverified (needs the game)

1. That the module loads from `Mods/CS2Od/CS2Od.mjs` of a LOCAL mod the way the pdx ones do (the log pattern says yes; confirm "Registered UI Module ... CS2Od" in `Logs/Modding.log`).
2. That `GameTopLeft` mounts the button and that the game `Panel` renders our width/height (`.od-panel` 1180 rem) without clipping; the fallback frame is used only if `ui.Panel` is missing.
3. The hotkey: usages `DefaultTool` and `Tool`, default Ctrl+Shift+O; the binding may clash with another mod's (rebind in Options, Mods, Desire Lines).
4. `ValueBinding<string>` carrying 0.3-1.1 MB replies (a 5-dimension 3-day matrix is about 1.1 MB in the synthetic city) and the CPU of one read on a big real store (the status line shows ms per read).
5. Pointer behaviour inside the game (dropdown overlay is `position: fixed` inside the panel; the game's `Panel` may transform, which then limits the click-away area to the panel).
6. SVG details in cohtml: `stroke-dasharray`, shapes in the spider and radar. Chart labels are HTML over the SVG (not SVG text) since the first live look; see COHTML_NOTES.md section 5 for everything that still needs a look in the game.
7. Export from the game writes to `ModsData/CS2Od/od_exports/` (the C# path is `Application.persistentDataPath`, the same root the monitors use).

Grid tab, to confirm in the game: four cells per row at 1080p (cell 200 rem), the dashed dock line and the round line caps render, the label chips are readable at the cell size, a click opens the Spider tab on that zone,
the read with 5000 rows is fast enough on a big city (the status line shows the ms).

## 10. LIVE TEST CHECKLIST (game open, a city loaded)

Build first: `npm run build` in `ui`, `dotnet build src/CS2Od -c Release` (deploys), restart the game, load a city. Check `Logs/Modding.log` for
`Registered UI Module ... CS2Od` and `Logs/CS2Od.log` for `CS2Od panel: UI system created (bindings group CS2Od)`; no `OD panel` warnings.

| # | Do | Expect |
|---|---|---|
| 1 | Look at the top-left toolbar area | a round map-marker button |
| 2 | Click it (or press Ctrl+Shift+O) | window opens with the DEMO DATA badge if the recorder has nothing, else RECORDED; the table shows ranked district pairs |
| 3 | Drag the header; click X | moves; closes. Open again: same tab and filters |
| 4 | Recorder tab: Switch recording ON, wait a game day (or "Record a cycle now") | badge RECORDING, `Trips today` grows, `Worst tick` stays under 3 ms, a day appears in Recorded days |
| 5 | OD table: Origin type = Res high, Destination type = Commercial | summary line shows both, trips fall, origins are residential-high zones only |
| 6 | Swap origin / destination, set Origin type Outside, Destination type Res low | rows are outside to residential |
| 7 | Time of day: click slice 06 then 10 | summary "06-10", table recomputes |
| 8 | Travel mode: pick Bus; Purpose: Work; Transit line: one line | rows shrink; mode bars are all bus |
| 9 | Click a destination name | jumps to the Spider tab centred on it |
| 10 | Spider: Out / In / Both, Show all zones | widths follow trips, colours follow the main mode; geography matches your map (north up); click a node re-centres |
| 11 | Radar: change the axes (type, mode, purpose, time, compass, partner zones) | polygons blue (leaving) and orange (arriving); hover an axis for numbers |
| 12 | Compare: choose two recorded days | KPIs, gains and losses, mode shift, delta table; a day with no data warns |
| 13 | Export CSV / Export JSON on each tab | path shown in the footer; open the file: header + one line per row; JSON has the filter text and the raw reply |
| 14 | Options, Mods, "Desire Lines": rebind the key; switch on the advanced options and tick "Demo data" | key works; badge becomes DEMO DATA |
| 15 | Load a different save | panel still opens; filters remembered; no UI error in `Player.log` |
| 16 | Resolution 1080p and 4K | same proportions, text readable |
| 17 | With no recorded day (fresh install, recorder OFF) and demo off | friendly "No trips match" / "Loading" messages, no console errors |
| 18 | Load a second city (a new game, or another playthrough) and open the panel | the header badge shows that city's name; Recorded days is empty or its own; the first city's days are not listed |
| 19 | Recorder tab, Cities section | both cities listed, the loaded one marked CURRENT (last played "now"), the other with its days, size and last-played time; Total on disk and the cap dropdown |
| 20 | Delete data of the NON-current city: click it, read the confirm text, click "Yes, delete" | the row disappears and its folder is gone from `ModsData/CS2Od/od`; the current city's days are untouched |
| 21 | Load an older autosave of a city after recording past it, let one cycle run | the note "An older save was loaded", a Timelines line under Recorded days, a `.b2` day file in the city folder; loading the newest save again continues timeline 1 |

If the button is missing: the module did not register (item 1 of section 9); also read `Logs/UI.log`. If the window is blank: the panel logs `[CS2Od] ...` messages
with `console.error` (visible in the game's UI DevTools, which the modding wiki describes for the `--uiDeveloperMode` launch option; not tried here); `could not start the OD panel`
means `window["cs2/api"]` was not what it expects, `panel error` is a render error caught by the error boundary (the rest of the game UI is unaffected).
