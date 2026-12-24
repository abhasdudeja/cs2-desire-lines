# Desire Lines (working name, repository `cs2-od-analyzer`)

An origin-destination (OD) analysis mod for **Cities: Skylines II**. It records where the city's movers (pedestrians, cars, buses, taxis, trucks) go, game day by game day, and lets you explore it
in an in-game panel and in the 3D city. It reads the simulation only, writes only its own files under the mod's data folder, and opens no network port.

The final name is not chosen: the working name is `Desire Lines`, the assembly and namespace root is `CS2Od`. Every place that carries the name is listed in [RENAMING.md](RENAMING.md).

This repository was extracted from a private research repository (a game-analysis lab with an HTTP bridge) at commit `af807a2` (tag `od-fork-point`), keeping only what the OD mod needs.
It is now the source of truth for the OD code. Release blockers and open decisions: [docs/TODO_RELEASE.md](docs/TODO_RELEASE.md).

## Issues and feature requests

Bugs and ideas are welcome: [open an issue](https://github.com/abhasdudeja/cs2-desire-lines/issues). For a bug, please give the game version, the mod version, a rough city size and the steps that lead to it.

## Features

* **Recorder.** ON by default (a first-run notice says what it records and what it costs). Every N game minutes (default 20) it visits ALL movers of the wanted classes, time-sliced under a per-tick budget (default 2 ms, at most 3 ms), decodes class, purpose, origin and
  destination (district zone, 500 m cell or outside connection, building typology), transit lines and passengers, counts each trip once per day, and keeps one compressed file per game day.
* **Panel** (toolbar button, hotkey **Ctrl+Shift+O**, rebindable in the game's Options, Mods, Desire Lines, which also holds the recorder, class and overlay settings): ranked OD table with filters (day or range, 2-hour slices, zones, mode, purpose, origin / destination typology,
  transit line, measure), spider (desire-line) map, radar charts, day A against day B comparison, recorder status and switch, CSV / JSON export.
* **Data per city.** Every city (playthrough) records into its own folder `ModsData/CS2Od/od/<city key>/`, keyed by the game's session id, so two cities never mix; loading an older save of the same city starts a new timeline
  instead of adding to the old days. The Recorder tab lists all cities (name, days, size, last played), deletes one city's data or all (with a confirm step) and sets the overall disk cap (default 500 MB, the oldest days of the
  least recently played city go first); the keep-days setting applies to each city on its own. See [docs/OD_STORE.md](docs/OD_STORE.md) section 3.
* **World tab.** Draws the panel's current view as desire lines (arcs) in the 3D city, up to 150 curves, coloured by mode; off until switched on.
* **Road flow.** Draws, on the roads themselves, how many distinct trips used each road piece over a rolling window of recorder cycles, with a colour legend; off until switched on.
* No HTTP server, no write actions, nothing written into the save.

Details: [docs/OPTIONS.md](docs/OPTIONS.md) (options page, defaults, first-run notice, demo city), [docs/OD_STORE.md](docs/OD_STORE.md) (recorder, store, queries), [docs/OD_UI.md](docs/OD_UI.md) (panel), [docs/COHTML_NOTES.md](docs/COHTML_NOTES.md) (what the game's UI engine renders wrongly, the lint, the checklist for a component), [docs/OD_WORLD.md](docs/OD_WORLD.md) (arcs),
[docs/OD_FLOW.md](docs/OD_FLOW.md) (road flow), [docs/GAME_CLOCK.md](docs/GAME_CLOCK.md) (why the hour comes from the game's clock), [docs/OD_LIVE_TEST_REPORT.md](docs/OD_LIVE_TEST_REPORT.md) (first live run).

Details: [docs/OD_STORE.md](docs/OD_STORE.md) (recorder, store, queries), [docs/OD_UI.md](docs/OD_UI.md) (panel), [docs/COHTML_NOTES.md](docs/COHTML_NOTES.md) (what the game's UI engine renders wrongly, the lint, the checklist for a component), [docs/OD_WORLD.md](docs/OD_WORLD.md) (arcs),
[docs/OD_FLOW.md](docs/OD_FLOW.md) (road flow), [docs/GAME_CLOCK.md](docs/GAME_CLOCK.md) (why the hour comes from the game's clock), [docs/LOCALISATION.md](docs/LOCALISATION.md) (texts, languages, how to add one), [docs/OD_LIVE_TEST_REPORT.md](docs/OD_LIVE_TEST_REPORT.md) (first live run).

## Screenshots

_(placeholder: to be added before the store listing; the panel can be previewed in a browser, see below)_

## Requirements

To build the mod:

* Cities: Skylines II with the official **Modding Tools** installed from the in-game options (this creates `%LOCALAPPDATA%Low\Colossal Order\Cities Skylines II\.cache\Modding` and sets the user
  environment variables `CSII_TOOLPATH`, `CSII_MANAGEDPATH`, `CSII_LOCALMODSPATH`, `CSII_MODPOSTPROCESSORPATH`). The project imports the toolchain's `Mod.props` / `Mod.targets` exactly like the
  game's own template does, and references the game's managed assemblies (`Game`, `Colossal.*`, `Unity.*`, `Cinemachine`, `Unity.Burst`, ...) from `CSII_MANAGEDPATH`.
* A .NET SDK (the mod targets `net48`, C# 9; the game-free test projects target `net9.0`; developed with SDK 9.0).
* Node.js 18.20 or newer (20.10+ / 22 / 24 fine) with npm (the panel is a React UI module built with esbuild; the language files are imported as JSON with `with { type: "json" }`; `npm install` needs the registry once, then works offline from the npm cache).
* Python 3.9 or newer, only for the Python test wrappers and parity models.

## Build

```
cd ui
npm install
npm run build                  # ui/dist/CS2Od.mjs  (the UI module; the banner "Id: CS2Od" is what the game registers)
cd ..
dotnet build src/CS2Od -c Release -p:LocalModsPath=<scratch dir>
```

`CS2Od.dll` and `CS2Od.mjs` end up together in `src/CS2Od/bin/Release/` and are copied by the toolchain to `<LocalModsPath>\CS2Od\`. **Always pass `-p:LocalModsPath=`** unless you really want to
deploy: without it the toolchain empties and refills the live `Mods\CS2Od` folder (`CSII_LOCALMODSPATH`). If `ui/dist/CS2Od.mjs` does not exist the DLL still builds, but the panel then has no front end:
build the UI first. The build runs the toolchain's post processor and the Burst compiler, which takes about 20 seconds.

Browser preview of the panel on the synthetic demo city (no game needed; the demo city exists only here, in the tests and behind a hidden option): `cd ui && npm run build:preview && npm run preview`, then open `http://127.0.0.1:5178/preview/index.html`
(`?scale=2` for 4K). The road-flow section has its own page, see [docs/OD_FLOW.md](docs/OD_FLOW.md) section 10.

Browser preview of the panel on the synthetic demo city (no game needed): `cd ui && npm run build:preview && npm run preview`, then open `http://127.0.0.1:5178/preview/index.html`
(`?scale=2` for 4K, `?view=compare` to open a tab, `?locale=fr-FR` or `?locale=pseudo` for another language / the layout-overflow pseudo-locale). The road-flow section has its own page, see [docs/OD_FLOW.md](docs/OD_FLOW.md) section 10.

## Tests

Everything below is game-free: the game is not needed and is never touched.

```
python run_tests.py            # or  .\run_tests.ps1   (add --no-node / -NoNode to skip the JS tests)
```

It runs, in order: the three C# test projects `tests/OdCore` ("OD OK n"), `tests/OdWorld` ("ODWORLD OK n"), `tests/OdFlow` ("FLOW OK n"), the front end's host self test
`ui/tools/OdUiHost --selftest` ("ODUI OK ..."), the Python wrappers `tests/test_od_*.py` (source layout and safety checks; the C# core against the Python model in `tests/parity/` on 31 queries;
tracker and trip-filter parity), and `node --test` in `ui/` (needs `npm install` there once). A full build of the mod cannot run in CI without the game's assemblies; these tests can.

## Known limits

* **Transit line attribution gap.** The line on rider trips is under-attributed: about 5 % of recorded pedestrian trips carry a transit line, against about 23 % in a census taken at one instant.
  A walker is seen once, usually before its transit leg is known, and after boarding it is a rider aboard a vehicle (skipped by design). Zone, typology, mode and purpose are unaffected.
* **`est` / `coverage`.** For walkers (any mover without a path duration) the expansion estimate equals the count, so coverage reads 1.0 trivially: it is not a completeness measure.
* A recorder cycle is a snapshot: trips shorter than the interval can be missed. Entity ids change on a load, so a trip under way across a save load is counted again.
* Data is keyed by city (the game's session id): a save from a very old game version has none and gets a new city folder at each load until it is re-saved, and which timeline an older save belongs to is decided from frames
  alone ([docs/OD_STORE.md](docs/OD_STORE.md) 3.1 and 3.4; the identity itself is not yet verified in the game). The synthetic demo city is
  hidden in the game (a hidden advanced option; the panel shows an empty state instead).
* Localisation is done in code (en-US, plus a machine-translated fr-FR that still needs a human review: [docs/LOCALISATION.md](docs/LOCALISATION.md)); the settings page, the first-run notice and the language switch have not been seen in the game yet. The game-side parts were live-tested once (39 PASS, 0 FAIL, 12 manual items open).

The full list: [docs/OD_STORE.md](docs/OD_STORE.md) section 5.

## Layout

```
src/CS2Od/      the mod: Mod.cs, CS2Od.csproj; Od/ (game-free core + recorder system), Ui/ (panel), World/ (arcs), Flow/ (road flow)
ui/             the panel's front end (React, esbuild): src/, locales/ (one JSON per language), test/, build.mjs, preview/, tools/OdUiHost (game-free host for the tests and the preview)
tests/          OdCore, OdWorld, OdFlow (C# test projects), parity/ (Python models), test_od_*.py
docs/           design and status documents, release plan, TODO_RELEASE.md
```

## Licence

Not chosen yet: see [LICENSE](LICENSE) (a placeholder: TBD by the owner).
