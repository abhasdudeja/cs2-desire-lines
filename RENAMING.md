# Name decision (2026-11-28)
Display name: **Desire Lines** (was the working name "OD Analyzer"). Licence: MIT, holder in LICENSE and the UI module author in ui/build.mjs ("Author:" banner line): change both if you prefer another name or handle.
The INTERNAL id stays `CS2Od` (assembly, namespaces, UI module id, binding groups, data folder `ModsData/CS2Od`): it is not shown to players, and changing it after publishing would orphan players' settings and recorded data. Only the display name can be edited later on the store page.

# Renaming the mod

The working name is **Desire Lines** (repository `cs2-od-analyzer`, assembly and root namespace `CS2Od`). The owner has not chosen the final name. Every place that carries the name is listed
here, grouped by how risky it is to change. Use a search for `CS2Od` (case-sensitive) and for `cs2od` / `cs2-od` (lower case) to find any I missed, then run `python run_tests.py`:
the tests compare the C# binding names with the JS ones and the log / group names with each other, so a half-done rename fails loudly.

Placeholders below: `NEW` = the new identifier (no spaces, a valid C# identifier, for example `OdAtlas`), `New Name` = the display name.

## 1. Code identifiers (a global replace of `CS2Od`, careful with the three binding groups)

| What | Where | Value now |
|---|---|---|
| Assembly name, root namespace | `src/CS2Od/CS2Od.csproj` (`AssemblyName`, `RootNamespace`) | `CS2Od` |
| The project folder and file | `src/CS2Od/`, `src/CS2Od/CS2Od.csproj`, and every path to them (`run_tests`, `tests/*/*.csproj`, `ui/tools/OdUiHost/OdUiHost.csproj`, `tests/test_*.py`, docs) | `CS2Od` |
| C# namespaces | every `.cs` file: `CS2Od`, `CS2Od.Ui`, `CS2Od.World`, `CS2Od.Flow` | `CS2Od*` |
| Logger name (= `Logs/<name>.log`) | `src/CS2Od/Mod.cs` (`nameof(CS2Od)`), `src/CS2Od/Od/OdRecorderSystem.cs` (`LogManager.GetLogger("CS2Od")`) | `CS2Od` |
| `OdHost.ModName` default | `src/CS2Od/Od/OdModel.cs`, set in `Mod.cs` | `CS2Od` |
| Log message prefixes | `Mod.log.*("CS2Od panel: ...")`, `"CS2Od world arcs: ..."`, `"CS2Od road flow ..."` in `Ui/`, `World/`, `Flow/` | `CS2Od ...` |
| Settings file and hotkey action | `src/CS2Od/Ui/OdUiSettings.cs` (`[FileLocation("ModsSettings/CS2Od/CS2Od")]`, `kToggleAction = "CS2Od_Toggle"`), `OdUiRegistration.cs` (`LoadSettings("CS2OdUi", ...)`, a free key) | `ModsSettings/CS2Od/CS2Od`, `CS2Od_Toggle` |
| Options page title (display name), option and notice texts | `src/CS2Od/Ui/OdLocale.cs` tables `EnUs` / `FrFr` (`Settings.Title`, `Notice.Title`, `Notice.Text`, the option rows), `ui/locales/*.json` (`Banner.Welcome`) | `Desire Lines` -> `New Name` |
| Notice bindings group, notification id | `src/CS2Od/Ui/OdNoticeUiSystem.cs` (`Group = "CS2OdNotice"`, `ToastId = "CS2Od.FirstRun"`), `ui/src/lib/notice.js` (`NOTICE_GROUP`) | `CS2OdNotice`, `CS2Od.FirstRun` |
| Localisation ids and resource names | `gameId()` in `ui/src/lib/i18n.js` and `OdLocale.GameId` (`CS2Od.<Area>[key]`), the embedded resource names `CS2Od.lang.<locale>.json` (`CS2Od.csproj`, `OdLocale.cs`); change both ends together (a test compares the formulas) | `CS2Od.` |

## 2. Binding groups: C# and JS must change TOGETHER (a mismatch leaves the panel blank)

| Group | C# | JS | Tests |
|---|---|---|---|
| `CS2Od` (panel) | `src/CS2Od/Ui/OdUiSystem.cs` (`Group`) | `ui/src/host/gameHost.js` (`GROUP`) | `ui/test/ui.test.js` |
| `CS2OdWorld` | `src/CS2Od/World/OdWorldUiSystem.cs` (`Group`) | `ui/src/lib/world.js` (`WORLD_GROUP`) | `ui/test/world.test.js`, `tests/test_od_world.py` |
| `CS2OdFlow` | `src/CS2Od/Flow/OdFlowUiSystem.cs` (`Group`) | `ui/src/host/flowHost.js` (`FLOW_GROUP`) | `ui/test/flow.test.js`, `tests/test_od_flow.py` |
| `CS2OdNotice` (first-run notice) | `src/CS2Od/Ui/OdNoticeUiSystem.cs` (`Group`) | `ui/src/lib/notice.js` (`NOTICE_GROUP`) | `ui/test/notice.test.js`, `tests/test_od_settings.py` |

## 3. UI module

| What | Where | Value now |
|---|---|---|
| Module id (banner `Id:`) and author | `ui/build.mjs` (`banner`) | `Id: CS2Od`, `Author: TBD` |
| Output file name | `ui/build.mjs` (`outfile`), `src/CS2Od/CS2Od.csproj` (`OdUiCopyDist` condition), `tests/test_od_ui.py`, `ui/package.json` description | `CS2Od.mjs` |
| npm package name | `ui/package.json`, `ui/package-lock.json` (two entries) | `cs2od-ui` |
| CSS element ids, console prefixes | `ui/src/ui/styles.js`, `flowStyles.js`, `OverlayLegend.js` (`cs2od-*`), `ui/src/index.js`, `ui/src/host/*.js` (`[CS2Od ...]`) | `cs2od-*`, `[CS2Od]` |
| Visible texts | `ui/locales/*.json` (the data folder `ModsData/CS2Od/od_exports` is named in `Export.Ready.*`; the name `Desire Lines` may appear in the `Banner.*` and options texts) | localised, see `docs/LOCALISATION.md` |

## 4. Data folders on the player's disk (changing them orphans existing data: add a migration)

| What | Where | Value now |
|---|---|---|
| Recorded days, `od_settings.json` | `src/CS2Od/Mod.cs` (`OdHost.DataRoot`) | `<persistentDataPath>/ModsData/CS2Od/od` |
| CSV / JSON exports | `src/CS2Od/Ui/OdUiSystem.cs` (`ExportDirectory`), the hint in `ui/src/ui/App.js` | `<persistentDataPath>/ModsData/CS2Od/od_exports` |
| Deploy folder in `Mods/` | decided by the toolchain from the assembly name | `Mods/CS2Od/` |
| Existing days recorded by the research build | `ModsData/CS2Bridge/od` (owner's machine; not migrated automatically) | see `docs/TODO_RELEASE.md` item 1 and the plan's open question 5 |

## 5. Repository and documents

`README.md`, `LICENSE`, `docs/*.md` (the docs use the paths and names above; the history notes in `docs/OD_MOD_RELEASE_PLAN.md`, `docs/OD_LIVE_TEST_REPORT.md` and `docs/TODO_RELEASE.md` deliberately
keep the research repository's old names), the repository folder name, and the git remote (none yet). The store listing (name, tags, thumbnail) is a phase 4 item of the release plan.

## Origin names that stay in the history on purpose

`CS2Bridge` (the research repository, its assembly and namespaces) is mentioned only in `README.md`, this file and the documents under `docs/` that record where things came from.

## A safe procedure

1. Pick `NEW`. 2. Rename `src/CS2Od` and `CS2Od.csproj`, then global-replace `CS2Od` -> `NEW` in `src`, `ui` (not `node_modules`), `tests`, `run_tests.*` and the docs, keeping the three binding group
names consistent on both sides (the replace does that). 3. Fix the display name in `OdUiSettings.cs`. 4. `cd ui && npm run build`, then
`dotnet build src/NEW -c Release -p:LocalModsPath=<scratch>`, then `python run_tests.py`. 5. Check that `NEW.dll` and `NEW.mjs` sit together in the output.
