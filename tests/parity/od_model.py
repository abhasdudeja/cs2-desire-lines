"""Python model of the OD module's reads (src/CS2Od/Od/OdQueries.cs): the same zone-pair matrix, spider, radar and compare arithmetic over a list of accumulation cells.

Used by tests/parity/od_dataset.py (a synthetic dataset answered by this model) and tests/test_od_core.py (the C# core must give the same numbers over the same cells).
The JSON bodies have the shape of the mod's replies (without the outer root key); the arithmetic is a line-for-line mirror, not the C#.

A cell is a dict: {"day", "slice", "cls", "o", "d", "purpose", "ot", "dt", "line", "n", "pax", "est"}  (n = unique trips, est = expansion estimate).
A dataset is  {"cells": [cell], "zones": {name: {"x", "z", "kind"}}, "closed": {day: bool}}.
"""
from __future__ import annotations

import math
from typing import Iterable

SLICE_HOURS = 2
SLICES = 12
CLASSES = ["pedestrian", "car", "taxi", "truck", "bus", "tram", "train", "subway", "ferry", "ship", "aircraft", "bicycle", "service", "other"]
PURPOSE_GROUPS = ["work", "school", "shopping", "home", "leisure", "service", "other"]
TYPOLOGIES = ["res_low", "res_medium", "res_high", "res_row", "res_mixed", "res_other", "commercial", "industrial", "office", "service", "transit_stop", "transit_station", "outside", "other", "?"]
TYPE_AXES = ["res_low", "res_medium", "res_high", "res_row", "res_mixed", "commercial", "industrial", "office", "service", "transit", "outside", "other"]
COMPASS = ["N", "NE", "E", "SE", "S", "SW", "W", "NW"]
MEASURES = ("trips", "est", "pax")

_GROUP = {}
for _g, _names in {
    "work": ("going_to_work", "working"), "school": ("going_to_school", "studying"), "shopping": ("shopping", "company_shopping", "buying"),
    "home": ("going_home", "sleeping", "waiting_home"), "leisure": ("leisure", "traveling", "sightseeing", "relaxing", "visit_attractions"),
    "service": ("transit_service", "returning_empty", "delivering", "delivery", "storage_transfer", "upkeep_delivery", "cargo_import_export", "taxi_fare", "taxi_dispatch",
                "service_call", "exporting", "hospital", "safety", "deathcare", "collect"),
}.items():
    for _n in _names:
        _GROUP[_n] = _g


class OdError(ValueError):
    """A malformed query (the mod answers HTTP 400)."""


def purpose_group(p: str) -> str:
    return _GROUP.get(p, "other")


def type_axis(t: str) -> str:
    if t in ("transit_stop", "transit_station"):
        return "transit"
    if t in ("res_other", "other", "?"):
        return "other"
    return t if t in TYPE_AXES else "other"


def compass_sector(bearing: float) -> int:
    return int(((bearing % 360.0) + 22.5) / 45.0) % 8


def slice_label(i: int) -> str:
    return f"{i * SLICE_HOURS:02d}-{i * SLICE_HOURS + SLICE_HOURS:02d}"


def _rnd(v: float, nd: int):
    r = round(v, nd)
    return 0 if r == 0 else (int(r) if nd == 0 else r)


def _share(v: float, total: float) -> float:
    return v / total if total > 0 else 0.0


class Filter:
    """days (list), slice_from / slice_to, classes, purposes (names or groups), o_types / d_types / types ('res' = every res_*), line (substring), origins, dests, any_zones, measure."""

    def __init__(self, days: Iterable[int], slice_from: int = 0, slice_to: int = SLICES - 1, classes=None, purposes=None, o_types=None, d_types=None, types=None, line=None,
                 origins=None, dests=None, any_zones=None, measure: str = "trips"):
        if measure not in MEASURES:
            raise OdError("measure must be trips, est or pax")
        if not 0 <= slice_from <= slice_to < SLICES:
            raise OdError(f"slice must be N or N-M with 0 <= N <= M <= {SLICES - 1}")
        self.days = sorted(set(days))
        self.slice_from, self.slice_to = slice_from, slice_to
        self.classes = set(classes) if classes else None
        self.purposes = set(purposes) if purposes else None
        self.o_types = set(o_types) if o_types else None
        self.d_types = set(d_types) if d_types else None
        self.types = set(types) if types else None
        self.line = line.lower() if line else None
        self.origins = {z.lower() for z in origins} if origins else None
        self.dests = {z.lower() for z in dests} if dests else None
        self.any_zones = {z.lower() for z in any_zones} if any_zones else None
        self.measure = measure

    @staticmethod
    def _type_ok(wanted, t: str) -> bool:
        return wanted is None or any((t.startswith("res_") if w == "res" else t == w) for w in wanted)

    def passes(self, c: dict) -> bool:
        if c["day"] not in self.days or not self.slice_from <= c["slice"] <= self.slice_to:
            return False
        if self.classes is not None and c["cls"] not in self.classes:
            return False
        if self.purposes is not None and c["purpose"] not in self.purposes and purpose_group(c["purpose"]) not in self.purposes:
            return False
        if not self._type_ok(self.o_types, c["ot"]) or not self._type_ok(self.d_types, c["dt"]):
            return False
        if self.types is not None and not self._type_ok(self.types, c["ot"]) and not self._type_ok(self.types, c["dt"]):
            return False
        if self.line is not None and self.line not in (c.get("line") or "").lower():
            return False
        if self.origins is not None and c["o"].lower() not in self.origins:
            return False
        if self.dests is not None and c["d"].lower() not in self.dests:
            return False
        if self.any_zones is not None and c["o"].lower() not in self.any_zones and c["d"].lower() not in self.any_zones:
            return False
        return True

    def value(self, c: dict) -> float:
        return c["est"] if self.measure == "est" else c["pax"] if self.measure == "pax" else c["n"]

    def dec(self) -> int:
        return 1 if self.measure == "est" else 0

    def request(self) -> dict:
        r = {"day": ",".join(str(d) for d in self.days), "days": list(self.days), "slice_from": self.slice_from, "slice_to": self.slice_to, "measure": self.measure}
        for key, s in (("class", self.classes), ("purpose", self.purposes), ("o_type", self.o_types), ("d_type", self.d_types), ("type", self.types)):
            if s:
                r[key] = sorted(s)
        if self.line:
            r["line"] = self.line
        return r


class Acc:
    def __init__(self):
        self.n = self.est = self.pax = self.v = 0.0
        self.cls: dict[str, float] = {}
        self.grp: dict[str, float] = {}

    def add(self, f: Filter, c: dict):
        v = f.value(c)
        self.n += c["n"]
        self.est += c["est"]
        self.pax += c["pax"]
        self.v += v
        self.cls[c["cls"]] = self.cls.get(c["cls"], 0.0) + v
        g = purpose_group(c["purpose"])
        self.grp[g] = self.grp.get(g, 0.0) + v

    def dominant(self):
        best = max(self.cls.items(), key=lambda kv: kv[1], default=None)
        return best[0] if best and best[1] > 0 else None

    def counts(self) -> dict:
        return {"trips": _rnd(self.n, 0), "est": _rnd(self.est, 1), "pax": _rnd(self.pax, 0)}


class Dataset:
    def __init__(self, cells: list[dict], zones: dict[str, dict] | None = None, closed: dict[int, bool] | None = None):
        self.cells = cells
        self.zones = dict(zones or {})
        self.closed = dict(closed or {})
        self._names = None

    def days(self) -> list[int]:
        return sorted({c["day"] for c in self.cells})

    def select(self, f: Filter):
        return (c for c in self.cells if f.passes(c))

    def pos(self, name: str):
        z = self.zones.get(name)
        if z and z.get("x") is not None:
            return z["x"], z["z"]
        return None

    def kind(self, name: str) -> str:
        z = self.zones.get(name)
        if z and z.get("kind"):
            return z["kind"]
        if self._names is None:
            self._names = {c["o"] for c in self.cells} | {c["d"] for c in self.cells}
        if name not in self._names:
            return "other"                                  # a zone that has no trips at all (the mod answers kind "other" too)
        return "outside" if name == "outside" else "cell" if name.startswith("cell_") else "district"

    def zone_obj(self, name: str) -> dict:
        p = self.pos(name)
        return {"zone": name, "kind": self.kind(name), "x": None if p is None else round(p[0], 1), "z": None if p is None else round(p[1], 1)}

    def latest(self) -> int | None:
        d = self.days()
        return d[-1] if d else None

    def resolve_days(self, text) -> list[int]:
        have = self.days()
        if not have:
            return []
        t = str(text if text is not None else "latest").strip().lower()
        if t in ("latest", "today"):
            return [have[-1]]
        if t == "all":
            return have
        if t.startswith("latest-"):
            return [have[-1] - int(t[7:])] if have[-1] - int(t[7:]) in have else []
        a, _, b = t.partition("-")
        lo, hi = int(a), int(b or a)
        return [d for d in range(lo, hi + 1) if d in have]


def _bearing(x0, z0, x1, z1) -> float:
    return (math.degrees(math.atan2(x1 - x0, z1 - z0)) + 360.0) % 360.0


# ---------------------------------------------------------------------------------------------------------------------------------------------------- od_days
def days_body(ds: Dataset, keep_days: int = 14, current_day: int | None = None) -> dict:
    rows = []
    for d in ds.days():
        cells = [c for c in ds.cells if c["day"] == d]
        by_class: dict = {}
        for c in cells:
            e = by_class.setdefault(c["cls"], {"trips": 0, "est": 0.0})
            e["trips"] += c["n"]
            e["est"] += c["est"]
        rows.append({"day": d, "trips": sum(c["n"] for c in cells), "est": _rnd(sum(c["est"] for c in cells), 1), "cycles": 0, "cells": len(cells),
                     "zones": len({c["o"] for c in cells} | {c["d"] for c in cells}), "closed": ds.closed.get(d, True), "in_memory": True, "bytes": 0, "interval_min": 20,
                     "first_frame": -1, "last_frame": -1, "classes": sorted(by_class),
                     "by_class": {k: {"trips": v["trips"], "est": _rnd(v["est"], 1), "coverage": _rnd(v["trips"] / v["est"], 3) if v["est"] else 1.0} for k, v in by_class.items()}})
    return {"current_day": current_day if current_day is not None else (ds.latest() or 0), "keep_days": keep_days, "slice_hours": SLICE_HOURS, "slices": SLICES,
            "slice_labels": [slice_label(i) for i in range(SLICES)], "directory": "", "days": rows, "bytes_total": 0, "notes": []}


# ---------------------------------------------------------------------------------------------------------------------------------------------------- od_matrix
DIMS = ("class", "purpose", "purpose_group", "slice", "o_type", "d_type", "line", "day")


def matrix_body(ds: Dataset, f: Filter, by=(), top: int = 200, min_value: float = 0.0, internal: bool = True) -> dict:
    by = list(by)
    for b in by:
        if b not in DIMS:
            raise OdError(f"by: unknown dimension '{b}'")
    rows: dict = {}
    out_tot: dict = {}
    in_tot: dict = {}
    int_tot: dict = {}
    total = Acc()
    for c in ds.select(f):
        if c["o"] == c["d"] and not internal:
            continue
        v = f.value(c)
        total.add(f, c)
        out_tot[c["o"]] = out_tot.get(c["o"], 0.0) + v
        in_tot[c["d"]] = in_tot.get(c["d"], 0.0) + v
        if c["o"] == c["d"]:
            int_tot[c["o"]] = int_tot.get(c["o"], 0.0) + v
        dim = tuple({"class": c["cls"], "purpose": c["purpose"], "purpose_group": purpose_group(c["purpose"]), "slice": str(c["slice"]), "o_type": c["ot"], "d_type": c["dt"],
                     "line": c.get("line") or "", "day": str(c["day"])}[b] for b in by)
        key = (c["o"], c["d"]) + dim
        rows.setdefault(key, Acc()).add(f, c)
    items = [(k, a) for k, a in rows.items() if a.v >= min_value]
    items.sort(key=lambda ka: (-ka[1].v, ka[0]))
    n = min(top, len(items))
    out_rows, zone_set = [], set()
    for k, a in items[:n]:
        zone_set.update(k[:2])
        row = {"origin": k[0], "destination": k[1]}
        for i, b in enumerate(by):
            row[b] = k[2 + i]
        row.update(a.counts())
        row["value"] = _rnd(a.v, f.dec())
        row["share"] = round(_share(a.v, total.v), 5)
        row["share_of_origin"] = round(_share(a.v, out_tot.get(k[0], 0.0)), 5)
        if "class" not in by and a.dominant():
            row["dominant_mode"] = a.dominant()
        out_rows.append(row)
    zones = [dict(ds.zone_obj(z), **{"out": _rnd(out_tot.get(z, 0.0), f.dec()), "in": _rnd(in_tot.get(z, 0.0), f.dec()), "internal": _rnd(int_tot.get(z, 0.0), f.dec())}) for z in sorted(zone_set)]
    return {"request": f.request(), "by": by, "totals": dict(total.counts(), value=_rnd(total.v, f.dec()), rows_total=len(rows)),
            "modes": {k: _rnd(v, f.dec()) for k, v in total.cls.items() if v > 0}, "rows": out_rows, "truncated": len(items) > n, "rows_returned": n, "zones": zones, "notes": []}


# ---------------------------------------------------------------------------------------------------------------------------------------------------- od_spider
class _Radar:
    def __init__(self):
        self.out = self.in_ = self.internal = 0.0
        self.cls = {"out": {}, "in": {}}
        self.grp = {"out": {}, "in": {}}
        self.slc = {"out": [0.0] * SLICES, "in": [0.0] * SLICES}
        self.typ = {"out": {}, "in": {}}
        self.comp = {"out": [0.0] * 8, "in": [0.0] * 8}
        self.comp_n = {"out": 0.0, "in": 0.0}


def _radar_add(ra: _Radar, side: str, c: dict, v: float, bearing: float | None):
    if side == "out":
        ra.out += v
    else:
        ra.in_ += v
    ra.cls[side][c["cls"]] = ra.cls[side].get(c["cls"], 0.0) + v
    g = purpose_group(c["purpose"])
    ra.grp[side][g] = ra.grp[side].get(g, 0.0) + v
    ra.slc[side][c["slice"]] += v
    ax = type_axis(c["ot"] if side == "out" else c["dt"])
    ra.typ[side][ax] = ra.typ[side].get(ax, 0.0) + v
    if bearing is not None:
        ra.comp[side][compass_sector(bearing)] += v
        ra.comp_n[side] += v


def _axis(labels, out_v, out_total, in_v, in_total, dec, drop_empty=False) -> dict:
    idx = [i for i in range(len(labels)) if not drop_empty or out_v[i] > 0 or in_v[i] > 0]
    return {"labels": [labels[i] for i in idx], "out": [round(_share(out_v[i], out_total), 4) for i in idx], "in": [round(_share(in_v[i], in_total), 4) for i in idx],
            "out_n": [_rnd(out_v[i], dec) for i in idx], "in_n": [_rnd(in_v[i], dec) for i in idx]}


def _radar_body(zone: str, ra: _Radar, f: Filter) -> dict:
    dec = f.dec()
    vec = lambda d, keys: [d.get(k, 0.0) for k in keys]
    return {"zone": zone, "measure": f.measure, "out_total": _rnd(ra.out, dec), "in_total": _rnd(ra.in_, dec), "internal": _rnd(ra.internal, dec),
            "self_containment_out": round(_share(ra.internal, ra.out), 4), "self_containment_in": round(_share(ra.internal, ra.in_), 4),
            "axes": {"modes": _axis(CLASSES, vec(ra.cls["out"], CLASSES), ra.out, vec(ra.cls["in"], CLASSES), ra.in_, dec, True),
                     "purposes": _axis(PURPOSE_GROUPS, vec(ra.grp["out"], PURPOSE_GROUPS), ra.out, vec(ra.grp["in"], PURPOSE_GROUPS), ra.in_, dec),
                     "time_of_day": _axis([slice_label(i) for i in range(SLICES)], ra.slc["out"], ra.out, ra.slc["in"], ra.in_, dec),
                     "compass": _axis(COMPASS, ra.comp["out"], ra.comp_n["out"], ra.comp["in"], ra.comp_n["in"], dec),
                     "typology": _axis(TYPE_AXES, vec(ra.typ["out"], TYPE_AXES), ra.out, vec(ra.typ["in"], TYPE_AXES), ra.in_, dec)}}


def _modes_obj(cls: dict, total: float, share: bool, dec: int) -> dict:
    return {k: (round(_share(v, total), 4) if share else _rnd(v, dec)) for k, v in cls.items() if v > 0}


def _partners(ds: Dataset, partners: dict, centre_total: Acc, top_n: int, centre: str, f: Filter) -> list[dict]:
    items = sorted(partners.items(), key=lambda kv: (-kv[1].v, kv[0]))
    dec = f.dec()
    cp = ds.pos(centre)
    rows = []
    for name, a in items[:top_n]:
        row = dict(ds.zone_obj(name), **a.counts())
        row["value"] = _rnd(a.v, dec)
        row["share_of_total"] = round(_share(a.v, centre_total.v), 5)
        if a.dominant():
            row["dominant_mode"] = a.dominant()
        row["modes"] = _modes_obj(a.cls, a.v, False, dec)
        row["mode_share"] = _modes_obj(a.cls, a.v, True, dec)
        row["purpose_groups"] = {g: _rnd(v, dec) for g, v in a.grp.items() if v > 0}
        pp = ds.pos(name)
        if cp and pp:
            row["distance_m"] = _rnd(math.hypot(pp[0] - cp[0], pp[1] - cp[1]), 0)
            row["bearing_deg"] = round(_bearing(cp[0], cp[1], pp[0], pp[1]), 1)
        rows.append(row)
    rest = items[top_n:]
    if rest:
        rv = sum(a.v for _, a in rest)
        rows.append({"zone": "(others)", "kind": "others", "zones": len(rest), "trips": _rnd(sum(a.n for _, a in rest), 0), "est": _rnd(sum(a.est for _, a in rest), 1),
                     "pax": _rnd(sum(a.pax for _, a in rest), 0), "value": _rnd(rv, dec), "share_of_total": round(_share(rv, centre_total.v), 5)})
    return rows


def spider_body(ds: Dataset, f: Filter, zone: str, direction: str = "both", top_n: int = 10, radar: str = "centre") -> dict:
    if direction not in ("out", "in", "both"):
        raise OdError("direction must be one of out, in, both")
    if radar not in ("none", "centre", "center", "top", "all"):
        raise OdError("radar must be one of none, centre, top, all")
    names = {c["o"] for c in ds.cells if c["day"] in f.days} | {c["d"] for c in ds.cells if c["day"] in f.days}
    centre = next((n for n in sorted(names) if n.lower() == zone.lower()), None)
    found = centre is not None
    similar = [] if found else [n for n in sorted(names) if zone.lower() in n.lower() or n.lower() in zone.lower()][:8]
    if not found:
        centre = zone
    out_p: dict = {}
    in_p: dict = {}
    c_out, c_in, c_self = Acc(), Acc(), Acc()
    radars: dict = {}
    grand = 0.0
    radar_all = radar in ("top", "all")
    for c in ds.select(f):
        v = f.value(c)
        grand += v
        oc, dc = c["o"].lower() == centre.lower(), c["d"].lower() == centre.lower()
        if oc:
            c_out.add(f, c)
            if dc:
                c_self.add(f, c)
            else:
                out_p.setdefault(c["d"], Acc()).add(f, c)
        if dc:
            c_in.add(f, c)
            if not oc:
                in_p.setdefault(c["o"], Acc()).add(f, c)
        if radar != "none" and (radar_all or oc or dc):
            for zone_name, side, other in ((c["o"], "out", c["d"]), (c["d"], "in", c["o"])):
                if not (radar_all or zone_name == centre):
                    continue
                ra = radars.setdefault(zone_name, _Radar())
                bearing = None
                if zone_name != other:
                    zp, op = ds.pos(zone_name), ds.pos(other)
                    if zp and op and zp != op:
                        bearing = _bearing(zp[0], zp[1], op[0], op[1])
                else:
                    ra.internal += v if side == "out" else 0.0
                _radar_add(ra, side, c, v, bearing)
    dec = f.dec()
    body = {"request": f.request(), "zone": centre, "found": found, "direction": direction, "top_n": top_n,
            "centre": dict(ds.zone_obj(centre), total_out=_rnd(c_out.v, dec), total_in=_rnd(c_in.v, dec), internal=_rnd(c_self.v, dec),
                           self_containment_out=round(_share(c_self.v, c_out.v), 4), self_containment_in=round(_share(c_self.v, c_in.v), 4),
                           trips_out=_rnd(c_out.n, 0), trips_in=_rnd(c_in.n, 0), est_out=_rnd(c_out.est, 1), est_in=_rnd(c_in.est, 1),
                           share_of_city_out=round(_share(c_out.v, grand), 5), share_of_city_in=round(_share(c_in.v, grand), 5),
                           modes_out=_modes_obj(c_out.cls, c_out.v, False, dec), modes_in=_modes_obj(c_in.cls, c_in.v, False, dec)),
            "city_total": _rnd(grand, dec)}
    if not found:
        body["similar"] = similar
    if direction in ("out", "both"):
        body["out"] = _partners(ds, out_p, c_out, top_n, centre, f)
    if direction in ("in", "both"):
        body["in"] = _partners(ds, in_p, c_in, top_n, centre, f)
    if radar != "none":
        order = [centre]
        if radar == "top":
            for p in (out_p, in_p):
                order += [n for n, _ in sorted(p.items(), key=lambda kv: -kv[1].v)[:top_n] if n not in order]
        elif radar == "all":
            order += [n for n in sorted(radars) if n not in order]
        body["radar"] = {n: _radar_body(n, radars[n], f) for n in order if n in radars}
    body["notes"] = []
    return body


# ---------------------------------------------------------------------------------------------------------------------------------------------------- od_compare
def compare_body(ds: Dataset, fa: Filter, fb: Filter, top: int = 50, sort: str = "delta", per_day: bool = True, min_value: float = 0.0, zones_top: int = 10) -> dict:
    if sort not in ("delta", "share", "a", "b"):
        raise OdError("sort must be one of delta, share, a, b")

    def collect(f: Filter):
        pairs: dict = {}
        zo: dict = {}
        zi: dict = {}
        total = Acc()
        for c in ds.select(f):
            pairs.setdefault((c["o"], c["d"]), Acc()).add(f, c)
            total.add(f, c)
            v = f.value(c)
            zo[c["o"]] = zo.get(c["o"], 0.0) + v
            zi[c["d"]] = zi.get(c["d"], 0.0) + v
        return pairs, zo, zi, total

    pa, zoa, zia, ta_acc = collect(fa)
    pb, zob, zib, tb_acc = collect(fb)
    da = max(1, len(fa.days)) if per_day else 1
    db = max(1, len(fb.days)) if per_day else 1
    ta, tb = ta_acc.v / da, tb_acc.v / db
    dec = 1 if (fa.dec() == 0 and per_day) else fa.dec()
    rows = []
    for key in set(pa) | set(pb):
        va = pa[key].v / da if key in pa else 0.0
        vb = pb[key].v / db if key in pb else 0.0
        if max(va, vb) >= min_value:
            rows.append((key, va, vb))
    rank = {"delta": lambda r: abs(r[2] - r[1]), "share": lambda r: abs(_share(r[2], tb) - _share(r[1], ta)), "a": lambda r: r[1], "b": lambda r: r[2]}[sort]
    rows.sort(key=lambda r: (-rank(r), r[0]))
    out_rows = []
    for key, va, vb in rows[:top]:
        out_rows.append({"origin": key[0], "destination": key[1], "a": _rnd(va, dec), "b": _rnd(vb, dec), "delta": _rnd(vb - va, dec),
                         "delta_pct": round((vb - va) / va * 100.0, 1) if va > 0 else None, "share_a": round(_share(va, ta), 5), "share_b": round(_share(vb, tb), 5),
                         "share_delta_pp": round((_share(vb, tb) - _share(va, ta)) * 100.0, 3)})
    mode_rows = []
    for cls in CLASSES:
        va, vb = ta_acc.cls.get(cls, 0.0) / da, tb_acc.cls.get(cls, 0.0) / db
        if va > 0 or vb > 0:
            mode_rows.append({"class": cls, "a": _rnd(va, dec), "b": _rnd(vb, dec), "share_a": round(_share(va, ta), 5), "share_b": round(_share(vb, tb), 5),
                              "shift_pp": round((_share(vb, tb) - _share(va, ta)) * 100.0, 3)})
    zrows = []
    for z in set(zoa) | set(zia) | set(zob) | set(zib):
        za = (zoa.get(z, 0.0) + zia.get(z, 0.0)) / da
        zb = (zob.get(z, 0.0) + zib.get(z, 0.0)) / db
        zrows.append((z, za, zb))
    zrows.sort(key=lambda r: (-(r[2] - r[1]), r[0]))

    def zrow(r):
        z, za, zb = r
        return dict(ds.zone_obj(z), a=_rnd(za, dec), b=_rnd(zb, dec), delta=_rnd(zb - za, dec), delta_pct=round((zb - za) / za * 100.0, 1) if za > 0 else None,
                    share_a=round(_share(za, ta * 2), 5), share_b=round(_share(zb, tb * 2), 5))

    return {"a": {"request": fa.request(), "days_with_data": len(fa.days), "total": _rnd(ta, dec), "total_raw": _rnd(ta_acc.v, fa.dec())},
            "b": {"request": fb.request(), "days_with_data": len(fb.days), "total": _rnd(tb, dec), "total_raw": _rnd(tb_acc.v, fb.dec())},
            "measure": fa.measure, "per_day": per_day, "sort": sort, "overlapping_days": bool(set(fa.days) & set(fb.days)),
            "total_delta": _rnd(tb - ta, dec), "total_delta_pct": round((tb - ta) / ta * 100.0, 2) if ta > 0 else None,
            "rows": out_rows, "rows_total": len(rows), "truncated": len(rows) > len(out_rows), "mode_share": mode_rows,
            "zones": {"gained": [zrow(r) for r in zrows[:zones_top] if r[2] - r[1] > 0], "lost": [zrow(r) for r in reversed(zrows[-zones_top:]) if r[2] - r[1] < 0]}, "notes": []}
