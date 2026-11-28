"""Python model of the road-flow overlay's game-free core (src/CS2Od/Flow/, docs/OD_FLOW.md): the trip-filter adapter and the rolling tracker.

A line-for-line mirror of the C# arithmetic (OdFlowTripFilter.cs, OdFlowTracker.cs, OdFlowRamp.cs, OdFlowKey.cs), written from the spec rather than copied, so that
tests/test_od_flow.py can run the same scenarios through both and compare. It is also a readable statement of what the overlay computes:

  match_trip(trip, query, slice)   does a decoded trip pass the OD filter (the keys of the matrix query)? Same rules as the store's cell filter, applied to strings.
  FlowTracker                      cycles, trip dedupe per window, once-per-trip edges, window with decay, caps, lateral mean, ranked view and statistics.
  normalize / value_at / colour    the colour ramp.
  pack_key / unpack_key            the 64-bit road-piece key.

A trip is a dict {"id", "class", "purpose", "origin_zone", "dest_zone", "origin_type", "dest_type", "line"}; a query is a dict of strings like the panel's query.
"""
from __future__ import annotations

import math
from typing import Iterable

SLICES = 12
CLASSES = ["pedestrian", "car", "taxi", "truck", "bus", "tram", "train", "subway", "ferry", "ship", "aircraft", "bicycle", "service", "other"]
TYPOLOGIES = ["res_low", "res_medium", "res_high", "res_row", "res_mixed", "res_other", "commercial", "industrial", "office", "service", "transit_stop", "transit_station", "outside", "other", "?"]
MAX_WINDOW = 24
_GROUP = {}
for _g, _names in {
    "work": ("going_to_work", "working"), "school": ("going_to_school", "studying"), "shopping": ("shopping", "company_shopping", "buying"),
    "home": ("going_home", "sleeping", "waiting_home"), "leisure": ("leisure", "traveling", "sightseeing", "relaxing", "visit_attractions"),
    "service": ("transit_service", "returning_empty", "delivering", "delivery", "storage_transfer", "upkeep_delivery", "cargo_import_export", "taxi_fare", "taxi_dispatch",
                "service_call", "exporting", "hospital", "safety", "deathcare", "collect"),
}.items():
    for _n in _names:
        _GROUP[_n] = _g


class FlowError(ValueError):
    pass


def purpose_group(p: str) -> str:
    return _GROUP.get(p, "other")


# ---------------------------------------------------------------------------------------------------------------------------- filter

def _get(q: dict, key: str):
    v = q.get(key)
    return v.strip() if isinstance(v, str) and v.strip() else None


def _list(q: dict, key: str, allowed=None, seps=",;|"):
    s = _get(q, key)
    if s is None:
        return None
    out = set()
    for raw in _split(s, seps):
        n = raw.strip().lower()
        if not n:
            continue
        if n == "all":
            return None
        if allowed is not None and n not in allowed:
            raise FlowError(f"{key}: unknown value '{n}'")
        out.add(n)
    return out or None


def _split(s: str, seps: str) -> list[str]:
    parts = [s]
    for sep in seps:
        parts = [p for part in parts for p in part.split(sep)]
    return [p for p in parts if p != ""]


def _types(q: dict, key: str):
    s = _list(q, key)
    if s is None:
        return None
    for t in s:
        if t != "res" and t not in TYPOLOGIES:
            raise FlowError(f"{key}: unknown typology '{t}'")
    return s


def _zones(q: dict, key: str):
    s = _get(q, key)
    if s is None:
        return None
    out = {z.strip().lower() for z in _split(s, ";|") if z.strip()}
    return out or None


def _slice_range(q: dict):
    s = _get(q, "slice")
    if s is None:
        a, b = _get(q, "slice_from"), _get(q, "slice_to")
        if a is None and b is None:
            return 0, SLICES - 1
        s = (a or "0") + "-" + (b or str(SLICES - 1))
    dash = s.find("-", min(1, len(s)))
    try:
        if dash < 0:
            lo = hi = int(s)
        else:
            lo, hi = int(s[:dash]), int(s[dash + 1:])
    except ValueError:
        raise FlowError("slice must be N or N-M")
    if lo < 0 or hi >= SLICES or lo > hi:
        raise FlowError("slice out of range")
    return lo, hi


def parse_filter(q: dict) -> dict:
    line = _get(q, "line")
    return {
        "slice": _slice_range(q),
        "classes": _list(q, "class", CLASSES),
        "purposes": _list(q, "purpose"),
        "o_types": _types(q, "o_type"),
        "d_types": _types(q, "d_type"),
        "any_types": _types(q, "type"),
        "origins": _zones(q, "origin"),
        "dests": _zones(q, "dest"),
        "any_zones": _zones(q, "any_zone"),
        "line": line.lower() if line else None,
        "measure": (_get(q, "measure") or "trips").lower(),
    }


def _type_ok(filters: set, typology) -> bool:
    if typology is None:
        return False
    for f in filters:
        if f == "res":
            if typology.startswith("res_"):
                return True
        elif typology == f:
            return True
    return False


def match_trip(trip: dict, flt: dict, slice_: int) -> bool:
    lo, hi = flt["slice"]
    if slice_ < lo or slice_ > hi:
        return False
    if flt["classes"] is not None and trip["class"] not in flt["classes"]:
        return False
    if flt["purposes"] is not None and not (trip["purpose"] in flt["purposes"] or purpose_group(trip["purpose"]) in flt["purposes"]):
        return False
    if flt["o_types"] is not None and not _type_ok(flt["o_types"], trip["origin_type"]):
        return False
    if flt["d_types"] is not None and not _type_ok(flt["d_types"], trip["dest_type"]):
        return False
    if flt["any_types"] is not None and not _type_ok(flt["any_types"], trip["origin_type"]) and not _type_ok(flt["any_types"], trip["dest_type"]):
        return False
    if flt["line"] is not None and flt["line"] not in (trip.get("line") or "").lower():
        return False
    o, d = (trip["origin_zone"] or "").lower(), (trip["dest_zone"] or "").lower()
    if flt["origins"] is not None and o not in flt["origins"]:
        return False
    if flt["dests"] is not None and d not in flt["dests"]:
        return False
    if flt["any_zones"] is not None and o not in flt["any_zones"] and d not in flt["any_zones"]:
        return False
    return True


# ---------------------------------------------------------------------------------------------------------------------------- key and ramp

KIND_CAR, KIND_PED, KIND_TRACK = 1, 2, 3
_VERSION_MASK = 0x0FFFFFFF


def pack_key(index: int, version: int, kind: int, against: bool, lane: bool) -> int:
    return (kind & 3) | (4 if against else 0) | (8 if lane else 0) | ((index & 0xFFFFFFFF) << 4) | ((version & _VERSION_MASK) << 36)


def unpack_key(key: int):
    return (key >> 4) & 0xFFFFFFFF, (key >> 36) & _VERSION_MASK, key & 3, bool(key & 4), bool(key & 8)


def normalize(value: float, mx: float, mode: str) -> float:
    if not (mx > 0) or not (value > 0):
        return 0.0
    r = min(1.0, value / mx)
    return r if mode == "linear" else math.sqrt(r)


def value_at(t: float, mx: float, mode: str) -> float:
    if t <= 0 or not (mx > 0):
        return 0.0
    return mx * t if mode == "linear" else mx * t * t


# ---------------------------------------------------------------------------------------------------------------------------- tracker

class _Cycle:
    def __init__(self, slice_: int, serial: int):
        self.slice = slice_
        self.serial = serial
        self.trips = 0
        self.index: dict[int, int] = {}
        self.keys: list[int] = []
        self.w: list[float] = []
        self.latw: list[float] = []
        self.stamp: list[int] = []


class FlowTracker:
    def __init__(self, window: int = 6, decay: float = 1.0, max_edges: int = 20000):
        self.window = 6
        self.decay = 1.0
        self.max_edges = 20000
        self.configure(window, decay, max_edges)
        self.done: list[_Cycle] = []        # newest first
        self.cur: _Cycle | None = None
        self.serial = 0
        self.trip_stamp = 0
        self.ids: dict[int, int] = {}
        self.overflow = 0
        self.dropped_weak = 0
        self.entries: list[tuple[int, float, float]] = []      # (key, value, lateral), ranked
        self.trips_in_view = 0
        self.max = self.min = self.median = self.total = 0.0
        self.skipped_cycles = 0

    def configure(self, window: int, decay: float, max_edges: int) -> None:
        self.window = max(1, min(MAX_WINDOW, window))
        self.decay = max(0.3, min(1.0, decay))
        self.max_edges = max(1000, min(50000, max_edges))

    def begin_cycle(self, slice_: int, in_slice: bool) -> bool:
        self.cur = None
        if not in_slice:
            self.skipped_cycles += 1
            return False
        self.serial += 1
        self.cur = _Cycle(slice_, self.serial)
        return True

    def abort_cycle(self) -> None:
        if self.cur is None:
            return
        self.ids = {k: v for k, v in self.ids.items() if v != self.serial}
        self.serial -= 1
        self.cur = None

    def begin_trip(self, trip_id: int) -> bool:
        if self.cur is None:
            return False
        s = self.ids.get(trip_id)
        if s is not None and s > self.serial - self.window:
            return False
        self.ids[trip_id] = self.serial
        self.trip_stamp += 1
        self.cur.trips += 1
        return True

    def add(self, key: int, w: float, lateral: float) -> None:
        c = self.cur
        if c is None:
            return
        i = c.index.get(key)
        if i is None:
            if len(c.keys) >= self.max_edges * 2:
                self.overflow += 1
                return
            i = len(c.keys)
            c.index[key] = i
            c.keys.append(key)
            c.w.append(0.0)
            c.latw.append(0.0)
            c.stamp.append(-1)
        if c.stamp[i] == self.trip_stamp:
            return
        c.stamp[i] = self.trip_stamp
        c.w[i] += w
        c.latw[i] += w * lateral

    def end_cycle(self) -> None:
        c = self.cur
        if c is None:
            return
        self.cur = None
        self.done.insert(0, c)
        del self.done[self.window:]
        self._rebuild(c)

    def _trim(self, c: _Cycle) -> None:
        n = len(c.keys)
        order = sorted(range(n), key=lambda i: -c.w[i])[: self.max_edges]
        self.dropped_weak += n - len(order)
        c.keys = [c.keys[i] for i in order]
        c.w = [c.w[i] for i in order]
        c.latw = [c.latw[i] for i in order]
        c.stamp = [c.stamp[i] for i in order]
        c.index = {k: r for r, k in enumerate(c.keys)}

    def _rebuild(self, newest: _Cycle | None) -> None:
        if newest is not None and len(newest.keys) > self.max_edges and newest in self.done:
            self._trim(newest)
        comb: dict[int, list[float]] = {}
        f = 1.0
        trips = 0
        for c in self.done:
            trips += c.trips
            for i, key in enumerate(c.keys):
                e = comb.setdefault(key, [0.0, 0.0])
                e[0] += f * c.w[i]
                e[1] += f * c.latw[i]
            f *= self.decay
        rows = [(k, v[0], v[1] / v[0] if v[0] > 0 else 0.0) for k, v in comb.items()]
        rows.sort(key=lambda r: -r[1])
        keep = min(len(rows), self.max_edges)
        if len(rows) > keep:
            self.dropped_weak += len(rows) - keep
        self.entries = rows[:keep]
        self.trips_in_view = trips
        vals = [r[1] for r in self.entries]
        self.total = sum(vals)
        self.max = vals[0] if vals else 0.0
        self.min = vals[-1] if vals else 0.0
        n = len(vals)
        self.median = 0.0 if n == 0 else (vals[n // 2] if n % 2 == 1 else 0.5 * (vals[n // 2 - 1] + vals[n // 2]))
        limit = self.serial - self.window
        self.ids = {k: v for k, v in self.ids.items() if v > limit}

    @property
    def cycles_in_view(self) -> int:
        return len(self.done)


def run_scenario(sc: dict) -> dict:
    """The tracker scenario of tests/dotnet_odflow (--tracker): {"window","decay","max_edges","cycles":[{"slice","in_slice","abort","trips":[{"id","w","edges":[{"key","lat"}]}]}]}."""
    t = FlowTracker(sc["window"], sc["decay"], sc["max_edges"])
    counted = []
    for cy in sc["cycles"]:
        opened = t.begin_cycle(cy["slice"], cy.get("in_slice", True))
        n = 0
        for tr in cy["trips"]:
            if not t.begin_trip(tr["id"]):
                continue
            n += 1
            for e in tr["edges"]:
                t.add(e["key"], tr["w"], e["lat"])
        if cy.get("abort"):
            t.abort_cycle()
        else:
            t.end_cycle()
        counted.append(n if opened else -1)
    return {
        "cycles_in_view": t.cycles_in_view, "trips_in_view": t.trips_in_view, "count": len(t.entries), "max": t.max, "min": t.min, "median": t.median, "total": t.total,
        "counted": counted, "entries": [[k, v, lat] for k, v, lat in t.entries],
    }
