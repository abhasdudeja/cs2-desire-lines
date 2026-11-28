# Options, defaults, first-run notice and the demo city

What the player can configure, what a new install does, what it tells the player, and why the synthetic demo city is not part of the product. Written with the game closed: the game-free parts
are tested (`tests/OdCore/SettingsTests.cs`, `tests/OdWorld`, `ui/test/notice.test.js`, `tests/test_od_settings.py`); what only the game can show is listed in section 7.

## 1. The options page (Options, Mods, Desire Lines)

Built with the game's own settings API, the way the installed mods do it (`Game.Modding.ModSetting`, `[SettingsUI...]` attributes, one widget per public property; code in `src/CS2Od/Ui/OdUiSettings.cs`).

| Group | Option | Range / default | Notes |
|---|---|---|---|
| Recorder | Record trips | on | the same switch as the panel's Recorder tab |
| Recorder | Interval (game minutes) | 5 to 720, step 5, default 20 | |
| Recorder | Time budget per tick (ms) | 0.5 to 3.0, step 0.1, default 2.0 | the recorder spreads a cycle over many ticks so no tick exceeds it |
| Recorder | Days kept | 1 to 120, default 14 | older days are deleted from disk |
| Recorded movers | Pedestrians, Cars, Taxis, Buses, Trucks (on), Trams / trains / subways, Ferries / ships / aircraft, Bicycles / service / other (off) | at least one stays on | `OdClassGroup` in `Od/OdUserSettings.cs`: every mover class is in exactly one switch |
| Overlay defaults | Arc width (%) | 25 to 400, default 100 | start value of the World tab's slider |
| Overlay defaults | Arc opacity (%) | 10 to 100, default 80 | |
| Overlay defaults | Rings at district centres | on | |
| Overlay defaults | Drape style | Lifted (default) or Projected | |
| Hotkey | Open the OD panel | Ctrl+Shift+O | the game's own rebinding UI (a `ProxyBinding`); a button resets it |
| Data | Clear all recorded data | button, with the game's confirmation dialog | deletes every recorded day of every city, keeps the settings |
| Data | Open data folder | button | explorer on `ModsData/CS2Od/od` |
| Data | Show the first-run notice again | button | |
| Data | Data folder | read-only text | the path |
| Advanced | Demo data | off | only listed when the options' advanced switch is on, see section 5 |

Changing an overlay default also applies it to the running arcs at once (the World tab's sliders are the same values). The overlays themselves are never switched on by an option: they are OFF at every start.
A class switch that would leave nothing recorded is refused (the toggle snaps back).

## 2. Defaults of a new install

| Setting | Default | Where |
|---|---|---|
| Recorder | **ON** | `OdConst.DefaultEnabled` |
| Interval | 20 game minutes | `OdConst.DefaultIntervalMin` |
| Budget | **2 ms per tick** (was 2.5) | `OdConst.DefaultBudgetMs` |
| Days kept | 14 | |
| Recorded classes | pedestrian, car, bus, taxi, truck | `OdConst.DefaultClasses` |
| Arcs and road flow | **OFF** | `OdWorldSettings.Enabled`, `OdFlowSettings.Enabled` |
| Demo city | **never** (hidden option, off) | section 5 |

This is the decision of `OD_MOD_RELEASE_PLAN.md` (recorder on, conservative cost, a notice that says so). Tests: `Defaults()` in `tests/OdCore/SettingsTests.cs`, `OptionsDefaultsChecks()` in `tests/OdWorld/Program.cs`, `tests/test_od_settings.py`.

## 3. One source of truth

```
 options page (OdUiSettings, [Exclude] on every property) --+
 panel Recorder tab (OdService.Set / SetEnabled)  ----------+--> OdSettingsHub --> od_settings.json   (ModsData/CS2Od/od/od_settings.json)
 recorder core (OdRecorderCore.LoadSettings / SaveSettings)-+
```

* **The store is `od_settings.json`** (the file the recorder already used), not the game's settings store. It now holds: `schema_version` (2), the recorder block (`enabled`, `interval_min`, `keep_days`, `budget_ms`, `classes`),
  an `overlay` block (`arc_width_pct`, `arc_opacity_pct`, `rings`, `drape`) and the flags `notice_dismissed`, `toast_shown`, `demo_data`. Written atomically (temp file, replace).
* **While a city is loaded** the options page reads and writes the running recorder's own settings object (`OdService.Instance.Core.Settings`, through `OdService.Configure`, the same call as the panel), so a change on either
  side is visible on the other at once (the panel's Recorder tab re-reads its status every 3 s). **In the main menu** (no recorder) it edits the file; the recorder picks it up when a city loads.
* **The options page never shows a second copy.** Every value property is marked `[Exclude]`, so the game's own store (`ModsSettings/CS2Od/CS2Od`, chosen by `[FileLocation]`) keeps only the hotkey binding, which the game's input system owns.
* All limits live in one place (`OdConst`, `OdUserSettings.Sanitize`): the options sliders, the panel's `od_recorder_set` and the file loader clamp to the same ranges. A bad value in a file is repaired, never fatal.
* The settings file stays in the data root even if the day files later move into per-city sub folders (`OdSettingsHub.Root`); the demo city's in-memory store has no disk and never writes it.

### Older settings files

The research builds wrote `{"enabled","interval_min","keep_days","budget_ms","classes"}` with no version key. `OdUserSettings.Parse` keeps those values as they are (a user who switched the recorder off stays off, a budget of 2.5 stays 2.5),
fills the new blocks with defaults, treats the first-run notice as already seen (that user has been running the mod) and `OdSettingsHub.Init` rewrites the file as schema 2. A file from a newer schema loads with a warning in the log;
a broken file gives the defaults and is replaced. Tests: `Migration()` and `BrokenFiles()`.

## 4. First-run notice

Shown the first time the mod runs (no settings file), in two places, until the player acts:

1. **Banner at the top of the panel** (`ui/src/ui/FirstRunBanner.js`, state in `ui/src/lib/notice.js`, bindings of group `CS2OdNotice` from `src/CS2Od/Ui/OdNoticeUiSystem.cs`). It says: the mod records trips between districts (how many, by mode and purpose) every N
   game minutes; only totals are kept, on this PC, in the data folder; nothing leaves the PC and nothing is written into the save; it costs about the budget (2 ms) per tick at most; how to turn it off (a button right there, the Recorder tab, or Options, Mods, Desire Lines).
   Buttons: Got it, Turn recording off, Open the options. N and the budget are the live values. If the recorder is already off the text says so.
2. **A one-time game notification**, through `Game.PSI.NotificationSystem.Push`, the public static API the game itself uses for the "mod loading failed" and "key binding conflict" notifications (verified in `Game.PSI/NotificationSystem.cs`,
   `Game.Modding/ModManager.cs`, `Game.Input/InputManager.cs`). Title and text are the `Notice.Title` / `Notice.Text` rows of `OdLocale.cs` (ids `OdNoticeIds.*`, English fallback from the same table); clicking it opens this mod's options page (`OptionsUISystem.OpenPage`, same call the key conflict notification uses).
   `Push` does nothing until the game's `NotificationUISystem` exists, so the push is checked with `Exist` and retried once a second (40 times); the flag `toast_shown` is saved only after it really exists. It removes itself after 90 s, when clicked, or when the notice is dismissed.

Dismissal (`Got it`, `Turn recording off`) is saved in `notice_dismissed` and never shown again; the options page's "Show the first-run notice again" resets both flags. A user with an older settings file does not get the notice.

## 5. The demo city is not part of the product

`OdUiDataSynthetic` is used by the browser preview, the tests and the screenshots only. In the game:

* `OdUiSystem.Data` returns the demo city only when the advanced option "Demo data" is on (`demo_data` in the settings file, default off, listed only when the options' advanced switch is on). The old triggers cannot turn it on any more
  (`SetDemo` can only switch it off); the old option "Always show demo data" is gone.
* When no real store exists (no city running) the real data layer answers "unavailable" and the panel shows an **empty state** (`ui/src/ui/EmptyState.js`): "No recorded data yet" with the reason, or "No trips recorded yet" with a button to the Recorder tab when the
  store exists but holds no day. The Recorder and World tabs stay usable. The in-game front end starts on source `real`; the "DEMO DATA" badge and the recorder tab's demo notice appear only for source `synthetic`, that is the preview and the hidden option.
* The in-world arcs stay off while the demo option is on (they would draw a city that is not on the map).

## 6. Game APIs used, and where each was verified

| API | Verified in |
|---|---|
| `ModSetting`, `RegisterInOptionsUI`, `RegisterKeyBindings`, `GetAction`, `ResetKeyBindings`, locale id helpers (`GetOptionLabelLocaleID` ...) | decompiled game: `Game.Modding/ModSetting.cs` |
| Widget rules (bool toggle = get+set, button = set-only `bool` or `[SettingsUIButton]`, int / float sliders need `[SettingsUISlider]`, enum dropdown, read-only string = text, `[SettingsUIAdvanced]` hides unless the advanced switch is on, confirmation message id `Options.WARNING[<id>.<Type>.<Property>]`) | `Game.UI.Menu/AutomaticSettings.cs`, `Game.Settings/SettingsUI*Attribute.cs` |
| `[SettingsUIButton] [SettingsUIConfirmation] [SettingsUISection]` on a set-only `bool`; slider units `integer`, `floatSingleFraction`; `[SettingsUIHidden]` | installed mods Anarchy, Find It, Network Tools (decompiled with ilspycmd) |
| `[Exclude]` (`Colossal.Json.ExcludeAttribute`) keeps a property out of the game's settings serialisation | `Game.Settings/Setting.cs` (`builtIn` is `[Exclude]`) and `Colossal.Core.dll` |
| `Setting.ApplyAndSave` saves by type name; the name passed to `AssetDatabase.LoadSettings` is free (mods use "FindIt", "Line Tool") | `Game.Settings/Setting.cs`, installed mods |
| `NotificationSystem.Push / Pop / Exist`, `LocalizedString.IdWithFallback`, `OptionsUISystem.OpenPage(id, null, false)` | `Game.PSI/NotificationSystem.cs`, `Game.Input/InputManager.cs`, `Game.UI.Menu/OptionsUISystem.cs` |

## 7. What is not verified without the game

Everything compiles (`dotnet build src/CS2Od -c Release -p:LocalModsPath=<scratch>`, 0 warnings, 0 errors) and the game-free logic is tested. Not run in the game:

1. The options page renders: the tab, the groups and the labels (every option, group, enum value, the binding name and the notice have their en-US and fr-FR texts in `src/CS2Od/Ui/OdLocale.cs`, a test checks it; see `LOCALISATION.md`), the sliders' ranges and steps, the enum dropdown texts, the advanced group appearing only with the advanced switch.
2. A slider move reaches the recorder (`OdService.Configure`) and the panel's Recorder tab shows it within 3 s; the reverse direction.
3. The hotkey rebinding and the reset button; the default Ctrl+Shift+O still fires after the change of the settings file location (`ModsSettings/CS2Od/CS2Od`; a hotkey saved under the old name `CS2OdUi` is not carried over).
4. The confirmation dialog of "Clear all recorded data" shows our text; the deletion with a running recorder.
5. "Open data folder" opens explorer.
6. The notification: that it appears at the first city load, its text, that a click opens the options page, that it disappears; if `NotificationUISystem` is not bound at that time the retry loop is the only safety net (the log line `first-run notification shown` tells).
7. The banner's layout in the game's UI engine (wrapping, buttons), and the empty state.
8. That `[Exclude]` really keeps the values out of the game's settings file (look at the file the game writes under `ModsSettings/CS2Od/`: it should list only the hotkey binding).
9. Whether the options page's setters may be called while the main menu is shown (they only touch the settings file then).
