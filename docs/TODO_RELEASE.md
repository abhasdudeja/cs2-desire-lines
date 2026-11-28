# Next work: release blockers and open items

Copied from section 2 of `OD_MOD_RELEASE_PLAN.md` (written in the research repository). Extraction, trimming and renaming are DONE in this repository; of the items below **item 1 is DONE in code and game-free tests** (branch `city-keyed-data`), the others are not implemented yet.
The wording below is the plan's: where it says "the bridge" it means the research repository this was extracted from.

Status of item 2 in this repository: namespaces are `CS2Od`, `CS2Od.Ui`, `CS2Od.World`, `CS2Od.Flow`; `Mod.log` is `CS2Od.Mod.log`; the data folder is `ModsData/CS2Od/...`; the UI module id is `CS2Od` (file `CS2Od.mjs`);
binding groups are `CS2Od`, `CS2OdWorld`, `CS2OdFlow`. What is still open there is the data folder migration note for the owner's existing days (they sit in `ModsData/CS2Bridge/od`) and the final name (`RENAMING.md`).

## Release blockers (must be fixed)

1. **Data is keyed by city. DONE (game-free; the identity needs one live check).** Layout `ModsData/CS2Od/od/<cityKey>/od_day_N.jsonl.gz` (+ `city.json`; an older save of the same city loaded later starts `od_day_N.bK.jsonl.gz`, a new timeline).
   Chosen identity: the game's session id of the playthrough, `Telemetry.GetCurrentSession()` (saved in every save's `SaveInfo.sessionGuid`; evidence with decompile file:line in `OD_STORE.md` 3.1). Done: per-city folders and `city.json`; timelines
   (branches) with `od_days` listing them and reads defaulting to the newest; the recorder follows a city change at load and waits for a missing identity; reads and the panel list only the current city; the panel header names the city;
   Cities section in the Recorder tab (list, delete one or all with a confirm step, disk cap); keep_days per city; overall disk cap `max_disk_mb` (default 500); legacy flat files moved to `_legacy/`; scale test (500k movers x 40 cycles) and the
   fixes it forced (`OD_STORE.md` section 8). Tests: `tests/OdCore/CityTests.cs`, `ui/test/cities.test.js`.
   **Could not be verified without the game:**
   * that `Telemetry.GetCurrentSession()` returns the same value after (a) saving under another name and reloading, (b) renaming the city, (c) a restart of the game, and a different value for a new game on the same map (the decompile says so; no live run);
   * that it is already set on the first tick after a load (the recorder waits for it, so a wrong assumption shows as "waiting for the city identity" in `od_status.idle_reason`);
   * old saves without a session id (a random id per load until re-saved) and the `name+map` fallback, which was never exercised live;
   * the timeline decision on real frames: load an older autosave after recording past it -> `Status().city.branch_notice`, a `.b2` file, and the panel's "An older save was loaded" note; load the newest save again -> branch 1 continues;
   * `MapMetadataSystem.mapName` / `CityConfigurationSystem.cityName` values for a loaded save (display only; a null name shows as `City <8 hex>`);
   * the Cities section and the header badge in the game's UI (text wrapping, the confirm step), and a delete / cap run on a real folder under `ModsData`;
   * the decode cost of a 500k-mover city (about 5.5 s per cycle by extrapolation from 11 microseconds per mover) and the game runtime's GC pauses at that size.
2. **Namespaces and names of the bridge.** `CS2Bridge.OdUi`, `CS2Bridge.OdWorld`, `Mod.log`, `ModsData/CS2Bridge/...`, UI module id `CS2Bridge`, binding groups `CS2BridgeOd*`. All renamed to the new mod's name; data folder migration note for the owner's existing days.
3. **Settings page.** Recorder on/off, interval, budget, retention, hotkey (rebindable), overlay defaults: currently settings live in JSON + the panel only. Use the game's options UI (`ModSetting`).
4. **Default state.** Decide: recorder OFF until the user enables it (safe, but a new user sees nothing) or ON with a conservative interval and a first-run notice. Recommendation: ON at 20 game minutes, budget 2 ms, with a clear note; overlays OFF.
5. **Demo city.** Remove or hide it (it confuses a public user); keep it only for the preview and tests.
6. **Localisation.** All panel text is English literals. Move to the game's locale system; ship en-US first, others later.
7. **Known gap to state on the store page:** transit line on rider trips is under-attributed (about 5 % of pedestrian trips carry a line against about 23 % in a census); `est` / `coverage` is trivially 1.0 for walkers.
8. **Unverified in the game (owner checklist, 12 items in OD_LIVE_TEST_REPORT.md):** the panel itself, text wrapping, hotkey, hills and bridges, photo mode, frame time.

## Also open from the plan

* Owner's older days in `ModsData/CS2Bridge/od` (the research repository's folder) are not migrated by the mod; the flat files of an earlier build of THIS mod in `ModsData/CS2Od/od` are moved to `_legacy/` once.
* Phase 0 decisions (owner): final name, licence (`LICENSE` is a placeholder), repo host and visibility, default state (item 4), supported game version, beta first or not.
* Phase 3 QA matrix and phase 4 store package: see `OD_MOD_RELEASE_PLAN.md` sections 3 and 5.
* CI that runs the game-free tests (`python run_tests.py`); a full build needs the game's assemblies, so CI cannot build the DLL.
* Panel / arcs / flow live checklists that are still MANUAL in `OD_LIVE_TEST_REPORT.md`.
* Decide whether the synthetic demo city (`OdUiDataSynthetic`) is hidden in the product (item 5): it is kept for the preview and the tests and is used when no real store exists or the "Always show demo data" option is on.
