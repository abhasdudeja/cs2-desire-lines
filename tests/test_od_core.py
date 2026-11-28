"""The OD core (src/CS2Od/Od/, docs/OD_STORE.md): structure checks on the C# source, the game-free core COMPILED AND RUN, and parity with the Python model.

  1. Source layout: every file under Od/ except OdRecorderSystem*.cs is game-free (no Game.*, Unity*, Colossal*); no Od file depends on a host's types;
     the ECS side never writes (no SetComponentData, AddComponent, command buffers ...).
  2. tests/OdCore (dotnet SDK needed): compiles the game-free files on their own and runs a self test (zones, typology, JSON, day store save / reload / retention / atomic write,
     recorder dedupe and weights, the five analyses, the action) -> "OD OK <n>".
  3. Parity: tests/parity/od_model.py answers a set of queries over a synthetic city; the C# core answers the same queries over the same
     cells and must give the same numbers -> "PARITY OK <n>".
"""
from __future__ import annotations

import json
import re
import shutil
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
SRC = ROOT / "src" / "CS2Od"
OD = SRC / "Od"
PROJECT = ROOT / "tests" / "OdCore" / "OdCore.csproj"
sys.path.insert(0, str(ROOT / "tests" / "parity"))

import od_dataset as fake_gen_od  # noqa: E402

GAME_FREE_FORBIDDEN = tuple(re.compile(p) for p in (r"\busing Game\b", r"\bGame\.", r"\busing Unity", r"\bUnity\.", r"\busing Colossal", r"\bColossal\.", r"\bUnityEngine\b"))
HOST_TYPES = tuple(re.compile(p) for p in (r"\bBridge[A-Za-z]*\b", r"\bPendingRequest\b", r"\bMod\.log\b", r"\bHttpListener\b", r"\b27750\b"))
WRITE_APIS = tuple(re.compile(p) for p in (r"SetComponentData", r"AddComponent", r"RemoveComponent", r"CreateEntity\s*\(", r"DestroyEntity", r"SetBuffer", r"AddBuffer", r"CommandBuffer",
                                           r"Instantiate\s*\(", r"SetSharedComponent(?!Filter)", r"EntityManager\.SetName", r"SetEnabled\s*\(", r"SetComponentEnabled", r"DeleteSaveGame"))


def strip_comments(text: str) -> str:
    text = re.sub(r"/\*.*?\*/", "", text, flags=re.S)
    return re.sub(r"//[^\n]*", "", text)


def od_files():
    return sorted(OD.glob("*.cs"))


class SourceLayoutTest(unittest.TestCase):
    def test_the_od_files_exist(self):
        names = {f.name for f in od_files()}
        for n in ("OdModel.cs", "OdJson.cs", "OdZones.cs", "OdTypology.cs", "OdStore.cs", "OdCities.cs", "OdRecorder.cs", "OdFilter.cs", "OdQueries.cs", "OdService.cs", "OdRecorderSystem.cs",
                  "OdRecorderSystem.Decode.cs"):
            self.assertIn(n, names)

    def test_every_od_file_is_in_its_own_namespace(self):
        for f in od_files():
            text = strip_comments(f.read_text(encoding="utf-8"))
            self.assertRegex(text, r"namespace CS2Od\b", f.name)

    def test_the_game_free_files_use_no_game_type(self):
        for f in od_files():
            if f.name.startswith("OdRecorderSystem"):
                continue
            text = strip_comments(f.read_text(encoding="utf-8"))
            for bad in GAME_FREE_FORBIDDEN:
                self.assertIsNone(bad.search(text), f"{f.name} must stay game-free but matches {bad.pattern}")

    def test_no_od_file_depends_on_a_host(self):
        for f in od_files():
            text = strip_comments(f.read_text(encoding="utf-8"))
            for bad in HOST_TYPES:
                self.assertIsNone(bad.search(text), f"{f.name} depends on a host type: {bad.pattern}")

    def test_the_ecs_side_is_read_only(self):
        for f in od_files():
            if not f.name.startswith("OdRecorderSystem"):
                continue
            text = strip_comments(f.read_text(encoding="utf-8"))
            for bad in WRITE_APIS:
                self.assertIsNone(bad.search(text), f"{f.name} writes through {bad.pattern}")

    def test_the_query_reads_and_the_in_process_api_are_the_same_functions(self):
        svc = strip_comments((OD / "OdService.cs").read_text(encoding="utf-8"))
        for needle in ("public string Matrix(OdFilter f)", "public string Spider(OdFilter f)", "public string Compare(OdFilter a, OdFilter b)", "public string Days()", "public string Status()",
                       "public string SetEnabled(bool enabled)", "public string Configure(OdRecorderRequest r)", "public OdFilter NewFilter(",
                       "Matrix(OdFilter.ParseMatrix(q, Store))", "Spider(OdFilter.ParseSpider(q, Store))", "OdFilter.ParseCompare(q, Store, out OdFilter b)"):
            self.assertIn(needle, svc)

    def test_the_city_identity_is_read_only_on_the_ecs_side(self):
        # the game-free core never names a game type; the one place that reads the game's session id is the recorder system, and it only reads
        system = strip_comments((OD / "OdRecorderSystem.cs").read_text(encoding="utf-8"))
        self.assertIn("Game.PSI.Telemetry.GetCurrentSession()", system)
        self.assertIn("CityConfigurationSystem", system)
        cities = strip_comments((OD / "OdCities.cs").read_text(encoding="utf-8"))
        self.assertNotIn("Telemetry", cities)
        self.assertIn("IsValidKey", cities)

    def test_day_files_are_never_written_outside_a_city_folder(self):
        # the store takes its folder from Bind / the catalog: no code path builds a day file name in the data root except the legacy migration
        for f in od_files():
            text = strip_comments(f.read_text(encoding="utf-8"))
            for m in re.finditer(r"Path\.Combine\(([^;]*?)FileName\(", text):
                self.assertNotRegex(m.group(1), r"DataRoot", f.name)

    def test_no_entity_id_is_part_of_the_stored_key(self):
        # the persisted cell key is names interned per day; the entity only appears in the transient identity hash of the decoder
        store = strip_comments((OD / "OdStore.cs").read_text(encoding="utf-8"))
        self.assertNotRegex(store, r"\bEntity\b")


def _cases() -> list[dict]:
    q = lambda name, root, **kw: {"name": name, "root": root, "path": "/state/" + root, "query": {k: str(v) for k, v in kw.items()}}
    return [
        q("days", "od_days"),
        q("matrix default", "od_matrix"),
        q("matrix day 10", "od_matrix", day=10),
        q("matrix all days car", "od_matrix", day="all", **{"class": "car"}),
        q("matrix slices", "od_matrix", day="all", slice="3-5"),
        q("matrix purpose group", "od_matrix", day="all", purpose="work"),
        q("matrix typology", "od_matrix", day="all", o_type="res", d_type="office"),
        q("matrix line", "od_matrix", day="all", line="bus 12"),
        q("matrix by class", "od_matrix", day=11, by="class", top=40),
        q("matrix by group and slice", "od_matrix", day="10-11", by="purpose_group,slice", top=60),
        q("matrix est", "od_matrix", day="all", measure="est"),
        q("matrix pax", "od_matrix", day="all", measure="pax"),
        q("matrix no internal", "od_matrix", day=10, internal=0),
        q("matrix origin", "od_matrix", day=10, origin="Heather"),
        q("matrix any zone", "od_matrix", day=10, any_zone="Fairview"),
        q("matrix min", "od_matrix", day=10, min=30),
        q("spider default", "od_spider", zone="Heather", day=10),
        q("spider out", "od_spider", zone="Heather", day=10, direction="out", top_n=2),
        q("spider in all radars", "od_spider", zone="Fairview", day="all", direction="in", radar="all"),
        q("spider top radars", "od_spider", zone="Heather", day=11, radar="top", top_n=3),
        q("spider filtered", "od_spider", zone="Heather", day=10, **{"class": "pedestrian,bus"}, slice="3-4"),
        q("spider outside", "od_spider", zone="outside", day=10),
        q("spider est", "od_spider", zone="Manor Glen", day="all", measure="est"),
        q("spider missing zone", "od_spider", zone="Heath", day=10),
        q("compare 10 vs 11", "od_compare", day_a=10, day_b=11),
        q("compare slice matched", "od_compare", day_a=10, day_b=11, slice=3),
        q("compare a_slice b_slice", "od_compare", day_a=10, day_b=11, slice_a=3, slice_b=4),
        q("compare totals", "od_compare", day_a=10, day_b="10-11", per_day=0),
        q("compare per day", "od_compare", day_a="latest-1", day_b="latest"),
        q("compare share sort", "od_compare", day_a=10, day_b=11, sort="share", **{"class": "pedestrian"}),
        q("compare est", "od_compare", day_a=10, day_b=12, measure="est", top=8),
    ]


def _fixture() -> dict:
    ds = fake_gen_od.dataset()
    cases = []
    for c in _cases():
        code, body = fake_gen_od.get(c["path"], dict(c["query"]))
        assert code == 200, (c, body)
        exp = body[c["root"]]
        if c["root"] == "od_days":
            exp = {"days": [{k: r[k] for k in ("day", "trips", "est", "cells", "zones", "closed", "by_class")} for r in exp["days"]], "keep_days": exp["keep_days"], "slices": exp["slices"],
                   "slice_labels": exp["slice_labels"]}
        cases.append({"name": c["name"], "root": c["root"], "query": c["query"], "expected": exp})
    return {"cells": ds.cells, "zones": fake_gen_od.ZONES, "closed": {str(k): v for k, v in ds.closed.items()}, "cases": cases}


@unittest.skipUnless(shutil.which("dotnet"), "no dotnet SDK on PATH")
class DotnetTest(unittest.TestCase):
    TIMING = ("no stall inside a tick", "99 % of the ticks stay within the budget")

    def run_core(self, *args: str) -> str:
        # a failure that is only one of the two real-time checks of the scale test is repeated (up to 3 runs): ordinary scheduler hiccups on a busy machine do not repeat on every run, a real stall does
        for attempt in range(3):
            r = subprocess.run(["dotnet", "run", "-c", "Release", "--project", str(PROJECT), "--", *args], capture_output=True, text=True, timeout=900, cwd=str(ROOT))
            fails = [ln for ln in r.stdout.splitlines() if ln.startswith("FAIL:")]
            if r.returncode == 0 or not fails or not all(any(t in ln for t in self.TIMING) for ln in fails):
                break
        self.assertEqual(r.returncode, 0, (r.stdout + r.stderr)[-4000:])
        return r.stdout

    def test_the_game_free_core_passes_its_self_test(self):
        out = self.run_core()
        self.assertRegex(out, r"OD OK \d+")

    def test_the_c_sharp_analyses_equal_the_python_model(self):
        with tempfile.TemporaryDirectory() as tmp:
            f = Path(tmp) / "od_parity.json"
            f.write_text(json.dumps(_fixture()), encoding="utf-8")
            out = self.run_core("--parity", str(f))
        self.assertRegex(out, r"PARITY OK \d+")


if __name__ == "__main__":
    unittest.main()
