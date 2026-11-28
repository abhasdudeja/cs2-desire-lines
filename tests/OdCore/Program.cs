using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using CS2Od;

// Game-free self test of the OD module: compiles src/CS2Od/Od/*.cs (except the ECS side) and exercises zones, typology, JSON, the day store (save, reload,
// retention, atomic write), the recorder core (dedupe, weights, day rollover) and the five analyses on a synthetic city. Prints one line per failure and
// "OD OK <n>" at the end, exit code 1 on any failure. Run by tests/test_od_store_csharp.py.
internal static partial class Program
{
    private static int _checks, _fails;

    private static void Check(bool ok, string what)
    {
        _checks++;
        if (!ok)
        {
            _fails++;
            if (_fails <= 60)
                Console.WriteLine("FAIL: " + what);
        }
    }

    private static void Near(double got, double want, string what, double tol = 1e-6)
    {
        Check(Math.Abs(got - want) <= tol * Math.Max(1.0, Math.Abs(want)), what + ": got " + got.ToString("R", CultureInfo.InvariantCulture) + " want " + want.ToString("R", CultureInfo.InvariantCulture));
    }

    private static object J(string text) => OdJsonReader.Parse(text);
    private static object G(object o, params string[] path)
    {
        foreach (string p in path)
        {
            if (int.TryParse(p, out int idx) && o is List<object> l)
                o = idx < l.Count ? l[idx] : null;
            else
                o = OdJsonReader.Get(o, p);
        }
        return o;
    }

    private static double D(object o, params string[] path) => OdJsonReader.D(G(o, path));
    private static string S(object o, params string[] path) => OdJsonReader.S(G(o, path));
    private static int Count(object o, params string[] path) => G(o, path) is List<object> l ? l.Count : -1;

    private static OdTrip T(long id, string cls, string purpose, string o, string d, string ot, string dt, string line = "", double dur = 0, int pax = 0)
    {
        return new OdTrip
        {
            Id = id, Class = cls, Purpose = purpose, OriginZone = o, DestZone = d, OriginType = ot, DestType = dt, Line = line, DurationFrames = dur, Pax = pax,
            OriginX = o == "A" ? 500 : o == "B" ? 2500 : 0, OriginZ = 500, DestX = d == "A" ? 500 : d == "B" ? 2500 : 0, DestZ = 500, HasOriginPos = true, HasDestPos = true,
        };
    }

    private static long _id;

    private static void Many(OdRecorderCore core, int n, string cls, string purpose, string o, string d, string ot, string dt, string line = "", double dur = 0, int pax = 0)
    {
        for (int i = 0; i < n; i++)
        {
            OdTrip t = T(++_id, cls, purpose, o, d, ot, dt, line, dur, pax);
            core.NoteMover(OdConst.ClassIndex(cls));
            core.Observe(ref t);
        }
    }

    private static OdZoneMap Zones()
    {
        var m = new OdZoneMap();
        m.Add("A", new float[] { 0, 1000, 1000, 0 }, new float[] { 0, 0, 1000, 1000 });
        m.Add("B", new float[] { 2000, 3000, 3000, 2000 }, new float[] { 0, 0, 1000, 1000 });
        m.Add("Big", new float[] { -5000, 5000, 5000, -5000 }, new float[] { -5000, -5000, 5000, 5000 });
        return m;
    }

    private static void Cycle(OdRecorderCore core, long frame, double hour, int day, Action fill)
    {
        core.BeginCycle(frame, hour, day, Zones());
        fill();
        core.EndCycle(1.5, 0.9, 3, 16);
    }

    private static int Main(string[] args)
    {
        if (args.Length >= 2 && args[0] == "--parity")
            return Parity(args[1]);
        string root = Path.Combine(Path.GetTempPath(), "od_selftest_" + Guid.NewGuid().ToString("N"));
        try
        {
            JsonTests();
            ZoneTests();
            TypologyTests();
            FilterTests(root);
            StoreAndQueryTests(Path.Combine(root, "main"));
            WeightTests(Path.Combine(root, "weights"));
            PendingTests(Path.Combine(root, "pending"));
            SettingsTests(Path.Combine(root, "settings"));
            CityIdentityTests();
            PlannerTests();
            IdSetTests();
            CityLayoutTests(Path.Combine(root, "cities"));
            BranchTests(Path.Combine(root, "branches"));
            CityRetentionTests(Path.Combine(root, "retention"));
            CityApiTests(Path.Combine(root, "api"));
            MaxDiskSettingsTests();
            ClearAllCitiesTests(Path.Combine(root, "clearall"));
            ScaleTests(Path.Combine(root, "scale"));
        }
        finally
        {
            try { Directory.Delete(root, true); } catch (IOException) { }
        }
        Console.WriteLine(_fails == 0 ? "OD OK " + _checks : "OD FAILED " + _fails + " of " + _checks);
        return _fails == 0 ? 0 : 1;
    }

    // ------------------------------------------------------------------------------------------------------------------------ json
    private static void JsonTests()
    {
        var w = new OdJsonWriter();
        w.Obj().P("a", 1).P("s", "x\"y\\z\n").P("n", 1.23456, 2).P("nan", double.NaN, 1).P("t", true);
        w.Key("arr").Arr().Int(1).Str("b").Null().Obj().P("k", "v").EndObj().EndArr();
        w.Key("e").Obj().EndObj().EndObj();
        object o = J(w.ToString());
        Check(D(o, "a") == 1, "json int");
        Check(S(o, "s") == "x\"y\\z\n", "json string escapes");
        Near(D(o, "n"), 1.23, "json rounded decimals");
        Check(G(o, "nan") == null, "json NaN is null");
        Check(OdJsonReader.B(G(o, "t")), "json bool");
        Check(Count(o, "arr") == 4 && S(o, "arr", "3", "k") == "v", "json nested");
        Check(OdJsonWriter.FormatNumber(2.50, 2) == "2.5" && OdJsonWriter.FormatNumber(-0.0001, 2) == "0" && OdJsonWriter.FormatNumber(7, 0) == "7", "number formats");
        bool threw = false;
        try { OdJsonReader.Parse("{\"a\":"); } catch (FormatException) { threw = true; }
        Check(threw, "json parse error");
    }

    // ------------------------------------------------------------------------------------------------------------------------ zones
    private static void ZoneTests()
    {
        OdZoneMap m = Zones();
        Check(m.Locate(500, 500) == "A", "point in A: the smallest containing outline wins over Big");
        Check(m.Locate(2500, 500) == "B", "point in B");
        Check(m.Locate(1500, 500) == "Big", "between A and B only Big contains it");
        Check(m.Locate(9000, 9000) == "cell_18_18", "outside every outline: 500 m cell label " + m.Locate(9000, 9000));
        Check(m.Locate(-1260, 740) == "Big", "negative coordinates inside Big");
        Check(OdZoneMap.CellLabel(-1260, 740) == "cell_-3_1", "cell label rounds: " + OdZoneMap.CellLabel(-1260, 740));
        Check(OdZoneMap.TryCellCentre("cell_-3_1", out double cx, out double cz) && cx == -1500 && cz == 500, "cell centre");
        Check(!OdZoneMap.TryCellCentre("A", out _, out _), "a district is not a cell");
        OdZoneMap.Zone a = m.Find("A");
        Near(a.Cx, 500, "centroid x"); Near(a.Cz, 500, "centroid z"); Near(a.Area, 1000000, "area");
        var l = new OdZoneMap();
        l.Add("L", new float[] { 0, 2, 2, 1, 1, 0 }, new float[] { 0, 0, 1, 1, 2, 2 });
        Check(l.Locate(0.5f, 1.5f) == "L" && l.Locate(1.5f, 1.5f) != "L", "concave polygon test");
        var two = new OdZoneMap();
        two.Add("P", new float[] { 0, 1, 1, 0 }, new float[] { 0, 0, 1, 1 });
        two.Add("P", new float[] { 10, 11, 11, 10 }, new float[] { 0, 0, 1, 1 });
        Check(two.Count == 1 && two.Locate(10.5f, 0.5f) == "P", "a district of two parts is one zone");
        Near(two.Find("P").Cx, 5.5, "two-part centroid");
    }

    // ------------------------------------------------------------------------------------------------------------------------ typology
    private static void TypologyTests()
    {
        string[,] cases =
        {
            { "NA Residential Low", "Residential", "0", null, "res_low" },
            { "NA Residential Low Waterfront", "Residential", "0", null, "res_low" },
            { "NA Residential Medium Row", "Residential", "0", null, "res_row" },
            { "EU Residential Medium Row", "Residential", "0", null, "res_row" },
            { "NA Residential Medium", "Residential", "0", null, "res_medium" },
            { "NA Residential High", "Residential", "0", null, "res_high" },
            { "NA Residential Mixed", "Residential", "0", null, "res_mixed" },
            { "NA Commercial High", "Commercial", "0", null, "commercial" },
            { "NA Industrial", "Industrial", "0", null, "industrial" },
            { "NA Office High", "Commercial", "1", null, "office" },
            { "NA Office Low", null, "0", null, "office" },
            { null, "Residential", "0", null, "res_other" },
            { null, null, "0", "Apartment Block 3", "res_other" },
            { null, null, "0", "Warehouse 02", "industrial" },
            { null, null, "0", "SomethingElse", "other" },
        };
        for (int i = 0; i < cases.GetLength(0); i++)
        {
            string got = OdTypology.FromNames(cases[i, 0], cases[i, 1], cases[i, 2] == "1", cases[i, 3]);
            Check(got == cases[i, 4], "typology " + cases[i, 0] + "/" + cases[i, 3] + ": got " + got + " want " + cases[i, 4]);
        }
        Check(OdTypology.Matches("res_low", "res") && !OdTypology.Matches("commercial", "res") && OdTypology.Matches("office", "office"), "typology group filter");
        Check(OdConst.TypeAxisOf("transit_stop") == Array.IndexOf(OdConst.TypeAxes, "transit") && OdConst.TypeAxisOf("?") == Array.IndexOf(OdConst.TypeAxes, "other"), "type axes fold");
        Check(OdConst.CompassSector(0) == 0 && OdConst.CompassSector(44) == 1 && OdConst.CompassSector(180) == 4 && OdConst.CompassSector(-10) == 0 && OdConst.CompassSector(350) == 0, "compass sectors");
        Check(OdClock.SliceOf(0.5) == 0 && OdClock.SliceOf(23.9) == 11 && OdClock.SliceOf(13.0) == 6 && OdClock.SliceLabel(6) == "12-14", "slices");
    }

    // ------------------------------------------------------------------------------------------------------------------------ filter parsing
    private static void FilterTests(string root)
    {
        var store = new OdStore(Path.Combine(root, "f"));
        var d = store.Get(5, true);
        d.Zones.Id("A");
        store.Get(6, true);
        store.Get(7, true);
        Dictionary<string, string> q(params string[] kv)
        {
            var dd = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < kv.Length; i += 2) dd[kv[i]] = kv[i + 1];
            return dd;
        }
        OdFilter f = OdFilter.Parse(q(), store);
        Check(f.Days.Count == 1 && f.Days[0] == 7, "default day is the latest");
        f = OdFilter.Parse(q("day", "5-7"), store);
        Check(f.Days.Count == 3, "day range");
        f = OdFilter.Parse(q("day", "latest-1"), store);
        Check(f.Days.Count == 1 && f.Days[0] == 6, "latest-1");
        f = OdFilter.Parse(q("day", "3-5"), store);
        Check(f.Days.Count == 1 && f.MissingDays.Count == 2, "missing days are reported");
        f = OdFilter.Parse(q("day", "all", "slice", "3-5", "class", "car,bus", "purpose", "work", "o_type", "res", "line", "Bus 5", "measure", "est"), store);
        Check(f.Days.Count == 3 && f.SliceFrom == 3 && f.SliceTo == 5 && f.Classes.Contains("bus") && f.Measure == "est" && f.PurposeOk("going_to_work") && !f.PurposeOk("shopping"), "full filter");
        Check(f.LineOk("Bus 5+Tram 2") && !f.LineOk("Bus 6") && !f.LineOk(null), "line filter");
        string[][] bad =
        {
            new[] { "day", "x" }, new[] { "slice", "12" }, new[] { "slice", "5-2" }, new[] { "class", "boat" }, new[] { "measure", "foo" }, new[] { "o_type", "zzz" }, new[] { "day", "latest-q" },
        };
        foreach (string[] kv in bad)
        {
            bool threw = false;
            try { OdFilter.Parse(q(kv), store); } catch (OdBadRequest) { threw = true; }
            Check(threw, "bad parameter " + kv[0] + "=" + kv[1] + " is a bad request");
        }
        Check(OdSettings.ParseClasses("car, bus").Length == 2 && OdSettings.ParseClasses("all").Length == OdConst.AllClasses.Length, "class list");
    }

    // ------------------------------------------------------------------------------------------------------------------------ store + analyses
    private static void StoreAndQueryTests(string dir)
    {
        var store = new OdStore(dir);
        var core = new OdRecorderCore(store);
        var svc = new OdService(store, core);
        svc.CityActive = true;
        core.Settings.Enabled = true;
        core.Settings.IntervalMin = 20;
        core.Settings.KeepDays = 3;

        // ---- day 10: two cycles, slice 3 (06-08h) and slice 8 (16-18h)
        Cycle(core, 1000, 6.5, 10, () =>
        {
            Many(core, 100, "pedestrian", "going_to_work", "A", "B", "res_low", "office");
            Many(core, 50, "car", "going_to_work", "A", "B", "res_low", "office");
            Many(core, 30, "bus", "transit_service", "A", "B", "transit_stop", "transit_stop", "Bus 5", pax: 20);
            Many(core, 20, "pedestrian", "shopping", "A", "A", "res_medium", "commercial");
            Many(core, 10, "car", "going_home", "outside", "A", "outside", "res_low");
        });
        // duplicates in a later cycle of the same day are not counted again
        Check(core.Current.Trips == 210, "day 10 trips after cycle 1: " + core.Current.Trips);
        long idBefore = _id;
        core.BeginCycle(2000, 16.5, 10, Zones());
        for (long id = 1; id <= 40; id++)
        {
            OdTrip dup = T(id, "pedestrian", "going_to_work", "A", "B", "res_low", "office");
            Check(!core.Observe(ref dup), "an identity seen before is a duplicate");
        }
        Many(core, 40, "pedestrian", "going_home", "B", "A", "office", "res_low");
        core.EndCycle(2.0, 1.0, 4, 16);
        Check(core.Current.Trips == 250 && core.Last.Duplicates == 40 && core.Last.Counted == 40, "dedupe counts: trips " + core.Current.Trips + " dups " + core.Last.Duplicates);
        Check(core.Current.Cycles == 2 && core.Current.SliceCycles[3] == 1 && core.Current.SliceCycles[8] == 1, "cycles per slice");

        // ---- day 11 (rolls day 10 over: closed, written)
        Cycle(core, 300000, 6.5, 11, () =>
        {
            Many(core, 150, "pedestrian", "going_to_work", "A", "B", "res_low", "office");
            Many(core, 20, "car", "going_to_work", "A", "B", "res_low", "office");
            Many(core, 30, "pedestrian", "going_to_work", "A", "cell_3_3", "res_low", "industrial");
        });
        core.Flush(true);
        while (store.WriteInFlight) System.Threading.Thread.Sleep(10);
        Check(store.Has(10) && store.Has(11), "both days known");
        Check(File.Exists(Path.Combine(dir, OdStore.FileName(10))) && File.Exists(Path.Combine(dir, OdStore.FileName(11))), "day files written");
        Check(Directory.GetFiles(dir, "*.tmp").Length == 0, "no temp files left (atomic write)");
        while (store.WriteInFlight) System.Threading.Thread.Sleep(10);

        // ---- reload from disk into a fresh store: identical numbers
        var store2 = new OdStore(dir);
        store2.ScanIndex();
        var core2 = new OdRecorderCore(store2);
        core2.LoadSettings();
        Check(core2.Settings.Enabled && core2.Settings.KeepDays == 3 || !File.Exists(Path.Combine(dir, OdRecorderCore.SettingsFile)), "settings reload (or none saved)");
        List<OdDayInfo> days = store2.Days();
        Check(days.Count == 2 && days[0].Day == 10 && days[0].Trips == 250 && days[0].Closed && !days[1].Closed && days[1].Trips == 200, "index from the headers: " + days.Count);
        OdDay r10 = store2.Get(10, false);
        OdDay o10 = store.Get(10, false);
        Check(r10 != null && r10.Cells.Count == o10.Cells.Count && r10.Trips == o10.Trips, "cells survive a reload");
        bool same = true;
        foreach (var kv in o10.Cells)
        {
            // ids are reproduced exactly, so the packed keys equal
            if (!r10.Cells.TryGetValue(kv.Key, out OdCell c) || c.N != kv.Value.N || c.Pax != kv.Value.Pax || Math.Abs(c.Est - kv.Value.Est) > 0.01f) same = false;
        }
        Check(same, "every cell equal after the reload");
        Check(r10.Zones.Names.Count == o10.Zones.Names.Count && r10.ZoneCentre(r10.Zones.Find("A"), out double ax, out double az) && Math.Abs(ax - 500) < 0.1, "zone centres survive a reload");

        var svc2 = new OdService(store2, core2) { CityActive = true };
        // the reloaded service answers like the original one
        string m1 = svc.Matrix(OdService.Query(new Dictionary<string, string> { { "day", "10" } }));
        string m2 = svc2.Matrix(OdService.Query(new Dictionary<string, string> { { "day", "10" } }));
        Check(Strip(m1) == Strip(m2), "od_matrix is identical after a reload");

        // ---- od_days
        object days1 = J(svc.Days(OdService.Query(null)));
        Check(Count(days1, "days") == 2 && D(days1, "days", "0", "day") == 10 && D(days1, "days", "0", "trips") == 250, "od_days rows");
        Check(OdJsonReader.B(G(days1, "days", "0", "closed")) && !OdJsonReader.B(G(days1, "days", "1", "closed")), "od_days closed flags");
        Near(D(days1, "days", "0", "by_class", "pedestrian", "trips"), 100 + 20 + 40, "od_days by_class pedestrian");

        // ---- od_matrix
        object mx = J(m1);
        Near(D(mx, "totals", "trips"), 250, "matrix total trips");
        Check(S(mx, "rows", "0", "origin") == "A" && S(mx, "rows", "0", "destination") == "B" && D(mx, "rows", "0", "trips") == 180, "A->B row 180 trips");
        Check(S(mx, "rows", "0", "dominant_mode") == "pedestrian", "dominant mode of A->B");
        Near(D(mx, "rows", "0", "share"), 180.0 / 250.0, "share of the total", 1e-4);
        Near(D(mx, "modes", "pedestrian"), 160, "mode totals");
        Check(Count(mx, "zones") >= 3, "zones listed with positions");
        Check(Math.Abs(D(mx, "zones", "0", "x") - 500) < 1 || S(mx, "zones", "0", "zone") != "A", "zone x is the centroid");
        object mc = J(svc.Matrix(OdService.Query(new Dictionary<string, string> { { "day", "10" }, { "class", "car" } })));
        Near(D(mc, "totals", "trips"), 60, "class filter car: 50 + 10");
        object ms = J(svc.Matrix(OdService.Query(new Dictionary<string, string> { { "day", "10" }, { "slice", "8" } })));
        Near(D(ms, "totals", "trips"), 40, "slice filter 8: the 40 trips of the second cycle");
        object mt = J(svc.Matrix(OdService.Query(new Dictionary<string, string> { { "day", "10" }, { "o_type", "res" }, { "d_type", "office" } })));
        Near(D(mt, "totals", "trips"), 150, "typology filter res -> office");
        object mb = J(svc.Matrix(OdService.Query(new Dictionary<string, string> { { "day", "10" }, { "by", "class,purpose_group" }, { "origin", "A" }, { "dest", "B" } })));
        Check(Count(mb, "rows") == 3, "by class+purpose group: ped/car/bus rows A->B, got " + Count(mb, "rows"));
        object ml = J(svc.Matrix(OdService.Query(new Dictionary<string, string> { { "day", "10" }, { "line", "bus 5" } })));
        Near(D(ml, "totals", "trips"), 30, "line filter");
        Near(D(ml, "totals", "pax"), 600, "pax of the bus rows");
        object mtop = J(svc.Matrix(OdService.Query(new Dictionary<string, string> { { "day", "10" }, { "top", "2" } })));
        Check(Count(mtop, "rows") == 2 && OdJsonReader.B(G(mtop, "truncated")), "top cap and truncated flag");
        object mall = J(svc.Matrix(OdService.Query(new Dictionary<string, string> { { "day", "10-11" } })));
        Near(D(mall, "totals", "trips"), 450, "a day range adds the days");

        // ---- od_spider
        object sp = J(svc.Spider(OdService.Query(new Dictionary<string, string> { { "day", "10" }, { "zone", "A" }, { "top_n", "5" } })));
        Near(D(sp, "centre", "total_out"), 100 + 50 + 30 + 20, "total out of A = 200");
        Near(D(sp, "centre", "total_in"), 20 + 10 + 40, "total in to A = 70");
        Near(D(sp, "centre", "internal"), 20, "internal trips of A");
        Check(S(sp, "out", "0", "zone") == "B" && D(sp, "out", "0", "trips") == 180, "top destination of A is B");
        Near(D(sp, "out", "0", "share_of_total"), 180.0 / 200.0, "share of total out", 1e-4);
        Check(S(sp, "out", "0", "dominant_mode") == "pedestrian", "spider dominant mode");
        Near(D(sp, "out", "0", "modes", "bus"), 30, "spider mode split");
        Near(D(sp, "out", "0", "x"), 2500, "centroid x of the partner", 1e-3);
        Near(D(sp, "out", "0", "distance_m"), 2000, "distance to the partner", 1e-3);
        Near(D(sp, "out", "0", "bearing_deg"), 90, "bearing east", 1e-3);
        Check(S(sp, "in", "0", "zone") == "B" && D(sp, "in", "0", "trips") == 40, "top origin into A is B");
        Check(G(sp, "radar", "A") != null, "radar block of the centre zone");
        Near(D(sp, "radar", "A", "axes", "modes", "out", "0"), 120.0 / 200.0, "radar mode share out: pedestrians 100+20 of 200", 1e-4);
        Near(D(sp, "radar", "A", "axes", "compass", "out", "2"), 180.0 / 180.0, "radar compass: every outbound trip with a direction goes east (internal has none)", 1e-4);
        Near(D(sp, "radar", "A", "axes", "time_of_day", "out", "3"), 1.0, "radar time of day: all of day 10 outbound trips of A were seen in slice 3", 1e-4);
        Near(D(sp, "radar", "A", "self_containment_out"), 20.0 / 200.0, "self containment", 1e-4);
        object spOut = J(svc.Spider(OdService.Query(new Dictionary<string, string> { { "day", "10" }, { "zone", "A" }, { "direction", "out" }, { "top_n", "1" }, { "radar", "all" } })));
        Check(G(spOut, "in") == null && G(spOut, "out") != null, "direction=out leaves the in list out");
        Check(Count(spOut, "out") == 2 && S(spOut, "out", "1", "zone") == "(others)" || Count(spOut, "out") == 1, "partners beyond top_n fold into (others)");
        Check(G(spOut, "radar", "B") != null, "radar=all gives the partner zones too");
        object nowhere = J(svc.Spider(OdService.Query(new Dictionary<string, string> { { "day", "10" }, { "zone", "Heath" } })));
        Check(!OdJsonReader.B(G(nowhere, "found")) && D(nowhere, "centre", "total_out") == 0, "an unknown zone is answered with found=false and zero totals");
        object similarZone = J(svc.Spider(OdService.Query(new Dictionary<string, string> { { "day", "10" }, { "zone", "outsid" } })));
        Check(Count(similarZone, "similar") == 1 && S(similarZone, "similar", "0") == "outside", "similar zone names are listed");
        bool bad = false;
        try { svc.Spider(OdService.Query(new Dictionary<string, string> { { "day", "10" } })); } catch (OdBadRequest) { bad = true; }
        Check(bad, "zone is required");

        // ---- od_compare: day 10 vs day 11, slice-matched (slice 3 only)
        object cmp = J(svc.Compare(OdService.Query(new Dictionary<string, string> { { "day_a", "10" }, { "day_b", "11" }, { "slice", "3" } })));
        Near(D(cmp, "a", "total"), 210, "compare A total slice 3 (the first cycle)");
        Near(D(cmp, "b", "total"), 200, "compare B total");
        Check(S(cmp, "rows", "0", "origin") == "A", "compare rows");
        double abDelta = 0;
        for (int i = 0; i < Count(cmp, "rows"); i++)
            if (S(cmp, "rows", i.ToString(), "origin") == "A" && S(cmp, "rows", i.ToString(), "destination") == "B")
                abDelta = D(cmp, "rows", i.ToString(), "delta");
        Near(abDelta, (150 + 20) - 180, "A->B delta (170 - 180)");
        Near(D(cmp, "total_delta"), -10, "total delta");
        bool carFound = false;
        for (int i = 0; i < Count(cmp, "mode_share"); i++)
            if (S(cmp, "mode_share", i.ToString(), "class") == "car")
            {
                carFound = true;
                Near(D(cmp, "mode_share", i.ToString(), "a"), 60, "car trips A (50 + 10)");
                Near(D(cmp, "mode_share", i.ToString(), "b"), 20, "car trips B");
                Near(D(cmp, "mode_share", i.ToString(), "shift_pp"), (20.0 / 200 - 60.0 / 210) * 100, "car share shift in percentage points", 1e-3);
            }
        Check(carFound, "mode share rows");
        Check(Count(cmp, "zones", "gained") >= 1 && S(cmp, "zones", "gained", "0", "zone") == "cell_3_3", "zones gained: the new cell destination");
        Check(Count(cmp, "zones", "lost") >= 1, "zones lost");
        object cmpTotal = J(svc.Compare(OdService.Query(new Dictionary<string, string> { { "day_a", "10" }, { "day_b", "10-11" }, { "per_day", "0" } })));
        Near(D(cmpTotal, "b", "total"), 450, "per_day=0 sums the days");
        object cmpPer = J(svc.Compare(OdService.Query(new Dictionary<string, string> { { "day_a", "10" }, { "day_b", "10-11" } })));
        Near(D(cmpPer, "b", "total"), 225, "per_day=1 averages the days");
        bad = false;
        try { svc.Compare(OdService.Query(new Dictionary<string, string> { { "day_b", "11" } })); } catch (OdBadRequest) { bad = true; }
        Check(bad, "compare needs day_a");

        // ---- od_status
        object st = J(svc.Status(OdService.Query(null)));
        Check(OdJsonReader.B(G(st, "enabled")) && D(st, "cycles_run") == 3 && D(st, "last_cycle_ms") == 1.5 && D(st, "worst_cycle_ms") == 2.0, "status cycle numbers");
        Near(D(st, "today", "trips"), 200, "status trips today = day 11");
        Check(G(st, "today", "coverage", "pedestrian") != null, "status per-class coverage");
        Check(G(st, "disk", "directory") != null && D(st, "disk", "days") == 2, "status disk block");

        // ---- the in-process API (typed OdFilter) answers exactly like the HTTP forms
        Dictionary<string, string> dq(params string[] kv)
        {
            var dd = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < kv.Length; i += 2) dd[kv[i]] = kv[i + 1];
            return dd;
        }
        OdFilter tf = svc.NewFilter("10");
        tf.Classes = new HashSet<string> { "car", "bus" };
        tf.Purposes = new HashSet<string> { "work", "transit_service" };
        tf.OTypes = new HashSet<string> { "res", "transit_stop" };
        tf.SliceFrom = 3; tf.SliceTo = 5;
        tf.TopN = 3; tf.MinValue = 5; tf.By.Add("class");
        Check(svc.Matrix(tf) == svc.Matrix(dq("day", "10", "class", "car,bus", "purpose", "work,transit_service", "o_type", "res,transit_stop", "slice", "3-5", "top", "3", "min", "5", "by", "class")),
            "typed Matrix equals the HTTP form");
        OdFilter ts = svc.NewFilter("10");
        ts.Zone = "A"; ts.Direction = "out"; ts.TopN = 1; ts.Radar = "all"; ts.Measure = "est"; ts.Origins = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "A" };
        Check(svc.Spider(ts) == svc.Spider(dq("day", "10", "zone", "A", "direction", "out", "top_n", "1", "radar", "all", "measure", "est", "origin", "A")), "typed Spider equals the HTTP form");
        OdFilter ca = svc.NewFilter("10"), cb = svc.NewFilter("11");
        ca.SliceFrom = ca.SliceTo = 3; cb.SliceFrom = cb.SliceTo = 3; ca.Sort = "share"; ca.PerDay = false; ca.TopN = 4;
        Check(svc.Compare(ca, cb) == svc.Compare(dq("day_a", "10", "day_b", "11", "slice", "3", "sort", "share", "per_day", "0", "top", "4")), "typed Compare equals the HTTP form");
        Check(svc.Days() == svc.Days(dq()) && svc.Status().Length > 10, "typed Days / Status");
        OdFilter tbad = svc.NewFilter("10");
        tbad.TopN = 99999;
        bool typedBad = false;
        try { svc.Matrix(tbad); } catch (OdBadRequest) { typedBad = true; }
        Check(typedBad, "typed filter values are validated too");
        OdFilter tlatest = svc.NewFilter();
        Check(tlatest.Days.Count == 1 && tlatest.Days[0] == 11, "NewFilter() selects the latest day");
        svc.SetEnabled(false);
        Check(!svc.RecorderEnabled && !core.Settings.Enabled, "SetEnabled(false)");
        object cfg = J(svc.Configure(new OdRecorderRequest { Enabled = true, IntervalMin = 25 }));
        Check(svc.RecorderEnabled && D(cfg, "interval_game_minutes") == 25 && Count(cfg, "applied") == 2, "Configure applies typed fields");
        bool cfgBad = false;
        try { svc.Configure(new OdRecorderRequest { Enabled = false, KeepDays = 0 }); } catch (OdBadRequest) { cfgBad = true; }
        Check(cfgBad && svc.RecorderEnabled, "a bad typed field applies nothing");
        svc.Configure(new OdRecorderRequest { IntervalMin = 20 });

        // ---- retention: keep 3 days -> day 14 pushes day 10 out
        Cycle(core, 600000, 6.5, 12, () => Many(core, 5, "car", "going_home", "A", "B", "res_low", "office"));
        Cycle(core, 900000, 6.5, 13, () => Many(core, 5, "car", "going_home", "A", "B", "res_low", "office"));
        Cycle(core, 1200000, 6.5, 14, () => Many(core, 5, "car", "going_home", "A", "B", "res_low", "office"));
        core.Flush(true);
        while (store.WriteInFlight) System.Threading.Thread.Sleep(10);
        var left = store.Days();
        Check(left.Count == 3 && left[0].Day == 12 && left[2].Day == 14, "retention keeps the newest 3 days: " + string.Join(",", left.ConvertAll(x => x.Day.ToString())));
        Check(!File.Exists(Path.Combine(dir, OdStore.FileName(10))) && !File.Exists(Path.Combine(dir, OdStore.FileName(11))), "old day files deleted");

        // ---- a day that went backwards (an older save restored) starts a new timeline (branch 2); the first timeline's day 12 is not touched (the details: BranchTests)
        core.OnReload();
        Cycle(core, 600500, 7.0, 12, () => Many(core, 3, "car", "going_home", "A", "B", "res_low", "office"));
        Check(core.Current.Day == 12 && core.Current.Branch == 2 && core.Current.Trips == 3 && !core.Current.Closed, "day 12 after going back is branch 2, counting from zero: " + core.Current.Trips);
        Check(store.Has(1, 12) && store.Has(2, 12) && File.Exists(Path.Combine(dir, OdStore.FileName(1, 12))), "the first timeline's day 12 is kept");

        // ---- the action
        object set = J(svc.Set(OdService.Query(new Dictionary<string, string> { { "enabled", "0" }, { "interval_game_minutes", "30" }, { "classes", "car,bus" }, { "keep_days", "5" } })));
        Check(!OdJsonReader.B(G(set, "enabled")) && D(set, "interval_game_minutes") == 30 && Count(set, "classes") == 2 && D(set, "keep_days") == 5, "set applies the settings");
        Check(File.Exists(Path.Combine(dir, OdRecorderCore.SettingsFile)), "settings file written");
        var core3 = new OdRecorderCore(new OdStore(dir));
        core3.LoadSettings();
        Check(!core3.Settings.Enabled && core3.Settings.IntervalMin == 30 && core3.Settings.Classes.Length == 2 && core3.Settings.KeepDays == 5, "settings survive a restart");
        string[][] badSets =
        {
            new[] { "interval_game_minutes", "1" }, new[] { "classes", "boat" }, new[] { "keep_days", "0" }, new[] { "budget_ms", "9" }, new[] { "enabled", "maybe" }, new[] { "clear_day", "12" }, new[] { "run_now", "1" },
        };
        foreach (string[] kv in badSets)
        {
            bad = false;
            try { svc.Set(OdService.Query(new Dictionary<string, string> { { kv[0], kv[1] } })); } catch (OdBadRequest) { bad = true; }
            Check(bad, "bad action parameter " + kv[0] + "=" + kv[1]);
        }
        Check(!core.Settings.Enabled && core.Settings.IntervalMin == 30, "a rejected set changes nothing");
        core.Flush(true);
        svc.Set(OdService.Query(new Dictionary<string, string> { { "clear_day", "12" }, { "confirm", "clear" } }));
        Check(!store.Has(2, 12) && !File.Exists(Path.Combine(dir, OdStore.FileName(2, 12))) && File.Exists(Path.Combine(dir, OdStore.FileName(1, 12))) && core.Current == null,
            "clear_day with confirm deletes the day of the viewed timeline and leaves the other timeline's");
    }

    // ------------------------------------------------------------------------------------------------------------------------ parity with experiments/od_model.py
    // The fixture (tests/test_od_store_csharp.py writes it) holds the cells of a synthetic city and, per case, the reply the Python model gives; the C# reply must contain every
    // key of the expected one with an equal value (numbers within a rounding step). That ties the Python mirror (the fake bridge, the census charts) to the C# arithmetic.
    private static int Parity(string path)
    {
        object fx = J(File.ReadAllText(path));
        var store = new OdStore(null);
        var core = new OdRecorderCore(store);
        var svc = new OdService(store, core) { Day = 12 };
        var zones = (Dictionary<string, object>)G(fx, "zones");
        foreach (object cell in (List<object>)G(fx, "cells"))
        {
            int day = (int)D(cell, "day");
            OdDay d = store.Get(day, true);
            d.AddCell(S(cell, "o"), S(cell, "d"), S(cell, "cls"), S(cell, "purpose"), S(cell, "ot"), S(cell, "dt"), S(cell, "line"), (int)D(cell, "slice"), (int)D(cell, "n"), (int)D(cell, "pax"), D(cell, "est"));
        }
        foreach (var dayObj in (Dictionary<string, object>)G(fx, "closed"))
            store.Get(int.Parse(dayObj.Key), false).Closed = OdJsonReader.B(dayObj.Value);
        foreach (int day in new List<int>(DaysOf(store)))
        {
            OdDay d = store.Get(day, false);
            foreach (var kv in zones)
                if (d.Zones.Find(kv.Key) >= 0)
                    d.SetPolygonCentre(kv.Key, D(kv.Value, "x"), D(kv.Value, "z"));
        }
        int cases = 0;
        foreach (object c in (List<object>)G(fx, "cases"))
        {
            var q = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in (Dictionary<string, object>)G(c, "query"))
                q[kv.Key] = kv.Value as string ?? OdConst.Inv(D(kv.Value));
            string root = S(c, "root");
            string text;
            switch (root)
            {
                case "od_days": text = svc.Days(q); break;
                case "od_matrix": text = svc.Matrix(q); break;
                case "od_spider": text = svc.Spider(q); break;
                case "od_compare": text = svc.Compare(q); break;
                default: Check(false, "unknown root " + root); continue;
            }
            Compare(G(c, "expected"), J(text), S(c, "name") + " " + root, 0);
            cases++;
        }
        Check(cases >= 10, "parity cases run: " + cases);
        Console.WriteLine(_fails == 0 ? "PARITY OK " + _checks : "PARITY FAILED " + _fails + " of " + _checks);
        return _fails == 0 ? 0 : 1;
    }

    private static IEnumerable<int> DaysOf(OdStore store)
    {
        foreach (OdDayInfo i in store.Days())
            yield return i.Day;
    }

    private static void Compare(object want, object got, string where, int depth)
    {
        if (_fails > 40)
            return;
        if (want is Dictionary<string, object> wd)
        {
            if (!(got is Dictionary<string, object> gd)) { Check(false, where + ": expected an object, got " + (got ?? "null")); return; }
            foreach (var kv in wd)
            {
                if (kv.Key == "notes" || kv.Key == "frame" || kv.Key == "game_day" || kv.Key == "directory" || kv.Key == "request")
                    continue;
                if (!gd.TryGetValue(kv.Key, out object g)) { Check(false, where + "." + kv.Key + " is missing"); continue; }
                Compare(kv.Value, g, where + "." + kv.Key, depth + 1);
            }
        }
        else if (want is List<object> wl)
        {
            if (!(got is List<object> gl)) { Check(false, where + ": expected a list"); return; }
            Check(gl.Count == wl.Count, where + ": list length got " + gl.Count + " want " + wl.Count);
            for (int i = 0; i < Math.Min(wl.Count, gl.Count); i++)
                Compare(wl[i], gl[i], where + "[" + i + "]", depth + 1);
        }
        else if (want is double wv)
        {
            Check(got is double gv && Math.Abs(gv - wv) <= 6e-5 * Math.Max(1.0, Math.Abs(wv)), where + ": got " + (got ?? "null") + " want " + wv.ToString("R", CultureInfo.InvariantCulture));
        }
        else
        {
            Check(Equals(want, got), where + ": got " + (got ?? "null") + " want " + (want ?? "null"));
        }
    }

    // everything but the frame / game_day prefix (the reload test compares answers, not clocks)
    private static string Strip(string json)
    {
        int i = json.IndexOf("\"request\"", StringComparison.Ordinal);
        return i < 0 ? json : json.Substring(i);
    }

    // ------------------------------------------------------------------------------------------------------------------------ weights
    private static void PendingTests(string dir)
    {
        var core = new OdRecorderCore(new OdStore(dir));
        core.Settings.Enabled = true;
        core.BeginCycle(100, 6.0, 1, Zones());
        OdTrip pend = T(900001, "pedestrian", "going_to_work", "A", "B", "res_low", "transit_stop");
        pend.Pending = true;
        Check(core.Observe(ref pend), "a pending trip is counted once");
        Check(core.Current.Trips == 1, "pending trip counted: " + core.Current.Trips);
        OdTrip pend2 = pend;
        Check(!core.Observe(ref pend2), "the same pending trip again is a duplicate");
        OdTrip full = T(900001, "pedestrian", "going_to_work", "A", "B", "res_low", "office", "Bus 7");
        core.Observe(ref full);
        Check(core.Current.Trips == 1, "upgrading a pending trip keeps the day total: " + core.Current.Trips);
        OdTrip full2 = full;
        Check(!core.Observe(ref full2), "after the upgrade the trip is a duplicate");
        Check(core.Current.PendingCounts.Count == 0, "no pending count is left after the upgrade");
        core.EndCycle(1, 1, 1, 16);
        Check(core.Current.ClsCounted[OdConst.ClassIndex("pedestrian")] == 1, "class count after the upgrade");
    }

    private static void WeightTests(string dir)
    {
        var store = new OdStore(dir);
        var core = new OdRecorderCore(store);
        core.Settings.Enabled = true;
        core.Settings.IntervalMin = 20;                 // 3641 frames
        double interval = core.Settings.IntervalFrames;
        core.BeginCycle(100, 6.0, 1, Zones());
        Many(core, 10, "car", "going_home", "A", "B", "res_low", "office", dur: interval / 4);          // seen with probability 1/4 -> weight 4
        Many(core, 10, "car", "going_home", "A", "B", "res_low", "office", dur: interval * 3);          // always seen -> weight 1
        Many(core, 10, "car", "going_home", "A", "B", "res_low", "office", dur: 0);                     // unknown -> weight 1, flagged
        Many(core, 10, "car", "going_home", "A", "B", "res_low", "office", dur: 1);                     // floor: 600 frames
        core.EndCycle(1, 1, 1, 16);
        int car = OdConst.ClassIndex("car");
        double expected = 10 * 4 + 10 + 10 + 10 * Math.Min(OdRecorderCore.MaxWeight, interval / OdRecorderCore.MinDurationFrames);
        Near(core.Current.ClsEst[car], expected, "expansion estimate", 1e-4);
        Check(core.Current.ClsCounted[car] == 40 && core.Current.ClsNoDuration[car] == 10, "counted and no-duration tallies");
        double cov = core.Current.ClsCounted[car] / core.Current.ClsEst[car];
        Check(cov < 1.0 && cov > 0.1, "coverage below one when short trips are expanded: " + cov);
        // a full cell: the budget coarsens instead of failing
        var d = new OdDay(2) { MaxCells = 8 };
        for (int i = 0; i < 40; i++)
        {
            OdTrip t = T(1000 + i, "car", "going_home", "A", "B", "res_low", "office", line: "L" + i);
            d.Add(ref t, 0, 1.0);
        }
        Check(d.Trips == 40 && d.Dropped == 0 && d.Cells.Count == 9, "cell budget: cells " + d.Cells.Count + " dropped " + d.Dropped + " trips " + d.Trips);
        var d2 = new OdDay(3) { MaxCells = 4 };
        for (int i = 0; i < 40; i++)
        {
            OdTrip t = T(2000 + i, "car", "going_home", i % 2 == 0 ? "A" : "B", "B", "res_low", "office", line: "L" + i);
            d2.Add(ref t, i % 3, 1.0);
        }
        Check(d2.Dropped > 0 && d2.Trips + d2.Dropped == 40, "a hard cap drops and counts what it dropped: " + d2.Trips + "/" + d2.Dropped);
    }
}
