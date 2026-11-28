# Standalone OD mod: release plan (draft, 2026-11-28)

> Status (extraction done): this is the plan as written in the research repository (commit af807a2, tag `od-fork-point`), kept verbatim as history, so its paths and names are the lab's. Phase 1 (extraction) is what this repository is; item 2 of section 2 (renames) is done here (see `RENAMING.md`); the remaining release blockers are listed in `TODO_RELEASE.md`.

Goal: publish the origin-destination analysis as its own mod on Paradox Mods, FULL panel (OD table, spider map, radar, compare days, recorder, in-world arcs, road flow, legend, export). No HTTP bridge, no write actions.

## 1. Fork or not: recommendation

**Yes, split it into its own repository now, as an extraction and not a long-lived copy.** Tag this commit first (`od-fork-point` on 9ea9a6a: recorder, panel, arcs, flow and legend are built, unit-tested and live-tested: 39 PASS, 0 FAIL).

Why now: the bridge repo is a research lab (226+ capabilities, planners, censuses, an HTTP server on a local port); the OD mod needs its own name, version number, changelog, licence, CI, store page and game-update routine. A public mod must not carry the lab's surface, and the lab must not wait for a store release.

Why not a plain copy: two copies of the recorder drift apart and every bug gets fixed twice. So the new repo becomes the SOURCE OF TRUTH for the OD code; the bridge repo then pulls it in (git subtree or submodule, only `Od/` core plus a thin adapter) and keeps only the HTTP adapter (`OdAdapter.cs`, `BridgeSystem.Od*.cs`, `od_overlay_set`) and the Python tools.

How: copy the OD paths with their history (`git filter-repo --path ...`), then replace the paths in the bridge repo by the subtree. Paths: `mod/CS2Bridge/Od/`, `mod/CS2Bridge/OdUi/` (panel systems, World, Flow), `mod/CS2Bridge.UI/`, `tests/dotnet_od*`, `tests/dotnet_odflow`, the OD test files, `OD_STORE.md`, `OD_UI.md`, `OD_WORLD.md`, `OD_FLOW.md`, `GAME_CLOCK.md`.

## 2. Release blockers found while planning (must be fixed in the new repo)

1. **Data is not keyed by city.** Day files are `od_day_<game day>.jsonl.gz` in one folder. Two cities, or a restored older save, mix in the same file (seen on day 42 here). Needs a city key (save/city identity) in the path or header, and a way to list or delete a city's data.
2. **Namespaces and names of the bridge.** `CS2Bridge.OdUi`, `CS2Bridge.OdWorld`, `Mod.log`, `ModsData/CS2Bridge/...`, UI module id `CS2Bridge`, binding groups `CS2BridgeOd*`. All renamed to the new mod's name; data folder migration note for the owner's existing days.
3. **Settings page.** Recorder on/off, interval, budget, retention, hotkey (rebindable), overlay defaults: currently settings live in JSON + the panel only. Use the game's options UI (`ModSetting`).
4. **Default state.** Decide: recorder OFF until the user enables it (safe, but a new user sees nothing) or ON with a conservative interval and a first-run notice. Recommendation: ON at 20 game minutes, budget 2 ms, with a clear note; overlays OFF.
5. **Demo city.** Remove or hide it (it confuses a public user); keep it only for the preview and tests.
6. **Localisation.** All panel text is English literals. Move to the game's locale system; ship en-US first, others later.
7. **Known gap to state on the store page:** transit line on rider trips is under-attributed (about 5 % of pedestrian trips carry a line against about 23 % in a census); `est` / `coverage` is trivially 1.0 for walkers.
8. **Unverified in the game (owner checklist, 12 items in OD_LIVE_TEST_REPORT.md):** the panel itself, text wrapping, hotkey, hills and bridges, photo mode, frame time.

## 3. Phases

**Phase 0, decisions (owner):** name, licence, repo host and visibility, default state (item 4), supported game version, whether to publish a beta first.
**Phase 1, extraction:** tag, filter-repo into the new repo, build it standalone (csproj with the same references as the bridge: `Game`, `Colossal.Core`, `Colossal.Logging`, `Unity.Entities/Collections/Mathematics/Burst`, UI toolchain via esbuild), tests green, bridge repo switched to the subtree.
**Phase 2, decouple and productise:** items 1 to 6 above, remove the bridge hooks (HTTP, `od_overlay_set`), no network or file writes outside the mod's data folder, uninstall leaves no trace in saves (it writes nothing into the save: verify by loading a save without the mod).
**Phase 3, QA matrix (in the game):** small / medium / large city (the only city tested is 163k population: test one with 500k+), two different saves in a row, a left-hand-traffic map, 2 h soak with the recorder on (memory, file size, no growing faults), save / load / restore, pause and speeds 1 to 3, a heavy mod list (the owner's playset) and a minimal one, hotkey conflicts, ultrawide and 4K layouts, photo mode. Pass criteria: worst tick under 3 ms, no log errors, no frame-time regression above 3 % with the recorder on and about 10 % with 150 arcs on.
**Phase 4, store package:** description (what it shows, how to use it, performance and privacy notes: reads the simulation only, writes only its own files, local only), at least 2 screenshots plus a thumbnail (we can script captures), tags, version 0.9 beta, changelog. Publishing uses the project template's publish configuration and the IDE publish command (Paradox's code-modding dev diary); exact thumbnail and screenshot rules were not found in public documentation: check the publish configuration's comments and the Paradox Mods upload page before the first upload.
**Phase 5, beta then 1.0:** publish 0.9, collect feedback for one to two weeks, fix, publish 1.0.
**Phase 6, maintenance:** semantic versions, changelog, issue tracker, a game-update checklist (the recorder reads internals that can change: `PathElement`, `Controller`, `CurrentVehicle`, `TimeSystem`, overlay API), CI that runs the game-free tests (`dotnet_od*`, node tests) since a full build needs the game's assemblies.

## 4. What stays in the bridge repo
Research harness, HTTP bridge, census and planner tools, `od_live_test.py` (it drives the game over HTTP, so the standalone mod is tested with the bridge as a dev tool), screenshot capture for store images.

## 5. Decisions (2026-11-28, owner: "let's do this your way": the recommendations above were adopted)
1. **Name:** working name "Desire Lines" (repo `cs2-od-analyzer`, namespace `CS2Od`) until the owner picks the final store name; everything that carries the name is listed in RENAMING.md of the new repo, so the change is mechanical. **Licence:** MIT, copyright holder to be filled in by the owner (LICENSE stays a placeholder until then).
2. **Repo:** private until 1.0, then the owner decides on public.
3. **Defaults:** recorder ON at 20 game minutes, 2 ms budget, with a first-run notice; overlays OFF.
4. **Beta first:** publish 0.9, collect feedback for one to two weeks, then 1.0.
5. **Existing days:** start clean in the new city-keyed layout; an optional one-off import tool for the lab's six BuckShit days if the owner wants them.
6. **Scope:** the full panel; all lab-only parts are removed in the fork (extraction agent, 2026-11-28).
