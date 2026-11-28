"""Static checks of the options page, the defaults, the first-run notice and the hidden demo city (docs/OPTIONS.md). The behaviour itself is tested in tests/OdCore/SettingsTests.cs
(run by tests/test_od_core.py through `dotnet run`) and ui/test/notice.test.js; these tests pin the wiring that only the game can run: every options property has its texts, nothing
in the options page is saved twice, the notice's bindings match between C# and JS, the demo city has exactly one door."""
from __future__ import annotations

import re
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
SRC = ROOT / "src" / "CS2Od"
UI = ROOT / "ui"


def read(p: Path) -> str:
    return p.read_text(encoding="utf-8")


class OptionsPage(unittest.TestCase):
    def setUp(self):
        self.text = read(SRC / "Ui" / "OdUiSettings.cs")

    def properties(self):
        """(name, attributes text) of every public instance property of the OdUiSettings class."""
        body = self.text[self.text.index("public sealed class OdUiSettings"): self.text.index("public static class OdNoticeIds")]
        out = []
        for m in re.finditer(r"((?:\s*\[[^\]]*\]\s*)*)\s*public (?:bool|int|float|string|OdDrapeStyle|ProxyBinding) (\w+)\s*(?:\{|=>)", body):
            out.append((m.group(2), m.group(1)))
        return out

    def tables(self):
        """{ "EnUs": {key: text}, "FrFr": {...} } of src/CS2Od/Ui/OdLocale.cs (the one place of the options page texts, docs/LOCALISATION.md)."""
        loc = read(SRC / "Ui" / "OdLocale.cs")
        out = {}
        for name in ("EnUs", "FrFr"):
            body = re.search(r"static readonly string\[,\] " + name + r" = new string\[,\]\s*\{([\s\S]*?)\n\s*\};", loc).group(1)
            out[name] = {m.group(1): m.group(2) for m in re.finditer(r'\{\s*"([A-Za-z0-9_.]+)"\s*,\s*"((?:[^"\\]|\\.)*)"\s*\}', body)}
        return out

    def test_every_option_has_a_label_and_a_description_in_both_languages(self):
        props = self.properties()
        self.assertGreaterEqual(len(props), 20, props)
        tables = self.tables()
        self.assertEqual(sorted(tables["EnUs"]), sorted(tables["FrFr"]), "the two option tables must have the same rows")
        for lang, rows in tables.items():
            for name, _attrs in props:
                self.assertIn(f"Option.{name}.Label", rows, f"{lang}: option {name} has no label in OdLocale.cs")
                self.assertIn(f"Option.{name}.Desc", rows, f"{lang}: option {name} has no description in OdLocale.cs")

    def test_no_row_of_the_option_tables_names_an_option_that_does_not_exist(self):
        names = {n for n, _ in self.properties()}
        for lang, rows in self.tables().items():
            for key in rows:
                m = re.match(r"Option\.(\w+)\.(Label|Desc|Warning)$", key)
                if m:
                    self.assertIn(m.group(1), names, f"{lang}: row {key} is for an option OdUiSettings does not have")

    def test_groups_tab_binding_enum_and_notice_have_texts(self):
        consts = dict(re.findall(r'public const string (k\w+) = "(\w+)"', self.text))
        for lang, rows in self.tables().items():
            self.assertIn("Settings.Title", rows)
            self.assertIn("SettingsTab." + consts["kSection"], rows, lang)
            for k, v in consts.items():
                if k.endswith("Group"):
                    self.assertIn("SettingsGroup." + v, rows, f"{lang}: group {v}")
            self.assertIn("Binding." + consts["kToggleAction"], rows, lang)
            for value in re.search(r"enum OdDrapeStyle\s*\{([^}]*)\}", self.text).group(1).replace(",", " ").split():
                self.assertIn("Enum.DrapeStyle." + value, rows, f"{lang}: enum value {value}")
            for key in ("Notice.Title", "Notice.Text", "Option.ClearAllData.Warning"):
                self.assertIn(key, rows, lang)

    def test_the_notice_ids_resolve_to_registered_texts(self):
        ids = dict(re.findall(r'public const string (Notice\w+Id) = "([^"]+)"', self.text))
        self.assertEqual(sorted(ids), ["NoticeTextId", "NoticeTitleId"])
        loc = read(SRC / "Ui" / "OdLocale.cs")
        self.assertIn("OdNoticeIds.NoticeTitleId", loc)   # OptionId maps Notice.Title / Notice.Text to the ids, Register puts them in every language's source
        self.assertIn("OdNoticeIds.NoticeTextId", loc)
        cs = read(SRC / "Ui" / "OdNoticeUiSystem.cs")
        self.assertIn("IdWithFallback(OdNoticeIds.NoticeTitleId", cs)
        self.assertIn("IdWithFallback(OdNoticeIds.NoticeTextId", cs)
        self.assertNotIn("OdUiLocaleEn", cs)

    def test_values_are_saved_once_in_od_settings_json_not_in_the_games_settings_store(self):
        for name, attrs in self.properties():
            if name in ("ToggleBinding", "ResetHotkey", "ClearAllData", "OpenDataFolder", "ShowNoticeAgain"):
                continue  # the binding is the game's to save; the others are set-only buttons
            self.assertIn("[Exclude]", attrs, f"{name} would also be saved in the game's own settings store (a second, stale copy)")
        # ... and each of them goes through the one funnel
        self.assertIn("OdSettingsHub.UpdateRecorder", self.text)
        self.assertIn("OdSettingsHub.UpdateOverlay", self.text)

    def test_the_options_the_task_asks_for_exist(self):
        names = {n for n, _ in self.properties()}
        for want in ("RecorderEnabled", "IntervalMinutes", "BudgetMs", "DaysKept", "ArcWidthPercent", "ArcOpacityPercent", "ArcRings", "ArcDrape",
                     "ToggleBinding", "ClearAllData", "OpenDataFolder", "DemoData"):
            self.assertIn(want, names)
        self.assertRegex(self.text, r"RecordPedestrians[\s\S]*RecordCars[\s\S]*RecordBuses[\s\S]*RecordTrucks")
        # ranges: interval 5..720, budget 0.5..3 ms
        self.assertIn("min = OdConst.MinIntervalMin, max = OdConst.MaxIntervalMin", self.text)
        self.assertIn("min = (float)OdConst.MinBudgetMs, max = (float)OdConst.MaxBudgetMs", self.text)
        const = read(SRC / "Od" / "OdModel.cs")
        self.assertRegex(const, r"MinIntervalMin = 5;")
        self.assertRegex(const, r"MaxIntervalMin = 720;")
        self.assertRegex(const, r"MinBudgetMs = 0\.5;")
        self.assertRegex(const, r"MaxBudgetMs = 3\.0;")

    def test_hotkey_is_a_rebindable_proxy_binding_with_the_documented_default(self):
        self.assertRegex(self.text, r"\[SettingsUIKeyboardBinding\(BindingKeyboard\.O, kToggleAction, shift: true, ctrl: true\)\]\s*\[SettingsUISection\(kSection, kKeyGroup\)\]\s*public ProxyBinding ToggleBinding")
        self.assertIn('[SettingsUIKeyboardAction(kToggleAction, ActionType.Button, "DefaultTool", "Tool")]', self.text)
        reg = read(SRC / "Ui" / "OdUiRegistration.cs")
        self.assertIn("RegisterKeyBindings()", reg)
        self.assertIn("GetAction(OdUiSettings.kToggleAction)", reg)

    def test_clear_all_data_asks_for_confirmation_and_the_message_is_defined(self):
        self.assertRegex(self.text, r"\[SettingsUIButton\]\s*\[SettingsUIConfirmation\]\s*\[SettingsUISection\(kSection, kDataGroup\)\]\s*public bool ClearAllData")
        self.assertIn("Option.ClearAllData.Warning", read(SRC / "Ui" / "OdLocale.cs"))

    def test_the_demo_switch_is_advanced_and_defaults_off(self):
        self.assertRegex(self.text, r"\[SettingsUIAdvanced\]\s*\[SettingsUISection\(kSection, kAdvancedGroup\)\]\s*public bool DemoData")
        u = read(SRC / "Od" / "OdUserSettings.cs")
        self.assertRegex(u, r"public bool DemoData;")


class Defaults(unittest.TestCase):
    def test_new_install_defaults(self):
        const = read(SRC / "Od" / "OdModel.cs")
        self.assertIn("public const bool DefaultEnabled = true;", const)
        self.assertIn("public const int DefaultIntervalMin = 20;", const)
        self.assertIn("public const double DefaultBudgetMs = 2.0;", const)
        self.assertIn("public bool Enabled = OdConst.DefaultEnabled;", const)
        # overlays are off at every start
        self.assertRegex(read(SRC / "World" / "OdWorldTypes.cs"), r"public bool Enabled;\s*//[^\n]*default OFF")
        self.assertRegex(read(SRC / "Flow" / "OdFlowSettings.cs"), r"public bool Enabled;")

    def test_one_settings_file(self):
        self.assertIn('FileName = "od_settings.json"', read(SRC / "Od" / "OdUserSettings.cs"))
        mod = read(SRC / "Mod.cs")
        self.assertIn("OdSettingsHub.Init(OdHost.DataRoot)", mod)
        self.assertLess(mod.index("OdSettingsHub.Init"), mod.index("Ui.OdUiRegistration.Register"), "the settings are read before the options page is registered")

    def test_the_new_game_free_file_is_compiled_by_every_test_project(self):
        for proj in ("tests/OdCore/OdCore.csproj", "tests/OdWorld/OdWorld.csproj", "tests/OdFlow/OdFlow.csproj", "ui/tools/OdUiHost/OdUiHost.csproj"):
            self.assertIn("OdUserSettings.cs", read(ROOT / proj), proj)


class FirstRunNotice(unittest.TestCase):
    def test_bindings_match_between_c_sharp_and_js(self):
        cs = read(SRC / "Ui" / "OdNoticeUiSystem.cs")
        lib = read(UI / "src" / "lib" / "notice.js")
        host = read(UI / "src" / "host" / "noticeHost.js")
        group = re.search(r'Group = "([A-Za-z0-9]+)"', cs).group(1)
        self.assertIn(f'NOTICE_GROUP = "{group}"', lib)
        for v in re.findall(r'new ValueBinding<[a-z]+>\(Group, "(\w+)"', cs):
            self.assertIn(f'bindValue(NOTICE_GROUP, "{v}"', host)
        for t in re.findall(r'new TriggerBinding(?:<[^>]*>)?\(Group, "(\w+)"', cs):
            self.assertIn(f'"{t}"', host)

    def test_registered_and_uses_the_games_notification_api(self):
        self.assertIn("updateSystem.UpdateAt<OdNoticeUiSystem>(SystemUpdatePhase.UIUpdate)", read(SRC / "Ui" / "OdUiRegistration.cs"))
        cs = read(SRC / "Ui" / "OdNoticeUiSystem.cs")
        self.assertIn("NotificationSystem.Push(", cs)
        self.assertIn("NotificationSystem.Exist(", cs)
        self.assertIn("OdSettingsHub.DismissNotice()", cs)
        self.assertIn("MarkToastShown()", cs)

    def test_the_banner_is_mounted_in_the_panel_and_the_game_host(self):
        self.assertIn("<FirstRunBanner", read(UI / "src" / "ui" / "App.js"))
        self.assertIn("createNoticeGameHost(api)", read(UI / "src" / "index.js"))

    def test_the_notice_text_states_what_the_task_requires(self):
        banner = read(UI / "locales" / "en-US.json")   # the banner's texts are the Banner.* entries of the catalogue
        for phrase in ("Nothing leaves your computer", "nothing is written into your save", "ms per simulation tick", "To turn it off"):
            self.assertIn(phrase, banner)
        self.assertNotIn("Welcome to", read(UI / "src" / "ui" / "FirstRunBanner.js"))   # ... and no English is left in the component
        toast = read(SRC / "Ui" / "OdLocale.cs")
        self.assertIn("nothing is written into your save", toast)
        self.assertIn("about 2 ms per tick", toast)


class DemoCityIsHidden(unittest.TestCase):
    def test_only_one_door_to_the_synthetic_data_and_it_needs_the_advanced_option(self):
        users = []
        for p in (SRC).rglob("*.cs"):
            if p.name == "OdUiDataSynthetic.cs":
                continue
            if "new OdUiDataSynthetic()" in read(p):
                users.append(p.name)
        self.assertEqual(users, ["OdUiSystem.cs"], users)
        system = read(SRC / "Ui" / "OdUiSystem.cs")
        data = system[system.index("public IOdUiData Data"): system.index("protected override void OnCreate")]
        self.assertRegex(data, r"if \(OdSettingsHub\.DemoData\)\s*return _synthetic")
        self.assertNotIn("OdUiDataReal.Available", data, "the demo city must not stand in for a missing store")
        self.assertNotIn("ForceDemoData", system)
        self.assertNotIn("s_Demo", system)

    def test_the_game_front_end_does_not_offer_the_demo_city(self):
        rec = read(UI / "src" / "ui" / "RecorderView.js")
        self.assertNotIn("Show demo data", rec)
        self.assertIn('"real"', read(UI / "src" / "host" / "gameHost.js"))


if __name__ == "__main__":
    unittest.main()
