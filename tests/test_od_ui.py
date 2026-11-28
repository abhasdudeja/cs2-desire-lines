"""Tests of the in-game OD panel (ui/, src/CS2Od/Ui, docs/OD_UI.md): the JS unit tests (node --test), the module bundle, the game-free C# host self test over the
synthetic city, and static checks of the mod-side wiring. The runtime tests skip when node / dotnet / the npm install are missing."""
from __future__ import annotations

import re
import shutil
import subprocess
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
UI = ROOT / "ui"
ODUI = ROOT / "src" / "CS2Od" / "Ui"


class OdUiNode(unittest.TestCase):
    @unittest.skipUnless(shutil.which("node") and (UI / "node_modules" / "esbuild").exists(), "node or `npm install` in ui/ is missing")
    def test_js_unit_tests_pass(self):
        tests = sorted(str(p) for p in (UI / "test").glob("*.test.js"))
        self.assertTrue(tests)
        r = subprocess.run(["node", "--test", *tests], cwd=UI, capture_output=True, text=True, timeout=300)
        self.assertEqual(r.returncode, 0, r.stdout[-3000:] + r.stderr[-1500:])

    @unittest.skipUnless(shutil.which("node") and (UI / "node_modules" / "esbuild").exists(), "node or `npm install` in ui/ is missing")
    def test_bundle_builds_with_the_module_banner(self):
        r = subprocess.run(["node", "build.mjs"], cwd=UI, capture_output=True, text=True, timeout=120)
        self.assertEqual(r.returncode, 0, r.stdout + r.stderr)
        text = (UI / "dist" / "CS2Od.mjs").read_text(encoding="utf-8")
        self.assertIn("Cities: Skylines II UI Module", text)
        self.assertRegex(text, r"\* Id: CS2Od\b")
        self.assertRegex(text, r"export\s*\{[^}]*default[^}]*hasCSS|export\s*\{[^}]*hasCSS[^}]*default")
        self.assertIn('moduleRegistry.append("GameTopLeft"', text)


class OdUiHost(unittest.TestCase):
    @unittest.skipUnless(shutil.which("dotnet"), "dotnet is missing")
    def test_game_free_host_self_test(self):
        r = subprocess.run(["dotnet", "run", "--project", str(UI / "tools" / "OdUiHost"), "--", "--selftest"], cwd=ROOT, capture_output=True, text=True, timeout=600)
        self.assertEqual(r.returncode, 0, r.stdout[-3000:] + r.stderr[-1500:])
        self.assertIn("ODUI OK", r.stdout)


class OdUiWiring(unittest.TestCase):
    def test_registration_and_files(self):
        mod = (ROOT / "src" / "CS2Od" / "Mod.cs").read_text(encoding="utf-8")
        self.assertIn("Ui.OdUiRegistration.Register(this, updateSystem);", mod)
        proj = (ROOT / "src" / "CS2Od" / "CS2Od.csproj").read_text(encoding="utf-8")
        self.assertIn("CS2Od.mjs", proj)
        for name in ("IOdUiData.cs", "OdUiSystem.cs", "OdUiDataReal.cs", "OdUiDataSynthetic.cs", "OdUiQuery.cs", "OdUiExport.cs", "OdUiSettings.cs", "OdUiRegistration.cs"):
            self.assertTrue((ODUI / name).exists(), name)

    def test_the_panel_never_opens_a_port_or_calls_the_game_write_apis(self):
        for p in list(ODUI.glob("*.cs")) + list((UI / "src").rglob("*.js")):
            text = p.read_text(encoding="utf-8")
            self.assertNotIn("27750", text, p.name)
            self.assertNotRegex(text, r"EntityManager|EntityCommandBuffer", p.name)

    def test_bindings_match_between_c_sharp_and_js(self):
        cs = (ODUI / "OdUiSystem.cs").read_text(encoding="utf-8")
        host = (UI / "src" / "host" / "gameHost.js").read_text(encoding="utf-8")
        group = re.search(r'Group = "([A-Za-z0-9]+)"', cs).group(1)
        self.assertIn(f'GROUP = "{group}"', host)
        values = re.findall(r'new ValueBinding<[a-z]+>\(Group, "(\w+)"', cs) + re.findall(r'Str\("(\w+)"\)', cs)
        for v in values:
            self.assertIn(f'bind("{v}"', host, f"value binding {v} is not bound by the JS host")
        for t in re.findall(r'new TriggerBinding(?:<[^>]*>)?\(Group, "(\w+)"', cs):
            if t == "Toggle":
                continue  # the hotkey path only
            self.assertIn(f'"{t}"', host, f"trigger {t} is never called by the JS host")


if __name__ == "__main__":
    unittest.main()
