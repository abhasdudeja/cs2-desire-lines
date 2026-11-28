"""The in-world OD arcs (src/CS2Od/World/, docs/OD_WORLD.md): the game-free geometry core, scene parser, controller and failure guard COMPILED AND RUN (tests/OdWorld), plus
static checks of the source layout and of the wiring the game needs (registration, the overlay API calls, the safety guard).

  1. Layout: the four game-free files use no Game / Unity / Colossal type; the two systems (partial classes for the source generator) are the only game-side files.
  2. API surface: the overlay calls used by the adapter are the ones verified in the decompiled game (Game.Rendering.OverlayRenderSystem) and the rendering path is read-only, wrapped in
     try / catch with the failure guard, and does nothing while the switch is off.
  3. tests/OdWorld: "ODWORLD OK <n>".
"""
from __future__ import annotations

import re
import shutil
import subprocess
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
WORLD = ROOT / "src" / "CS2Od" / "World"
PROJECT = ROOT / "tests" / "OdWorld" / "OdWorld.csproj"
UI = ROOT / "ui" / "src"

GAME_FREE = ("OdWorldTypes.cs", "OdWorldScene.cs", "OdWorldGeometry.cs", "OdWorldController.cs")
FORBIDDEN = tuple(re.compile(p) for p in (r"\busing Game\b", r"\bGame\.", r"\busing Unity", r"\bUnity\.", r"\busing Colossal", r"\bColossal\.", r"\bUnityEngine\b", r"\bMod\.log\b", r"\bBridge[A-Za-z]*\b"))
WRITE_APIS = tuple(re.compile(p) for p in (r"SetComponentData", r"AddComponent", r"RemoveComponent", r"CreateEntity\s*\(", r"DestroyEntity", r"SetBuffer", r"AddBuffer(?!Writer)", r"CommandBuffer",
                                           r"Instantiate\s*\(", r"EntityManager\.SetName", r"SetComponentEnabled", r"HttpClient", r"WebRequest", r"27750"))


def strip_comments(text: str) -> str:
    text = re.sub(r"/\*.*?\*/", "", text, flags=re.S)
    return re.sub(r"//[^\n]*", "", text)


def src(name: str) -> str:
    return strip_comments((WORLD / name).read_text(encoding="utf-8"))


class WorldLayout(unittest.TestCase):
    def test_files_exist(self):
        for n in GAME_FREE + ("OdWorldArcSystem.cs", "OdWorldUiSystem.cs", "OdWorldRegistration.cs"):
            self.assertTrue((WORLD / n).exists(), n)

    def test_the_core_is_game_free(self):
        for n in GAME_FREE:
            text = src(n)
            for bad in FORBIDDEN:
                self.assertIsNone(bad.search(text), f"{n} must stay game-free but matches {bad.pattern}")
            self.assertRegex(text, r"namespace CS2Od\.World\b")

    def test_the_systems_are_partial_classes(self):
        # the Unity.Entities source generator needs `partial` (a non-partial system fails to compile with CS0101)
        self.assertRegex(src("OdWorldArcSystem.cs"), r"public sealed partial class OdWorldArcSystem : GameSystemBase")
        self.assertRegex(src("OdWorldUiSystem.cs"), r"public sealed partial class OdWorldUiSystem : UISystemBase")

    def test_the_hard_cap_is_150(self):
        self.assertIn("HardCapCurves = 150", src("OdWorldTypes.cs"))
        self.assertIn("Math.Min(OdWorldLimits.HardCapCurves, s.MaxCurves)", src("OdWorldGeometry.cs"))

    def test_mod_cs_registers_the_world_arcs(self):
        text = (ROOT / "src" / "CS2Od" / "Mod.cs").read_text(encoding="utf-8")
        self.assertIn("World.OdWorldRegistration.Register(this, updateSystem);", text)

    def test_registration_orders_the_draw_system_before_the_overlay_system(self):
        text = src("OdWorldRegistration.cs")
        self.assertIn("UpdateBefore<OdWorldArcSystem, Game.Rendering.OverlayRenderSystem>(SystemUpdatePhase.Rendering)", text)
        self.assertIn("UpdateAt<OdWorldUiSystem>(SystemUpdatePhase.UIUpdate)", text)
        self.assertGreaterEqual(text.count("catch"), 3, "every registration step is wrapped")

    def test_front_end_hooks_exist(self):
        for rel, needles in (("ui/App.js", ("WORLD_TAB", "WorldView")), ("lib/filters.js", ('"world"',)),
                             ("index.js", ("createWorldStore",)), ("preview.js", ("createWorldPreviewHost",))):
            text = (UI / rel).read_text(encoding="utf-8")
            for n in needles:
                self.assertIn(n, text, rel)
        self.assertTrue((UI / "ui" / "WorldView.js").exists())
        view = (UI / "ui" / "WorldView.js").read_text(encoding="utf-8")
        self.assertIn("export const worldSections = [ArcsSection];", view)
        self.assertIn("export function ArcsSection", view)


class WorldApi(unittest.TestCase):
    def test_overlay_calls_match_the_verified_signatures(self):
        text = src("OdWorldArcSystem.cs")
        # Game.Rendering.OverlayRenderSystem (decompiled): GetBuffer(out JobHandle); Buffer.DrawCurve(Color, Bezier4x3, float, float2),
        # DrawCurve(Color, Color, float, StyleFlags, Bezier4x3, float, float2), DrawLine(Color, Line3.Segment, float, bool), DrawCircle(Color, Color, float, StyleFlags, float2, float3, float)
        self.assertIn("_overlay.GetBuffer(out JobHandle dependencies)", text)   # the curves are replayed by a Burst job scheduled behind the overlay writers
        self.assertIn("_overlay.AddBufferWriter(_last)", text)
        self.assertIn("Buffer.DrawCurve(c0, c0, 0f, OverlayRenderSystem.StyleFlags.Projected, r.Bz, r.Width, r.Round)", text)
        self.assertIn("Buffer.DrawCurve(c0, r.Bz, r.Width, r.Round)", text)
        self.assertIn("Buffer.DrawLine(c0, new Line3.Segment(r.A, r.B), r.Width)", text)
        self.assertIn("Buffer.DrawCircle(c0, c1, r.Width,", text)
        self.assertIn("new Bezier4x3(F(curve.A), F(curve.B), F(curve.C), F(curve.D))", text)
        self.assertIn("Game.Simulation.TerrainUtils.SampleHeight(ref _terrainData", text)
        self.assertIn("_terrain.GetHeightData(false)", text)

    def test_the_draw_system_is_off_by_default_read_only_and_guarded(self):
        text = src("OdWorldArcSystem.cs")
        self.assertIn("if (!ctl.Settings.Enabled || _overlay == null)", text)
        self.assertIn("catch (Exception ex)", text)
        self.assertIn("ctl.Guard.Failure(", text)
        self.assertIn("ctl.Disable(", text)
        self.assertIn("ctl.Guard.Success()", text)
        for n in ("OdWorldArcSystem.cs", "OdWorldUiSystem.cs", "OdWorldController.cs"):
            for bad in WRITE_APIS:
                self.assertIsNone(bad.search(src(n)), f"{n} must not write game state or call the bridge port: {bad.pattern}")
        # the switch defaults to off
        self.assertRegex(src("OdWorldTypes.cs"), r"public bool Enabled;\s")

    def test_the_arcs_never_read_the_demo_city(self):
        self.assertIn("OdUiSystem.DemoForced", src("OdWorldArcSystem.cs"))
        self.assertIn("data.Source != \"real\"", src("OdWorldController.cs"))

    def test_ui_system_group_and_names(self):
        text = src("OdWorldUiSystem.cs")
        self.assertIn('Group = "CS2OdWorld"', text)
        for n in ("SetEnabled", "SetMode", "SetWidthPct", "SetOpacityPct", "SetMarkers", "SetDrape", "SetQueries", "ResetGuard"):
            self.assertIn(f'"{n}"', text)


@unittest.skipUnless(shutil.which("dotnet"), "no dotnet SDK on PATH")
class WorldDotnet(unittest.TestCase):
    def test_the_game_free_core_passes_its_self_test(self):
        r = subprocess.run(["dotnet", "run", "-c", "Release", "--project", str(PROJECT)], capture_output=True, text=True, timeout=900, cwd=str(ROOT))
        self.assertEqual(r.returncode, 0, (r.stdout + r.stderr)[-4000:])
        self.assertRegex(r.stdout, r"ODWORLD OK \d+")


if __name__ == "__main__":
    unittest.main()
