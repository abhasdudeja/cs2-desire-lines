"""A small synthetic OD city and the Python model's answers over it: the reference the C# core is compared with (tests/test_od_core.py, parity mode).

Answers od_days / od_matrix / od_spider / od_compare with the shapes of src/CS2Od/Od/OdQueries.cs, computed by tests/parity/od_model.py (a Python mirror of the C# arithmetic).

Synthetic and internally consistent: six zones with map positions (four districts, one outside connection, one 500 m cell), three game days (10 and 11 closed, 12 in progress),
cells per 2-game-hour slice for pedestrian / car / bus / taxi / truck trips with purposes, typologies and a bus line. Day 11 differs from day 10 on purpose (more walking
from Heather to Fairview, fewer cars, a new cell destination), so compare has something to find.
"""
from __future__ import annotations

import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import od_model as om  # noqa: E402

FRAME = 17_030_000
ZONES = {
    "Heather": {"x": -2100.0, "z": 600.0, "kind": "district"},
    "Fairview": {"x": -2800.0, "z": 330.0, "kind": "district"},
    "Manor Glen": {"x": -4100.0, "z": -150.0, "kind": "district"},
    "Garland Corner": {"x": -800.0, "z": -900.0, "kind": "district"},
    "outside": {"x": -6000.0, "z": 2000.0, "kind": "outside"},
    "cell_-8_3": {"x": -4000.0, "z": 1500.0, "kind": "cell"},
}
# origin, destination, class, purpose, origin typology, destination typology, line, trips per slice 0..11 (a profile of the day), pax per trip
PROFILE_COMMUTE = (0, 0, 1, 6, 8, 3, 1, 1, 2, 7, 3, 0)
PROFILE_FLAT = (1, 1, 1, 2, 2, 2, 2, 2, 2, 2, 1, 1)
TEMPLATES = [
    ("Heather", "Fairview", "pedestrian", "going_to_work", "res_medium", "office", "", PROFILE_COMMUTE, 0),
    ("Heather", "Fairview", "car", "going_to_work", "res_low", "office", "", PROFILE_COMMUTE, 0),
    ("Heather", "Fairview", "bus", "transit_service", "transit_stop", "transit_stop", "Bus 12", PROFILE_FLAT, 9),
    ("Fairview", "Heather", "pedestrian", "going_home", "office", "res_medium", "", PROFILE_COMMUTE, 0),
    ("Fairview", "Heather", "car", "going_home", "office", "res_low", "", PROFILE_COMMUTE, 0),
    ("Manor Glen", "Heather", "pedestrian", "going_to_work", "res_row", "commercial", "Bus 7", PROFILE_COMMUTE, 0),
    ("Heather", "Manor Glen", "pedestrian", "shopping", "res_medium", "commercial", "", PROFILE_FLAT, 0),
    ("Heather", "Heather", "pedestrian", "shopping", "res_high", "commercial", "", PROFILE_FLAT, 0),
    ("Garland Corner", "Heather", "truck", "delivering", "industrial", "commercial", "", PROFILE_FLAT, 0),
    ("outside", "Garland Corner", "truck", "cargo_import_export", "outside", "industrial", "", PROFILE_FLAT, 0),
    ("Heather", "outside", "car", "going_to_work", "res_low", "outside", "", PROFILE_FLAT, 0),
    ("Fairview", "Manor Glen", "taxi", "taxi_fare", "res_high", "res_row", "", PROFILE_FLAT, 1),
    ("outside", "Heather", "pedestrian", "going_home", "outside", "res_medium", "", PROFILE_FLAT, 0),
]
BASE = {"pedestrian": 6, "car": 4, "bus": 5, "truck": 3, "taxi": 2}
# day 11 against day 10: (origin, destination, class) -> factor; a destination that only exists on day 11 is added below
DAY_FACTOR = {11: {("Heather", "Fairview", "pedestrian"): 1.5, ("Heather", "Fairview", "car"): 0.5, ("Fairview", "Heather", "pedestrian"): 1.2}, 12: {("Heather", "Fairview", "bus"): 2.0}}
DAYS = (10, 11, 12)

_state = {"keep_days": 14}


def dataset() -> om.Dataset:
    cells = []
    for day in DAYS:
        factors = DAY_FACTOR.get(day, {})
        for o, d, cls, purpose, ot, dt, line, profile, pax in TEMPLATES:
            f = factors.get((o, d, cls), 1.0)
            for sl, mult in enumerate(profile):
                n = int(round(BASE[cls] * mult * f))
                if n:
                    cells.append({"day": day, "slice": sl, "cls": cls, "o": o, "d": d, "purpose": purpose, "ot": ot, "dt": dt, "line": line, "n": n, "pax": n * pax,
                                  "est": round(n * (1.25 if cls == "pedestrian" else 1.0), 2)})
        if day >= 11:
            cells.append({"day": day, "slice": 3, "cls": "pedestrian", "o": "Heather", "d": "cell_-8_3", "purpose": "going_to_work", "ot": "res_medium", "dt": "industrial", "line": "",
                          "n": 12 * (day - 10), "pax": 0, "est": 15.0 * (day - 10)})
    return om.Dataset(cells, ZONES, {10: True, 11: True, 12: False})


def _slice(v):
    if v in (None, ""):
        return 0, om.SLICES - 1
    a, _, b = str(v).partition("-")
    try:
        return int(a), int(b or a)
    except ValueError:
        raise om.OdError("slice must be N or N-M")


def _csv(v):
    return [x.strip().lower() for x in str(v).split(",") if x.strip()] if v else None


def _filter(ds: om.Dataset, q: dict, day_key: str = "day", slice_key: str = "slice", day_default: str = "latest") -> om.Filter:
    try:
        days = ds.resolve_days(q.get(day_key) or day_default)
    except ValueError:
        raise om.OdError("day must be latest, latest-K, all, N or N-M")
    lo, hi = _slice(q.get(slice_key) or q.get("slice"))
    classes = _csv(q.get("class"))
    for c in classes or []:
        if c not in om.CLASSES:
            raise om.OdError(f"class: unknown value '{c}'")
    return om.Filter(days, lo, hi, classes=classes, purposes=_csv(q.get("purpose")), o_types=_csv(q.get("o_type")), d_types=_csv(q.get("d_type")), types=_csv(q.get("type")),
                     line=q.get("line"), origins=[z for z in (q.get("origin") or "").split(";") if z], dests=[z for z in (q.get("dest") or "").split(";") if z],
                     any_zones=[z for z in (q.get("any_zone") or "").split(";") if z], measure=q.get("measure") or "trips")


def _int(q, key, default, lo, hi):
    raw = q.get(key)
    if raw in (None, ""):
        return default
    try:
        v = int(raw)
    except ValueError:
        raise om.OdError(f"{key} must be a whole number {lo}..{hi}")
    if not lo <= v <= hi:
        raise om.OdError(f"{key} must be a whole number {lo}..{hi}")
    return v


def _with_frame(body: dict, ds: om.Dataset) -> dict:
    return dict({"frame": FRAME, "game_day": 12}, **body)


def get(path: str, q: dict):
    ds = dataset()
    try:
        if path == "/state/od_days":
            return 200, {"od_days": _with_frame(om.days_body(ds, _state["keep_days"], 12), ds)}
        if path == "/state/od_matrix":
            f = _filter(ds, q)
            by = [b.strip() for b in (q.get("by") or "").split(",") if b.strip()]
            body = om.matrix_body(ds, f, by, _int(q, "top", 200, 1, 5000), float(q.get("min") or 0), (q.get("internal") or "1") != "0")
            return 200, {"od_matrix": _with_frame(body, ds)}
        if path == "/state/od_spider":
            if not q.get("zone"):
                raise om.OdError("zone is required (a district name, a cell_X_Z label or outside; od_matrix lists the zones)")
            f = _filter(ds, q)
            top = _int(q, "top_n", _int(q, "top", 10, 1, 100), 1, 100)
            body = om.spider_body(ds, f, q["zone"], (q.get("direction") or "both").lower(), top, (q.get("radar") or "centre").lower())
            return 200, {"od_spider": _with_frame(body, ds)}
        if path == "/state/od_compare":
            if not (q.get("day_a") or q.get("day_a_from")):
                raise om.OdError("day_a is required")
            qa, qb = dict(q), dict(q)
            if q.get("slice_a"):
                qa["slice"] = q["slice_a"]
            if q.get("slice_b"):
                qb["slice"] = q["slice_b"]
            fa = _filter(ds, qa, "day_a")
            fb = _filter(ds, qb, "day_b", "slice", "latest")
            body = om.compare_body(ds, fa, fb, _int(q, "top", 50, 1, 1000), (q.get("sort") or "delta").lower(), (q.get("per_day") or "1") != "0",
                                   float(q.get("min") or 0), _int(q, "zones_top", 10, 1, 100))
            return 200, {"od_compare": _with_frame(body, ds)}
    except om.OdError as e:
        return 400, {"error": str(e), "error_type": "OdBadRequest"}
    return 404, {"error": f"no such read: {path}"}
