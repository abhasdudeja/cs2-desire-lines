# Localisation

Release blocker 6 (`docs/TODO_RELEASE.md`). Status: **en-US complete, fr-FR complete (machine translation, untrusted: a human must review it before release)**, the mechanism is game-free tested;
what only the running game can confirm is in section 9.

Every text the player can see is a key in a catalogue; the panel (JS) and the options page (C#) both read the game's own localisation system, so the game's language setting decides, a community
translation mod can add a language, and a missing translation falls back to English per key.

## 1. How it works

```
ui/locales/en-US.json   fr-FR.json  ...        one flat { "Tab.table": "OD table", ... } file per language; the single source of the panel texts
        |  embedded in CS2Od.dll as CS2Od.lang.<locale>.json   (src/CS2Od/CS2Od.csproj)
        v
src/CS2Od/Ui/OdLocale.cs   Register(settings): for every language, ONE MemorySource = panel texts (id CS2Od.Tab[table]) + options page texts (ModSetting ids)
        |  GameManager.instance.localizationManager.AddSource(locale, source)           (Mod.OnLoad, wrapped in try/catch)
        v
the game's LocalizationManager  (active language + per-key fallback to en-US)
        |  useLocalization().translate(id, fallback)  from window["cs2/l10n"]            (the hook re-renders the panel when the language changes)
        v
ui/src/lib/i18n.js   t("Tab.table")  -> placeholders, plural forms, numbers      ui/src/ui/i18nUi.js: the hook (useGameLocalization), tRich
```

The UI module `CS2Od.mjs` carries the en-US catalogue only (as the fallback text handed to `translate`), so the panel reads correctly even if the C# registration failed. The other languages are
**not** bundled into the game build (`src/lib/i18nAll.js` is imported by the browser previews and the tests only).

## 2. Evidence: how real CS2 mods localise (checked, not guessed)

Sources: the installed mods' bundles in `...\.cache\Mods\pdx_mods\*` (readable `.mjs`), the decompiled `NetworkTools` in the lab repository (`data/modrefs/network_tools`), the lab's mirror of the community
wiki (`data/wiki_cs2/pages/0/Localize your mod.txt`), and the game's own `Colossal.Localization.dll` decompiled with `ilspycmd` (read only; the game was not started).

| Fact | Evidence |
|---|---|
| A UI module reads texts with the game's `window["cs2/l10n"]` module: `const { translate } = useLocalization(); translate(id, fallback)` | 11 installed UI modules reference `window["cs2/l10n"]` (Anarchy, LineTool, Find It, InfoLoomTwo, MoveIt, NetworkTools, NodeController, Platter, RoadBuilder, Traffic, Traffic Tool Essentials); all of them call only `useLocalization`. Anarchy: `translate("Anarchy.TOOLTIP_DESCRIPTION[IncreaseElevation]", fallbackText)`; InfoLoomTwo: `translate("InfoLoomTwo.WorkforcePanel[Waiting]", "Waiting...")`; InfoLoomTwo also uses `LocalizedNumber`, `LocalizedPercentage`, `LocalizedFraction`, `LocalizedString` |
| The ids come from C#: the mod adds a dictionary source for each language with `GameManager.instance.localizationManager.AddSource(locale, source)` | `NetworkTools` (decompiled): `EnUsConfig : IDictionarySource` for en-US, and `LoadNonEnglishLocalizations()` that loops `GetSupportedLocales()`, reads the embedded resource `<assembly>.L10n.lang.<locale>.json` and calls `AddSource(locale, new MemorySource(dict))`; the lab's vanilla template (`LocaleEN`) does the same; the wiki page says the template's `LocaleEN` is the standalone approach |
| `translate` has **no interpolation and no plural**, returns `null` for a missing id (or the optional fallback), and the hook re-renders when the language changes | wiki page "Localize your mod" (build 1.1.2f1): "translate() does not support interpolation of variables ... `LocalizedString`" and "You benefit from live refresh of the locale". So `{NAME}` substitution and plurals are done in `i18n.js` |
| The game's UI engine (Cohtml) has **no `Intl`** | same wiki page ("Cohtml's JS engine was stripped of standard Intl APIs"). So number separators and plural rules are catalogue entries (`Meta.*`), `Intl` is never needed |
| A source is only attached to a language the game knows; the active language gets **every missing key from en-US** | `Colossal.Localization.LocalizationManager`: `AddSourceInternal` does `if (m_LocaleInfos.TryGetValue(localeId, ...))`; `LoadLocale` ends with `AddMissingEntriesFromFallback(target)` (merges the fallback dictionary with `fallback: true`); user sources are kept in `m_UserSources` and re-added when the locale assets reload; `onActiveDictionaryChanged` fires on a language switch |
| The id shape the game validates is `Group.Name`, `Group.Name[hash]` (the hash may hold letters, digits and `- + / * . _ & < >` and space) and `...:index` | `Colossal.Localization.LocalizationValidation` regexes. `MemorySource` does not reject other shapes, but CSV / locale assets would, and the installed mods use the hashed shape (`Anarchy.TOOLTIP_DESCRIPTION[IncreaseElevation]`). Hence the key `Tab.table` is registered as `CS2Od.Tab[table]`, not as `CS2Od.Tab.table` (a four-segment plain id would be invalid) |
| Placeholders in the game's own dictionaries are upper case `{NAME}` | same regex (`{(?!\d)([A-Z0-9_]+)}`); we use the same convention so the entries also work with the game's `LocalizedString args={{ NAME: ... }}` |
| The options page strings are registered under ids built by `ModSetting` | `Game.Modding.ModSetting`: `GetSettingsLocaleID`, `GetOptionLabelLocaleID(prop)`, `GetOptionDescLocaleID(prop)`, `GetOptionWarningLocaleID(prop)`, `GetOptionTabLocaleID`, `GetOptionGroupLocaleID`, `GetBindingKeyLocaleID(action)`, `GetEnumValueLocaleID(value)`; the first version of the options page registered its English texts with these same calls |

Decisions that follow:

* **Not** the game's `LocalizedString` / `LocalizedNumber` components: they render a component per value, which splits one sentence into several text nodes (the panel merges adjacent texts into ONE
  node on purpose, see `ui/src/ui/jsx.js`) and `LocalizedNumber` rounds and converts units we do not have. The panel formats its numbers itself with the language's separators (see 4).
* **Not** a JS-only language detector: the language comes from what the game resolved (the catalogue entry `Meta.Locale`), so it is always the same language the C# side and other mods see.
* **Not** a dependency on I18n EveryWhere (it exists, the wiki calls it a de facto standard): our own registration works without it, and a mod like it can still add languages because the texts are
  in the game's dictionary under stable ids.

## 3. Keys

* A key is `Area.Name` or `Area.Group.Name...` made of letters, digits and `_`: `Tab.table`, `Filter.Origin.Title`, `Flow.State.waiting.Message`. The first segment is the **area**; ids that come from the
  data are lower case (`Mode.pedestrian`, `Type.res_low`, `Unit.Col.est`), words are Pascal case. (The request suggested `CS2Od.Panel.Tab.Table`; the game's id format forbids that shape, section 2.)
* `gameId(key)` = `CS2Od.<area>[<rest>]` (`ui/src/lib/i18n.js`, `OdLocale.GameId` in C#; a Python test keeps the two formulas identical).
* **Plurals**: a text with number-dependent forms has the keys `Key.one` and `Key.other` (and `zero two few many` for languages that need them), selected by `{COUNT}`:
  `t("Export.Ready", { COUNT: n })`. A plural group has no plain `Key`.
* **Meta entries** (every language file must have them): `Meta.Locale` (its own id, equals the file name), `Meta.Plural` (a rule id: `one_other`, `fr`, `other`, `ru`, `pl`; more are one line in
  `PLURAL_RULES` of `i18n.js`), `Meta.DecimalSeparator`, `Meta.GroupSeparator`, `Meta.Status` (a human note; for a machine translation it says so).
* **Options page** rows (the language files do not hold them; they depend on ids that only C# can build) are in the two tables of `src/CS2Od/Ui/OdLocale.cs` (`EnUs`, `FrFr`), keyed by the settings
  class's PROPERTY names: `Option.<Property>.Label` and `.Desc` for every public property of `OdUiSettings` (`RecorderEnabled`, `IntervalMinutes`, `BudgetMs`, `DaysKept`, `RecordPedestrians` ...
  `RecordOther`, `ArcWidthPercent`, `ArcOpacityPercent`, `ArcRings`, `ArcDrape`, `ToggleBinding`, `ResetHotkey`, `ClearAllData`, `OpenDataFolder`, `ShowNoticeAgain`, `DataFolderPath`, `DemoData`), plus
  `Option.ClearAllData.Warning` (the confirmation), `SettingsTab.Main`, `SettingsGroup.<group>` (Recorder, Classes = "Recorded movers", Overlays = "Overlay defaults", Hotkey, Data, Advanced), `Binding.CS2Od_Toggle`,
  `Enum.DrapeStyle.Lifted` / `.Projected` (the drape dropdown), `Settings.Title`, and `Notice.Title` / `Notice.Text` (the first-run notification, registered under the fixed ids `OdNoticeIds.NoticeTitleId` /
  `NoticeTextId` that `OdNoticeUiSystem` passes to `LocalizedString.IdWithFallback`, with `OdLocale.English(...)` as the fallback). `tests/test_od_settings.py` requires both tables to have the same rows,
  every settings property to have its rows, and no row to name an option that does not exist.
* The first-run banner and the empty state are panel components: their texts are the `Banner.*` and `Empty.*` entries of `ui/locales/*.json` (the notification and the banner say the same thing in two places,
  so a change of wording is made in `OdLocale.cs` (`Notice.*`) and in `Banner.*`).

## 4. API (`ui/src/lib/i18n.js`, `ui/src/ui/i18nUi.js`)

| Call | Use |
|---|---|
| `t(key, params?)` | the text; `{NAME}` replaced from `params`; a number param is formatted for the language (`1234` -> `1,234` / `1 234`); a missing param stays visible as `{NAME}`; a missing key returns the key and logs once |
| `tRich(key, params)` | like `t`, but a param may be a React element (`<b>{n}</b>`); returns a string, or an array of children with adjacent strings merged |
| `tFor("en-US")(key, params)` | a translator fixed to one language (tests; not used for the exports, whose file contents are machine data) |
| `useGameLocalization()` | call once at the top of each root component the game mounts (done in `OdRoot` and the legend card): binds the game's `translate`, re-renders on a language change |
| `fmtInt`, `fmtNum`, `fmtPct`, `fmtMs`, `fmtBytes`, `fmtDeltaPct`, `sliceRangeLabel`, `modeLabel`, `purposeLabel`, `typeLabel`, `axisTitle`, `describe` ... | the existing formatting helpers now go through the catalogue (separators, units `ms` / `KB`, `all day`, labels of ids; an id without a text is shown capitalised) |

Rules for code: never put an English phrase in JSX, in `label` / `title` / `placeholder` / `message` / `note`, or in a string that is concatenated into one; give the whole sentence a key and the changing
parts placeholders (word order differs per language). Texts built at call time (`describe`, `legendModel`, `viewStatus`, store errors) use the language of that moment; components call them in render.

## 5. Adding or changing a text

1. Add the key to `ui/locales/en-US.json` and to every other language file (the parity test fails otherwise). Keep the placeholders identical.
2. Use it: `t("Area.Name", { PARAM: value })`.
3. `cd ui && node --test` (the key-use tests, the raw-English scan, parity), `npm run build`.
4. For an options-page text add the rows to `EnUs` and `FrFr` in `OdLocale.cs` (`python run_tests.py` compares the tables).

## 6. Adding a language

1. Copy `ui/locales/en-US.json` to `ui/locales/<id>.json`, where `<id>` is the game's locale id (`de-DE`, `es-ES`, `it-IT`, `ja-JP`, `ko-KR`, `pl-PL`, `pt-BR`, `ru-RU`, `zh-HANS`, `zh-HANT` ...; the
   ids the running game knows are in its log as `Added localization source ... to <id>` and in `GameManager.instance.localizationManager.GetSupportedLocales()`).
2. Translate the values; keep every key and every `{PLACEHOLDER}`; set `Meta.Locale` (= the file name), `Meta.Plural` (rule id), `Meta.DecimalSeparator`, `Meta.GroupSeparator`, and `Meta.Status`
   (say who translated it and whether it was reviewed). Provide the plural forms the language needs (`Export.Ready.one` / `.few` / `.many` / `.other` for Russian, ...).
3. In `ui/src/lib/i18nAll.js` add the import and the entry in `SHIPPED` (the previews and tests then see it). Nothing else in JS.
4. In C#: nothing for the panel texts (the build embeds every `ui/locales/*.json`, `OdLocale.EmbeddedLocales()` registers them). For the options page add a table `XxXx` next to `FrFr` in `OdLocale.cs`
   and a line in `OptionTable()`; without it the options page of that language shows English (the game's fallback).
5. `python run_tests.py`; look at the layout with `?locale=<id>` (section 8).

## 7. fr-FR is a machine translation

`ui/locales/fr-FR.json` (entry `Meta.Status`) and the `FrFr` table of `OdLocale.cs` were written by an AI model as a proof of the mechanism and to exercise a language with a different decimal comma,
a space thousands separator (a plain space: the game's font may lack the no-break space), `0` as singular, and longer words. **No native speaker has reviewed them.** Before release a human must check every entry (the CS2 terms in particular:
"surcouche", "ligne de désir", "enregistreur", the game's own French words for "pedestrian", "subway" ...). The tests only prove that the structure is identical, not that the French is right.

## 8. Looking at it: the pseudo-locale and the screenshots

The browser preview (`docs/OD_UI.md` section 6) takes URL parameters:

| Parameter | Meaning |
|---|---|
| `?locale=fr-FR` | the shipped French catalogue |
| `?locale=pseudo` | every text of en-US wrapped, accented and lengthened by about a third: the tab `OD table` shows as `[!! ÖD táblé ··· !!]`; numbers, zone names and placeholders are untouched. A label that wraps or is clipped in pseudo will do so in German or Russian |
| `?view=table\|spider\|radar\|compare\|recorder\|world` | the tab to open |
| `?fresh=1`, `?scale=2`, `?latency=300` | forget saved filters, 4K proportions, slow answers |

The road-flow section's own page takes `?locale=` too (`preview/flow.html?state=showing&locale=pseudo`).

Screenshots with headless Edge (what the lab's session notes did; PowerShell shown, the same flags work from any shell):

```
cd ui
npm run build:preview
dotnet run --project tools/OdUiHost -c Release -- --serve 5178        # leave it running (it serves ui/ and answers the panel's reads from the demo city)

$edge = "C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe"
& $edge --headless=new --disable-gpu --hide-scrollbars --window-size=1920,1080 --virtual-time-budget=6000 `
  --screenshot="$PWD\table_fr.png" "http://127.0.0.1:5178/preview/index.html?fresh=1&view=table&locale=fr-FR"
& $edge ... --screenshot="$PWD\table_pseudo.png" "http://127.0.0.1:5178/preview/index.html?fresh=1&view=table&locale=pseudo"
```

In a POSIX shell give `--screenshot` a path with forward slashes (`C:/...`); a backslash before `$` is eaten. Stop the server when done. A first pass (table, compare and World in fr-FR, the table in pseudo, 1080p) showed no clipping in French;
in pseudo the tab row wraps onto two lines and the Destination caption wraps, which is the intended overflow signal.

## 9. What stays English on purpose, and what only the game can verify

Stays English (data, not UI text):

* CSV column names and the JSON export keys (`origin`, `share_pct`, `mode_car` ...): machine identifiers. The JSON export's `filter` description follows the UI language.
* Zone names, line names (from the recorder / the game), the `outside` zone, `(others)`.
* C# diagnostics shown verbatim: the recorder's `idle_reason` and `last_error`, the road-flow `filter_text` and the `message` of the `faulted` state (it carries the fault reason), the world arcs'
  status `message` (the headline of every arcs state is localised; the detail line is the C# text), and `error` strings that come from the C# side in a reply.
  The road-flow headline of the other states IS rebuilt in the UI language from the status fields (`Flow.State.*`).
* 24-hour slice labels (`06-08`): the game's 12 / 24 hour setting (`useLocalization().unitSettings`) is not applied.

Needs the running game (not verifiable here; tracked in `docs/TODO_RELEASE.md`):

1. That `Colossal.Localization` accepts the `CS2Od.Area[name]` ids from `MemorySource` and the panel's `translate` finds them (look for `CS2Od localisation: en-US registered, N texts` in `Logs/CS2Od.log` and
   the localisation log lines `Added localization source`).
2. The **language switch**: change Options, Interface, Language to Français with the panel open: the panel text, the number separators and the plural forms change without a restart, and the options page
   shows the French option names. Also the other direction (back to English) and a language with no file (German): English everywhere, no `[CS2Od] missing text key` console warnings.
3. That `useLocalization().translate(id, fallback)` returns the **fallback** when the id is absent (the wiki says so; the mods rely on it) and that `Meta.Plural` / `Meta.GroupSeparator` resolve to the
   active language's values (they decide plural forms and separators).
4. Whether the game's font renders the accented letters of French (the English symbols `↑ ⇅ ▼ ▲ ✓ ✕ → ·` turned out to be empty boxes in the game and were replaced by drawn shapes and ASCII, see COHTML_NOTES.md; a test now keeps symbols out of the texts) and the width of French text at 1080p and 4K in the real panel.
5. The options page: tab, group and option names in both languages, the key binding's name in Options, Controls (`GetBindingKeyLocaleID`), and that an unknown row (an option the class does not have yet)
   is harmless.
6. Translations by other localisation mods (I18n EveryWhere style) picking up the `CS2Od.*[...]` ids.

## 10. Tests

| Test | Where |
|---|---|
| every key written in the source exists; every key is used; computed keys of the fixed vocabularies exist | `ui/test/i18n.test.js` |
| no JSX text / `label` `title` ... prop / library label is a raw English literal; no English phrase in a component's string literal (the scanner is tested on a snippet) | `ui/test/i18n.test.js`, `ui/test/helpers/literals.js` |
| every language file has exactly the keys and placeholders of en-US, valid keys, `Meta.*`, really differs from English (less than 12 % identical) | `ui/test/i18n.test.js` |
| the C# options tables have the same rows and placeholders; both formulas of the game id agree; every option of the settings class has its texts; the csproj embeds the files | `ui/test/i18n.test.js`, `tests/test_od_ui.py` (`OdUiLocalisation`) |
| plural rules, number separators, French vocabulary, the game's `translate` stand-in (fallbacks, a throwing hook), the pseudo-locale | `ui/test/i18n.test.js` |
| every view and the flow section rendered in pseudo and French: no visible text outside the catalogue; the legend card; the road-flow state messages | `ui/test/i18n_render.test.js` |
