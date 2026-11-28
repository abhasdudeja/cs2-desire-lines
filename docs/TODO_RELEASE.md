# Next work: release blockers and open items

Copied from section 2 of `OD_MOD_RELEASE_PLAN.md` (written in the research repository). Extraction, trimming and renaming are DONE in this repository; **none of the items below is implemented yet**.
The wording below is the plan's: where it says "the bridge" it means the research repository this was extracted from.

Status of item 2 in this repository: namespaces are `CS2Od`, `CS2Od.Ui`, `CS2Od.World`, `CS2Od.Flow`; `Mod.log` is `CS2Od.Mod.log`; the data folder is `ModsData/CS2Od/...`; the UI module id is `CS2Od` (file `CS2Od.mjs`);
binding groups are `CS2Od`, `CS2OdWorld`, `CS2OdFlow`. What is still open there is the data folder migration note for the owner's existing days (they sit in `ModsData/CS2Bridge/od`) and the final name (`RENAMING.md`).

## Release blockers (must be fixed)

1. **Data is not keyed by city.** Day files are `od_day_<game day>.jsonl.gz` in one folder. Two cities, or a restored older save, mix in the same file (seen on day 42 here). Needs a city key (save/city identity) in the path or header, and a way to list or delete a city's data.
2. **Namespaces and names of the bridge.** `CS2Bridge.OdUi`, `CS2Bridge.OdWorld`, `Mod.log`, `ModsData/CS2Bridge/...`, UI module id `CS2Bridge`, binding groups `CS2BridgeOd*`. All renamed to the new mod's name; data folder migration note for the owner's existing days.
3. **Settings page.** Recorder on/off, interval, budget, retention, hotkey (rebindable), overlay defaults: currently settings live in JSON + the panel only. Use the game's options UI (`ModSetting`).
4. **Default state.** Decide: recorder OFF until the user enables it (safe, but a new user sees nothing) or ON with a conservative interval and a first-run notice. Recommendation: ON at 20 game minutes, budget 2 ms, with a clear note; overlays OFF.
5. **Demo city.** Remove or hide it (it confuses a public user); keep it only for the preview and tests.
6. **Localisation. DONE in the `localisation` branch (code and game-free tests; the game checks remain).** Every panel text is a key in `ui/locales/<locale>.json` (en-US, plus a complete **machine-translated fr-FR that a human must review before release**), read through the game's `useLocalization().translate`; the options page texts are in `src/CS2Od/Ui/OdLocale.cs`. Plural forms, number separators, a `?locale=pseudo` preview and tests (every key exists, no raw English literal in the components, language parity) are in. Mechanism, evidence and how to add a language: [LOCALISATION.md](LOCALISATION.md). **Not verifiable without the game** (LOCALISATION.md section 9): the registration with the game's localisation manager and the `CS2Od.Area[key]` ids, the live language switch (panel and options page), the `translate` fallback and `Meta.*` lookups, glyphs and widths of French text in the real panel, the options page rows and key binding name. Still open: a human review of fr-FR, more languages, the first-run banner's own keys (area `Banner`), and the 12 / 24 hour clock setting is not applied to the slice labels.
7. **Known gap to state on the store page:** transit line on rider trips is under-attributed (about 5 % of pedestrian trips carry a line against about 23 % in a census); `est` / `coverage` is trivially 1.0 for walkers.
8. **Unverified in the game (owner checklist, 12 items in OD_LIVE_TEST_REPORT.md):** the panel itself, text wrapping, hotkey, hills and bridges, photo mode, frame time.

## Also open from the plan

* Phase 0 decisions (owner): final name, licence (`LICENSE` is a placeholder), repo host and visibility, default state (item 4), supported game version, beta first or not.
* Phase 3 QA matrix and phase 4 store package: see `OD_MOD_RELEASE_PLAN.md` sections 3 and 5.
* CI that runs the game-free tests (`python run_tests.py`); a full build needs the game's assemblies, so CI cannot build the DLL.
* Panel / arcs / flow live checklists that are still MANUAL in `OD_LIVE_TEST_REPORT.md`.
* Decide whether the synthetic demo city (`OdUiDataSynthetic`) is hidden in the product (item 5): it is kept for the preview and the tests and is used when no real store exists or the "Always show demo data" option is on.
