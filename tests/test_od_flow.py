"""The in-world road-flow overlay (src/CS2Od/Flow/, docs/OD_FLOW.md): static checks of the wiring and the safety rules, the game-free C# core COMPILED AND RUN, and parity of
the C# trip-filter adapter and rolling tracker with the Python model (tests/parity/od_flow_model.py) on generated scenarios.

  1. Wiring and safety (no dotnet needed): the hook is a null check, default OFF, no write APIs, no port, no per-frame allocation in the draw path,
     the game-free files really are game-free.
  2. tests/OdFlow: key packing, ramp, settings, tracker (dedupe, window, decay, caps, abort, slices, lateral), legend, and the adapter against the STORE's own cell filter -> "FLOW OK n".
  3. Parity: the same trips x filters x slices and the same scripted cycles run through C# and through od_flow_model.py give the same answers.
"""
from __future__ import annotations

import json
import random
import re
import shutil
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
SRC = ROOT / "src" / "CS2Od"
FLOW = SRC / "Flow"
PROJECT = ROOT / "tests" / "OdFlow" / "OdFlow.csproj"
sys.path.insert(0, str(ROOT / "tests" / "parity"))

import od_flow_model as fm  # noqa: E402

GAME_FREE = ("OdFlowKey.cs", "OdFlowSettings.cs", "OdFlowRamp.cs", "OdFlowTripFilter.cs", "OdFlowTracker.cs", "OdFlowLegend.cs")
GAME_FORBIDDEN = tuple(re.compile(p) for p in (r"\busing Game\b", r"\bGame\.", r"\busing Unity", r"\bUnity\.", r"\busing Colossal", r"\bUnityEngine\b", r"\bEntity\b", r"\bMod\.log\b"))
WRITE_APIS = tuple(re.compile(p) for p in (r"SetComponentData", r"AddComponent", r"RemoveComponent", r"CreateEntity\s*\(", r"DestroyEntity", r"\bSetBuffer\b", r"\bAddBuffer\b", r"CommandBuffer",
                                           r"Instantiate\s*\(", r"SetSharedComponent(?!Filter)", r"SetComponentEnabled", r"DeleteSaveGame", r"\.Update\(\s*ref"))


def strip_comments(text: str) -> str:
    text = re.sub(r"/\*.*?\*/", "", text, flags=re.S)
    return re.sub(r"//[^\n]*", "", text)


class Wiring(unittest.TestCase):
    def test_the_files_exist(self):
        for n in GAME_FREE + ("OdFlowCollector.cs", "OdFlowRenderSystem.cs", "OdFlowUiSystem.cs", "OdFlowHost.cs", "OdFlowRegistration.cs"):
            self.assertTrue((FLOW / n).exists(), n)
        self.assertTrue((SRC / "Od" / "OdRecorderSystem.FlowHook.cs").exists())
        self.assertTrue((ROOT / "docs" / "OD_FLOW.md").exists())

    def test_mod_cs_registers_the_overlay(self):
        mod = (SRC / "Mod.cs").read_text(encoding="utf-8")
        self.assertIn("Flow.OdFlowRegistration.Register(updateSystem);", mod)

    def test_the_recorder_hook_is_a_null_check(self):
        dec = (SRC / "Od" / "OdRecorderSystem.Decode.cs").read_text(encoding="utf-8")
        self.assertIn("if (PathObserver != null && !pending)", dec)
        self.assertIn("ObserverOffer(in trip, cls, e, path);", dec)
        hook = strip_comments((SRC / "Od" / "OdRecorderSystem.FlowHook.cs").read_text(encoding="utf-8"))
        self.assertIn("public static IOdPathObserver PathObserver;", hook)
        self.assertIn("ObserverFaultLimit = 8", hook)
        self.assertIn("PathObserver = null;", hook)                                # uninstalled after repeated faults
        self.assertNotIn("PathObserver = new", hook)                               # the recorder never installs one by itself: default OFF

    def test_off_by_default(self):
        s = strip_comments((FLOW / "OdFlowSettings.cs").read_text(encoding="utf-8"))
        self.assertRegex(s, r"public bool Enabled;")                               # no initialiser: false
        host = strip_comments((FLOW / "OdFlowHost.cs").read_text(encoding="utf-8"))
        self.assertNotRegex(host, r"PathObserver\s*=\s*Collector[^;]*;\s*\n[^\n]*static OdFlowHost")      # nothing is installed by the static constructor
        self.assertNotIn("PathObserver", strip_comments((FLOW / "OdFlowRegistration.cs").read_text(encoding="utf-8")))

    def test_game_free_files_are_game_free(self):
        for n in GAME_FREE:
            text = strip_comments((FLOW / n).read_text(encoding="utf-8"))
            for bad in GAME_FORBIDDEN:
                self.assertIsNone(bad.search(text), f"{n} must stay game-free but matches {bad.pattern}")

    def test_read_only_and_no_port(self):
        for p in list(FLOW.glob("*.cs")) + [SRC / "Od" / "OdRecorderSystem.FlowHook.cs"]:
            text = strip_comments(p.read_text(encoding="utf-8"))
            self.assertNotIn("27750", text, p.name)
            self.assertNotRegex(text, r"HttpListener|PendingRequest", p.name)
            for bad in WRITE_APIS:
                self.assertIsNone(bad.search(text), f"{p.name} writes through {bad.pattern}")
        # the collector reads components through ComponentLookup / BufferLookup only
        col = strip_comments((FLOW / "OdFlowCollector.cs").read_text(encoding="utf-8"))
        self.assertNotRegex(col, r"EntityManager")

    def test_failure_guards(self):
        host = (FLOW / "OdFlowHost.cs").read_text(encoding="utf-8")
        self.assertIn("RenderDisabledReason", host)
        render = strip_comments((FLOW / "OdFlowRenderSystem.cs").read_text(encoding="utf-8"))
        self.assertIn("FaultLimit = 5", render)
        self.assertIn("catch (Exception ex)", render)
        self.assertIn("[BurstCompile]", render)
        self.assertIn("AddBufferWriter(_last)", render)
        self.assertIn("GetBuffer(out JobHandle dependencies)", render)

    def test_the_draw_path_allocates_nothing_per_frame(self):
        render = strip_comments((FLOW / "OdFlowRenderSystem.cs").read_text(encoding="utf-8"))
        m = re.search(r"private void Draw\(OdFlowSettings s\)(.*?)private void Build\(", render, flags=re.S)
        self.assertIsNotNone(m)
        body = m.group(1)
        # a job struct and the NativeArray reuse only: no collections, arrays, strings or closures
        self.assertNotRegex(body, r"new\s+(List|Dictionary|HashSet|Queue|Stack)\b")
        self.assertNotRegex(body, r"new\s+[A-Za-z0-9_<>]+\s*\[")
        self.assertNotRegex(body, r"=>|\$\"|string\.Format|\.ToString\(|\+ \"")
        # the job is scheduled after the previous one is complete: its NativeArray is rewritten only by Build()
        self.assertTrue(body.index("_last.Complete();") < body.index("Build(s, tr, zoomStep)"))
        self.assertIn("UpdateBefore<OdFlowRenderSystem, OverlayRenderSystem>", strip_comments((FLOW / "OdFlowRegistration.cs").read_text(encoding="utf-8")))

    def test_ui_group_and_bindings(self):
        ui = (FLOW / "OdFlowUiSystem.cs").read_text(encoding="utf-8")
        self.assertIn('Group = "CS2OdFlow"', ui)
        for name in ("status", "SetSettings", "SetFilter", "EnableRecorder", "RunNow", "Clear"):
            self.assertIn(f'"{name}"', ui)
        self.assertNotIn("CS2Od\"", ui.replace("CS2OdFlow", ""))      # not the panel's group


@unittest.skipUnless(shutil.which("dotnet"), "no dotnet SDK on PATH")
class Dotnet(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        r = subprocess.run(["dotnet", "build", "-c", "Release", str(PROJECT), "-v", "q"], capture_output=True, text=True, timeout=900, cwd=str(ROOT))
        if r.returncode != 0:
            raise RuntimeError("tests/OdFlow did not build:\n" + r.stdout[-3000:] + r.stderr[-1000:])

    def run_flow(self, *args, timeout=900):
        return subprocess.run(["dotnet", "run", "--no-build", "-c", "Release", "--project", str(PROJECT), "--", *args], capture_output=True, text=True, timeout=timeout, cwd=str(ROOT))

    def test_self_test(self):
        r = self.run_flow()
        self.assertEqual(r.returncode, 0, r.stdout[-4000:] + r.stderr[-2000:])
        self.assertRegex(r.stdout, r"FLOW OK \d+")

    # ------------------------------------------------------------------------------------------------------------ filter adapter parity
    def test_trip_filter_parity(self):
        rnd = random.Random(11)
        classes = ["pedestrian", "car", "bus", "taxi", "truck"]
        purposes = ["going_to_work", "going_home", "shopping", "leisure", "going_to_school", "delivering", "unknown", "transit_service"]
        zones = ["A", "B", "Big", "outside", "cell_3_4", "?"]
        types = fm.TYPOLOGIES
        lines = ["", "", "Bus 5", "Bus 12", "Tram 2", "Bus 5+Tram 2"]
        trips = []
        for i in range(400):
            trips.append({"id": i + 1, "class": rnd.choice(classes), "purpose": rnd.choice(purposes), "origin_zone": rnd.choice(zones), "dest_zone": rnd.choice(zones),
                          "origin_type": rnd.choice(types), "dest_type": rnd.choice(types), "line": rnd.choice(lines)})
        filters = [
            ("all", {}), ("car", {"class": "car"}), ("ped+bus", {"class": "pedestrian,bus"}), ("work", {"purpose": "work"}), ("two purposes", {"purpose": "going_home,shopping"}),
            ("service group", {"purpose": "service"}), ("res->commercial", {"o_type": "res", "d_type": "commercial"}), ("res_high", {"o_type": "res_high"}),
            ("either type", {"type": "transit_stop"}), ("outside->res_low", {"o_type": "outside", "d_type": "res_low"}), ("origin A, B", {"origin": "a;B"}),
            ("dest outside", {"dest": "outside"}), ("any zone", {"any_zone": "Big;cell_3_4"}), ("line bus", {"line": "bus"}), ("line none", {"line": "zzz"}),
            ("slice 3", {"slice": "3"}), ("slice 2-5 car", {"slice": "2-5", "class": "car"}), ("slice 10-11", {"slice": "10-11"}),
            ("kitchen sink", {"class": "pedestrian", "purpose": "work", "o_type": "res", "d_type": "office,commercial", "origin": "A", "dest": "B", "slice": "6-8", "line": "bus 5"}),
            ("all token", {"class": "all", "o_type": "all"}),
        ]
        scenario = {"trips": trips, "filters": [{"name": n, "query": q} for n, q in filters]}
        with tempfile.TemporaryDirectory() as d:
            p = Path(d) / "match.json"
            p.write_text(json.dumps(scenario), encoding="utf-8")
            r = self.run_flow("--match", str(p))
        self.assertEqual(r.returncode, 0, r.stdout[-3000:] + r.stderr[-2000:])
        got = json.loads(r.stdout.strip().splitlines()[-1])["results"]
        self.assertEqual(len(got), len(filters))
        total = 0
        for (name, q), res in zip(filters, got):
            flt = fm.parse_filter(q)
            for s in range(fm.SLICES):
                want = [i for i, t in enumerate(trips) if fm.match_trip(t, flt, s)]
                self.assertEqual(res["by_slice"][s], want, f"{name} slice {s}")
                total += len(want)
        self.assertGreater(total, 3000)

    # ------------------------------------------------------------------------------------------------------------ tracker parity
    def run_tracker(self, sc: dict) -> dict:
        with tempfile.TemporaryDirectory() as d:
            p = Path(d) / "tracker.json"
            p.write_text(json.dumps(sc), encoding="utf-8")
            r = self.run_flow("--tracker", str(p))
        self.assertEqual(r.returncode, 0, r.stdout[-3000:] + r.stderr[-2000:])
        return json.loads(r.stdout.strip().splitlines()[-1])

    def compare(self, sc: dict, label: str):
        want = fm.run_scenario(sc)
        got = self.run_tracker(sc)
        for k in ("cycles_in_view", "trips_in_view", "count"):
            self.assertEqual(got[k], want[k], f"{label}: {k}")
        self.assertEqual(got["counted"], want["counted"], f"{label}: trips counted per cycle")
        for k in ("max", "min", "median", "total"):
            self.assertAlmostEqual(got[k], want[k], places=6, msg=f"{label}: {k}")
        g = {e[0]: (e[1], e[2]) for e in got["entries"]}
        w = {e[0]: (e[1], e[2]) for e in want["entries"]}
        self.assertEqual(set(g), set(w), f"{label}: the tracked pieces")
        for key in w:
            self.assertAlmostEqual(g[key][0], w[key][0], places=6, msg=f"{label}: value of {key}")
            self.assertAlmostEqual(g[key][1], w[key][1], places=3, msg=f"{label}: lateral of {key}")
        # both rank strongest first
        for a, b in zip(got["entries"], want["entries"]):
            self.assertAlmostEqual(a[1], b[1], places=6, msg=f"{label}: ranked values")

    @staticmethod
    def scenario(rnd: random.Random, window, decay, max_edges, cycles=9, trips=40, pieces=60, edge_pool=300, repeat_ids=True, dyadic=True):
        sc = {"window": window, "decay": decay, "max_edges": max_edges, "cycles": []}
        next_id = 1
        pool_ids: list[int] = []
        for c in range(cycles):
            in_slice = rnd.random() > 0.2
            cy = {"slice": rnd.randrange(12), "in_slice": in_slice, "abort": rnd.random() < 0.1, "trips": []}
            for _ in range(trips):
                if repeat_ids and pool_ids and rnd.random() < 0.25:
                    tid = rnd.choice(pool_ids)
                else:
                    tid = next_id
                    next_id += 1
                    pool_ids.append(tid)
                edges = []
                for _ in range(rnd.randrange(1, pieces)):
                    e = rnd.randrange(edge_pool)
                    kind = rnd.choice((fm.KIND_CAR, fm.KIND_PED))
                    edges.append({"key": fm.pack_key(e + 1, 1, kind, rnd.random() < 0.5, rnd.random() < 0.1), "lat": rnd.choice((-3.5, -1.75, 0.0, 1.75, 3.5, 5.25))})
                w = rnd.choice((1.0, 1.0, 1.0, 2.0, 0.5, 4.0)) if dyadic else 1.0 + rnd.random()
                cy["trips"].append({"id": tid, "w": w, "edges": edges})
            sc["cycles"].append(cy)
        return sc

    def test_tracker_parity_windows_and_decay(self):
        rnd = random.Random(5)
        for window, decay in ((1, 1.0), (2, 1.0), (3, 0.5), (6, 1.0), (6, 0.75), (4, 0.3)):
            self.compare(self.scenario(rnd, window, decay, 20000), f"window {window} decay {decay}")

    def test_tracker_parity_caps(self):
        # more distinct pieces per cycle than 2 x MaxEdges (overflow), and more than MaxEdges (trim): every piece has its own weight so the ranking has no ties
        rnd = random.Random(9)
        sc = {"window": 3, "decay": 1.0, "max_edges": 1000, "cycles": []}
        tid = 1
        for c in range(5):
            trips = []
            for i in range(1500 + 300 * c):
                w = 1.0 + ((i * 7919 + c * 104729) % 10007) / 10007.0
                trips.append({"id": tid, "w": w, "edges": [{"key": fm.pack_key(i + 1 + 5000 * c % 3, 1, fm.KIND_CAR, False, False), "lat": 1.75}]})
                tid += 1
            sc["cycles"].append({"slice": c, "in_slice": True, "trips": trips})
        self.compare(sc, "caps")
        got = self.run_tracker(sc)
        self.assertLessEqual(got["count"], 1000)

    def test_tracker_parity_fractional_weights(self):
        rnd = random.Random(21)
        self.compare(self.scenario(rnd, 5, 0.8, 20000, dyadic=False), "fractional weights")

    def test_a_real_scenario_in_words(self):
        # the owner's check: with decay 1 and window 3, a road piece used by trips of three cycles shows the number of distinct trips
        k = fm.pack_key(7, 1, fm.KIND_CAR, False, False)
        sc = {"window": 3, "decay": 1.0, "max_edges": 20000, "cycles": [
            {"slice": 3, "in_slice": True, "trips": [{"id": 1, "w": 1, "edges": [{"key": k, "lat": 1.75}]}, {"id": 2, "w": 1, "edges": [{"key": k, "lat": 1.75}]}]},
            {"slice": 3, "in_slice": True, "trips": [{"id": 2, "w": 1, "edges": [{"key": k, "lat": 1.75}]}, {"id": 3, "w": 1, "edges": [{"key": k, "lat": 1.75}]}]},
            {"slice": 3, "in_slice": True, "trips": [{"id": 4, "w": 1, "edges": [{"key": k, "lat": 1.75}]}]},
        ]}
        got = self.run_tracker(sc)
        self.assertEqual(got["counted"], [2, 1, 1])                                # trip 2 is seen again in cycle 2: a duplicate
        self.assertEqual([e[1] for e in got["entries"] if e[0] == k], [4.0])      # four distinct trips used the piece
        self.assertEqual(got["trips_in_view"], 4)


if __name__ == "__main__":
    unittest.main()
