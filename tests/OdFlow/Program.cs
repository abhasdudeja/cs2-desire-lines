using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using CS2Od.Flow;
using CS2Od;

// Game-free self test of the road-flow overlay's core (src/CS2Od/Flow/): key packing, colour ramp, settings validation, the rolling tracker (dedupe, window, decay, caps,
// abort, slice skipping, lateral mean, ranking, statistics), the legend JSON, and the trip-filter adapter checked against the store's own cell filter. Prints one line per failure and
// "FLOW OK <n>" at the end (exit code 1 on any failure). Modes for the Python parity test (tests/test_od_flow.py):
//   --match <file>     trips x filters x slices -> the indices of the matching trips, answered by OdFlowTripFilter
//   --tracker <file>   a scripted run of cycles / trips / edges -> the final window view, answered by OdFlowTracker
internal static class Program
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

    private static void Near(double got, double want, string what, double tol = 1e-9)
    {
        Check(Math.Abs(got - want) <= tol * Math.Max(1.0, Math.Abs(want)), what + ": got " + got.ToString("R", CultureInfo.InvariantCulture) + " want " + want.ToString("R", CultureInfo.InvariantCulture));
    }

    private static object J(string text) => OdJsonReader.Parse(text);
    private static object G(object o, string key) => OdJsonReader.Get(o, key);
    private static double D(object o, string key) => OdJsonReader.D(G(o, key));

    private static int Main(string[] args)
    {
        if (args.Length >= 2 && args[0] == "--match")
            return MatchScenario(args[1]);
        if (args.Length >= 2 && args[0] == "--tracker")
            return TrackerScenario(args[1]);
        if (args.Length >= 1 && args[0] == "--dump-status")
            return DumpStatus();
        KeyTests();
        RampTests();
        SettingsTests();
        TrackerTests();
        LegendTests();
        AdapterParityTests();
        PerformanceNumbers();
        Console.WriteLine(_fails == 0 ? "FLOW OK " + _checks : "FLOW FAILED " + _fails + " of " + _checks);
        return _fails == 0 ? 0 : 1;
    }

    // ------------------------------------------------------------------------------------------------------------------------ key
    private static void KeyTests()
    {
        int[] indexes = { 0, 1, 12345, int.MaxValue, 1 << 24 };
        int[] versions = { 0, 1, 77, (1 << 28) - 1 };
        foreach (int i in indexes)
            foreach (int v in versions)
                foreach (int kind in new[] { 1, 2, 3 })
                    foreach (bool against in new[] { false, true })
                        foreach (bool lane in new[] { false, true })
                        {
                            long k = OdFlowKey.Pack(i, v, kind, against, lane);
                            OdFlowKey.Unpack(k, out int i2, out int v2, out int k2, out bool a2, out bool l2);
                            Check(i2 == i && v2 == v && k2 == kind && a2 == against && l2 == lane, "key round trip " + i + "/" + v + "/" + kind + "/" + against + "/" + lane);
                        }
        long k1 = OdFlowKey.Pack(5, 1, 1, false, false);
        Check(OdFlowKey.Opposite(k1) != k1 && OdFlowKey.Opposite(OdFlowKey.Opposite(k1)) == k1, "opposite flips the direction of an edge key");
        long lk = OdFlowKey.Pack(5, 1, 2, false, true);
        Check(OdFlowKey.Opposite(lk) == lk, "a lane key has no opposite");
        Check(OdFlowKey.Pack(5, 1, 1, false, false) != OdFlowKey.Pack(5, 1, 2, false, false), "car and pedestrian flows of one edge are different keys");
        Check(OdFlowKey.Pack(5, 1, 1, false, false) != OdFlowKey.Pack(5, 2, 1, false, false), "a recycled entity index with a new version is a different key");
    }

    // ------------------------------------------------------------------------------------------------------------------------ ramp
    private static void RampTests()
    {
        Near(OdFlowRamp.Normalize(100, 100, "linear"), 1.0, "normalize max linear");
        Near(OdFlowRamp.Normalize(25, 100, "linear"), 0.25, "normalize linear");
        Near(OdFlowRamp.Normalize(25, 100, "sqrt"), 0.5, "normalize sqrt");
        Near(OdFlowRamp.Normalize(500, 100, "sqrt"), 1.0, "normalize clamps above the scale");
        Near(OdFlowRamp.Normalize(0, 100, "sqrt"), 0.0, "normalize zero");
        Near(OdFlowRamp.Normalize(5, 0, "sqrt"), 0.0, "normalize with no scale");
        foreach (string mode in new[] { "linear", "sqrt" })
            foreach (double t in new[] { 0.1, 0.25, 0.5, 0.75, 1.0 })
                Near(OdFlowRamp.Normalize(OdFlowRamp.ValueAt(t, 200, mode), 200, mode), t, "ValueAt inverts Normalize " + mode + " " + t, 1e-9);
        OdFlowRamp.Colour(0, out float r0, out float g0, out float b0);
        OdFlowRamp.Colour(1, out float r1, out float g1, out float b1);
        Check(b0 > r0 && r1 > b1 && r1 > g1, "the ramp runs from blue (cool) to red (hot)");
        Check(OdFlowRamp.Hex(0) == "#3b6fd8" && OdFlowRamp.Hex(1) == "#e0201b", "ramp end colours " + OdFlowRamp.Hex(0) + " " + OdFlowRamp.Hex(1));
        double prevW = -1, prevA = -1;
        for (int i = 0; i <= 20; i++)
        {
            double t = i / 20.0;
            float wd = OdFlowRamp.Width(t, 8.0), al = OdFlowRamp.Alpha(t, 0.9);
            Check(wd > prevW && al > prevA, "width and opacity grow with the flow at t=" + t);
            prevW = wd;
            prevA = al;
        }
        Near(OdFlowRamp.Width(1, 8.0), 8.0, "full flow has the full width", 1e-6);
        Near(OdFlowRamp.Alpha(1, 0.9), 0.9, "full flow has the full opacity", 1e-6);
        Near(OdFlowRamp.Width(0, 10.0), 3.0, "no flow has 30 % of the width", 1e-6);
        Near(OdFlowRamp.Alpha(-3, 1.0), OdFlowRamp.MinOpacityFactor, "alpha clamps below 0", 1e-6);
        // colour is continuous
        float pr = -1, pg = -1, pb = -1;
        for (int i = 0; i <= 100; i++)
        {
            OdFlowRamp.Colour(i / 100.0, out float r, out float g, out float b);
            if (pr >= 0)
                Check(Math.Abs(r - pr) < 0.1f && Math.Abs(g - pg) < 0.1f && Math.Abs(b - pb) < 0.1f, "colour step " + i + " is small");
            pr = r; pg = g; pb = b;
        }
    }

    // ------------------------------------------------------------------------------------------------------------------------ settings
    private static void SettingsTests()
    {
        var cur = new OdFlowSettings();
        Check(!cur.Enabled && cur.Window == 6 && cur.Decay == 1.0 && cur.MaxEdges == 20000 && cur.MaxCurves == 2000 && !cur.Riders && cur.Junctions, "defaults: off, window 6, no decay, 20000 edges, 2000 curves");
        var applied = new List<string>();
        OdFlowSettings n = OdFlowSettings.Apply(cur, "{\"enabled\":true,\"window\":3,\"decay\":0.8,\"max_curves\":500,\"width_m\":4.5,\"scale_mode\":\"linear\",\"riders\":true}", applied);
        Check(n.Enabled && n.Window == 3 && n.Decay == 0.8 && n.MaxCurves == 500 && n.WidthM == 4.5 && n.ScaleMode == "linear" && n.Riders, "a valid request is applied");
        Check(!cur.Enabled && cur.Window == 6, "the current settings object is not changed");
        Check(applied.Count == 7, "applied lists every field: " + string.Join(",", applied));
        string[] bad =
        {
            "{\"window\":0}", "{\"window\":25}", "{\"window\":2.5}", "{\"decay\":0.1}", "{\"decay\":1.5}", "{\"max_curves\":3001}", "{\"max_curves\":10}", "{\"max_edges\":999}", "{\"width_m\":0}",
            "{\"opacity\":2}", "{\"scale_mode\":\"log\"}", "{\"enabled\":\"yes\"}", "[1]", "{\"window\":\"3\"}", "{bad json",
        };
        foreach (string b in bad)
        {
            bool threw = false;
            try { OdFlowSettings.Apply(cur, b, null); } catch (OdBadRequest) { threw = true; }
            Check(threw, "rejected: " + b);
        }
        bool partial = false;
        try { OdFlowSettings.Apply(cur, "{\"enabled\":true,\"window\":99}", null); } catch (OdBadRequest) { partial = true; }
        Check(partial && !cur.Enabled, "a bad value applies none (the object is a copy)");
        OdFlowSettings same = OdFlowSettings.Apply(cur, "", null);
        Check(same.Window == 6 && !same.Enabled, "an empty request changes nothing");
        var w = new OdJsonWriter();
        n.Write(w);
        object back = J(w.ToString());
        Check(D(back, "window") == 3 && OdJsonReader.B(G(back, "enabled")) && OdJsonReader.S(G(back, "scale_mode")) == "linear", "settings JSON");
    }

    // ------------------------------------------------------------------------------------------------------------------------ tracker
    private static OdFlowTracker NewTracker(int window = 6, double decay = 1.0, int maxEdges = 20000)
    {
        var t = new OdFlowTracker();
        t.Configure(window, decay, maxEdges);
        return t;
    }

    private static long K(int edge, bool against = false) => OdFlowKey.Pack(edge, 1, 1, against, false);

    private static void Trip(OdFlowTracker t, long id, double w, params int[] edges)
    {
        if (!t.BeginTrip(id))
            return;
        foreach (int e in edges)
            t.Add(K(e), w, 0f);
    }

    private static double ValueOf(OdFlowTracker t, long key)
    {
        for (int i = 0; i < t.Count; i++)
            if (t.KeyAt(i) == key)
                return t.ValueAt(i);
        return 0.0;
    }

    private static double LateralOf(OdFlowTracker t, long key)
    {
        for (int i = 0; i < t.Count; i++)
            if (t.KeyAt(i) == key)
                return t.LateralAt(i);
        return double.NaN;
    }

    private static void TrackerTests()
    {
        // a cycle, three trips
        OdFlowTracker t = NewTracker();
        Check(t.BeginCycle(3, true) && t.Open, "a cycle in the slice opens");
        Trip(t, 1, 1, 10, 11, 12);
        Trip(t, 2, 1, 11, 12, 13);
        Trip(t, 3, 1, 12);
        t.EndCycle();
        Near(ValueOf(t, K(10)), 1, "edge 10 has one trip");
        Near(ValueOf(t, K(11)), 2, "edge 11 has two");
        Near(ValueOf(t, K(12)), 3, "edge 12 has three");
        Near(ValueOf(t, K(13)), 1, "edge 13 has one");
        Check(t.KeyAt(0) == K(12) && t.Max == 3 && t.Min == 1 && t.Count == 4 && t.TripsInView == 3 && t.CyclesInView == 1, "ranked strongest first, statistics");
        Near(t.Median, 1.5, "median of 3,2,1,1");
        Near(t.Total, 7, "total");

        // once per trip: the same edge twice in one path, and two directions are two pieces
        t = NewTracker();
        t.BeginCycle(0, true);
        Check(t.BeginTrip(1), "trip begins");
        t.Add(K(5), 1, 0); t.Add(K(5), 1, 0); t.Add(K(5), 1, 0); t.Add(K(5, true), 1, 0);
        t.EndCycle();
        Near(ValueOf(t, K(5)), 1, "an edge counts once per trip");
        Near(ValueOf(t, K(5, true)), 1, "the other direction is its own piece");

        // dedupe across cycles inside the window; counted again once the first cycle has left it
        t = NewTracker(2);
        for (int c = 1; c <= 4; c++)
        {
            t.BeginCycle(c, true);
            bool first = t.BeginTrip(777);
            if (first)
                t.Add(K(1), 1, 0);
            t.BeginTrip(1000 + c);
            t.Add(K(2), 1, 0);
            t.EndCycle();
            if (c == 1) Check(first, "trip 777 is new in cycle 1");
            if (c == 2) Check(!first, "trip 777 is a duplicate in cycle 2 (cycle 1 is still in the window)");
            if (c == 3) Check(first, "trip 777 counts again in cycle 3 (cycle 1 has left a window of 2)");
            if (c == 4) Check(!first, "and is a duplicate in cycle 4");
        }
        Near(ValueOf(t, K(1)), 1, "the window of 2 holds trip 777 once (cycle 3)");
        Near(ValueOf(t, K(2)), 2, "and the two distinct trips of the last two cycles");

        // aging and decay
        t = NewTracker(3, 0.5);
        double[] w = { 8, 4, 2, 1 };
        for (int c = 0; c < 4; c++)
        {
            t.BeginCycle(c, true);
            t.BeginTrip(100 + c);
            t.Add(K(1), w[c], 0);
            t.EndCycle();
        }
        Near(ValueOf(t, K(1)), 1 + 0.5 * 2 + 0.25 * 4, "window 3 decay 0.5: newest + half the one before + a quarter of the oldest (8 has left)");
        Check(t.CyclesInView == 3 && t.TripsInView == 3, "three cycles in view");

        // a cycle outside the slice neither records nor ages the window
        t = NewTracker(2);
        t.BeginCycle(2, true); t.BeginTrip(1); t.Add(K(1), 1, 0); t.EndCycle();
        int v = t.Version;
        Check(!t.BeginCycle(9, false) && !t.Open, "an out-of-slice cycle does not open");
        Check(!t.BeginTrip(55), "no trip is accepted outside a cycle");
        t.Add(K(2), 1, 0);
        t.EndCycle();
        Check(t.Version == v && t.CyclesInView == 1 && ValueOf(t, K(1)) == 1 && ValueOf(t, K(2)) == 0 && t.CyclesSkippedOutOfSlice == 1, "the window is untouched by a skipped cycle");

        // abort: the open cycle disappears and its trips can be counted by the next cycle
        t = NewTracker();
        t.BeginCycle(1, true); t.BeginTrip(9); t.Add(K(1), 1, 0);
        t.AbortCycle();
        Check(!t.Open && t.CyclesInView == 0, "abort leaves no cycle");
        t.BeginCycle(1, true);
        Check(t.BeginTrip(9), "the trip of the aborted cycle counts again");
        t.Add(K(1), 1, 0);
        t.EndCycle();
        Near(ValueOf(t, K(1)), 1, "counted once after the abort");

        // lateral: the weighted mean of the lanes used
        t = NewTracker();
        t.BeginCycle(0, true);
        t.BeginTrip(1); t.Add(K(1), 1, 1f);
        t.BeginTrip(2); t.Add(K(1), 1, 3f);
        t.BeginTrip(3); t.Add(K(2), 3, 1f);
        t.BeginTrip(4); t.Add(K(2), 1, 5f);
        t.EndCycle();
        Near(LateralOf(t, K(1)), 2.0, "mean lateral of equal weights", 1e-6);
        Near(LateralOf(t, K(2)), 2.0, "weighted mean lateral (3 x 1 + 1 x 5) / 4", 1e-6);

        // caps: a cycle holds at most 2 x MaxEdges pieces, is trimmed to MaxEdges at its end, the strongest stay
        t = NewTracker(2, 1.0, 1000);
        t.BeginCycle(0, true);
        for (int i = 0; i < 3000; i++)
        {
            t.BeginTrip(50000 + i);
            t.Add(K(i), 1 + (i % 7 == 0 ? 5 : 0) + i * 1e-4, 0);
        }
        t.EndCycle();
        Check(t.Count == 1000, "the view is capped at MaxEdges: " + t.Count);
        Check(t.Overflow == 1000, "pieces past 2 x MaxEdges are counted as overflow: " + t.Overflow);
        Check(t.DroppedWeak >= 1000, "the weakest were dropped: " + t.DroppedWeak);
        bool sorted = true;
        for (int i = 1; i < t.Count; i++)
            if (t.ValueAt(i) > t.ValueAt(i - 1))
                sorted = false;
        Check(sorted, "the view is ranked strongest first");
        Check(t.ValueAt(0) >= 6, "the strongest piece is kept");
        int sixes = 0;
        for (int i = 0; i < t.Count; i++)
            if (t.ValueAt(i) >= 6)
                sixes++;
        Check(sixes >= 280, "the heavy pieces (every 7th, value >= 6) all survive the trim (they are 286 among the first 2000): " + sixes);

        // configure: shrinking the window drops the oldest cycles
        t = NewTracker(4);
        for (int c = 0; c < 4; c++)
        {
            t.BeginCycle(c, true); t.BeginTrip(300 + c); t.Add(K(c), 1, 0); t.EndCycle();
        }
        Check(t.CyclesInView == 4 && t.Count == 4, "four cycles, four pieces");
        t.Configure(2, 1.0, 20000);
        Check(t.CyclesInView == 2 && t.Count == 2 && ValueOf(t, K(3)) == 1 && ValueOf(t, K(2)) == 1 && ValueOf(t, K(0)) == 0, "shrinking the window keeps the newest cycles");
        int ver = t.Version;
        t.Configure(2, 1.0, 20000);
        Check(t.Version == ver, "configuring with the same values changes nothing");
        t.Reset();
        Check(t.Count == 0 && t.CyclesInView == 0 && t.TripsInView == 0 && !t.Open && t.Max == 0, "reset forgets everything");
        t.BeginCycle(0, true);
        Check(t.BeginTrip(300), "after a reset an old identity is new");

        // a trip with no edges still counts as a trip
        t = NewTracker();
        t.BeginCycle(0, true); t.BeginTrip(1); t.EndCycle();
        Check(t.TripsInView == 1 && t.Count == 0 && t.Max == 0 && t.Median == 0, "a trip without road pieces is a trip, the view is empty");

        // the id set does not grow without bound
        t = NewTracker(2);
        for (int c = 0; c < 30; c++)
        {
            t.BeginCycle(c % 12, true);
            for (int i = 0; i < 400; i++)
                t.BeginTrip(c * 100000L + i);
            t.EndCycle();
        }
        Check(t.IdSetSize <= 2 * 400 + 400, "expired identities are pruned: " + t.IdSetSize);
    }

    // ------------------------------------------------------------------------------------------------------------------------ legend
    private static void LegendTests()
    {
        OdFlowTracker t = NewTracker();
        t.BeginCycle(0, true);
        for (int i = 1; i <= 100; i++)
        {
            t.BeginTrip(i);
            for (int e = 0; e < i; e++)
                t.Add(K(e), 1, 0);
        }
        t.EndCycle();
        var s = new OdFlowSettings();
        var w = new OdJsonWriter();
        w.Obj();
        OdFlowLegend.Write(w, "legend", t, s, 42, "trips");
        w.EndObj();
        object o = G(J(w.ToString()), "legend");
        Near(D(o, "max"), 100, "legend max");
        Near(D(o, "min"), 1, "legend min");
        Near(D(o, "median"), 50.5, "legend median");
        Near(D(o, "scale_max"), 100, "auto scale = max");
        Check(OdJsonReader.B(G(o, "auto_scale")) && D(o, "drawn") == 42 && D(o, "pieces") == 100, "legend flags");
        var stops = (List<object>)G(o, "stops");
        Check(stops.Count == 5, "five colour stops");
        Near(D(stops[2], "value"), 25, "sqrt scale: the half-way colour stands for max / 4");
        Check(OdJsonReader.S(G(stops[0], "color")) == "#3b6fd8" && OdJsonReader.S(G(stops[4], "color")) == "#e0201b", "stop colours");
        s.ScaleMax = 40;
        s.ScaleMode = "linear";
        w = new OdJsonWriter();
        w.Obj();
        OdFlowLegend.Write(w, "legend", t, s, 0, "est");
        w.EndObj();
        o = G(J(w.ToString()), "legend");
        Check(D(o, "scale_max") == 40 && !OdJsonReader.B(G(o, "auto_scale")) && OdJsonReader.S(G(o, "measure")) == "est", "a user scale overrides the auto scale");
        Near(D((List<object>)G(o, "stops") is List<object> l ? l[2] : null, "value"), 20, "linear scale: the half-way colour stands for scale_max / 2");
    }

    // ------------------------------------------------------------------------------------------------------------------------ adapter
    private static readonly string[] Classes = { "pedestrian", "car", "bus", "taxi", "truck" };
    private static readonly string[] Purposes = { "going_to_work", "going_home", "shopping", "leisure", "going_to_school", "delivering", "unknown", "transit_service", "returning_empty" };
    private static readonly string[] ZoneNames = { "A", "B", "Big", "outside", "cell_3_4", "?" };
    private static readonly string[] Types = { "res_low", "res_medium", "res_high", "res_row", "res_mixed", "res_other", "commercial", "industrial", "office", "service", "transit_stop", "transit_station", "outside", "other", "?" };
    private static readonly string[] Lines = { "", "", "", "Bus 5", "Bus 12", "Tram 2", "Bus 5+Tram 2" };

    private static List<OdTrip> RandomTrips(int n, int seed)
    {
        var rnd = new Random(seed);
        var l = new List<OdTrip>();
        for (int i = 0; i < n; i++)
        {
            string cls = Classes[rnd.Next(Classes.Length)];
            l.Add(new OdTrip
            {
                Id = 1000 + i,
                Class = cls,
                Purpose = Purposes[rnd.Next(Purposes.Length)],
                OriginZone = ZoneNames[rnd.Next(ZoneNames.Length)],
                DestZone = ZoneNames[rnd.Next(ZoneNames.Length)],
                OriginType = Types[rnd.Next(Types.Length)],
                DestType = Types[rnd.Next(Types.Length)],
                Line = cls == "pedestrian" || cls == "bus" ? Lines[rnd.Next(Lines.Length)] : "",
                Pax = rnd.Next(0, 4),
                DurationFrames = 0,
            });
        }
        return l;
    }

    private static OdFilter Parse(OdStore store, params string[] kv)
    {
        var q = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i + 1 < kv.Length; i += 2)
            q[kv[i]] = kv[i + 1];
        return OdFilter.Parse(q, store);
    }

    private static void AdapterParityTests()
    {
        // every trip goes through the recorder core into a store, in cycles of several slices; for each filter, the adapter's count of matching trips must equal the sum of n over
        // the cells the store's own filter passes
        var store = new OdStore(null);
        var core = new OdRecorderCore(store);
        List<OdTrip> trips = RandomTrips(3000, 7);
        double[] hours = { 1, 5, 7, 9, 13, 17, 21, 23 };
        var cycleSlice = new List<int>();
        var zones = new OdZoneMap();
        for (int c = 0; c < hours.Length; c++)
        {
            core.BeginCycle(1000 + c * 100, hours[c], 5, zones);
            for (int i = c; i < trips.Count; i += hours.Length)
            {
                OdTrip t = trips[i];
                core.Observe(ref t);
            }
            core.EndCycle(1, 1, 1, 16);
            cycleSlice.Add(OdClock.SliceOf(hours[c]));
        }
        string[][] filters =
        {
            new string[0],
            new[] { "class", "car" }, new[] { "class", "pedestrian,bus" }, new[] { "purpose", "work" }, new[] { "purpose", "going_home,shopping" }, new[] { "purpose", "service" },
            new[] { "o_type", "res" }, new[] { "o_type", "res_high" }, new[] { "d_type", "commercial,office" }, new[] { "o_type", "res", "d_type", "commercial" },
            new[] { "type", "transit_stop" }, new[] { "type", "outside" }, new[] { "o_type", "outside", "d_type", "res_low" },
            new[] { "origin", "A" }, new[] { "dest", "B" }, new[] { "origin", "a;B", "dest", "outside" }, new[] { "any_zone", "Big" }, new[] { "any_zone", "cell_3_4;?" },
            new[] { "line", "bus" }, new[] { "line", "tram 2" }, new[] { "line", "zzz" }, new[] { "class", "bus", "line", "Bus 5" },
            new[] { "slice", "3" }, new[] { "slice", "2-5" }, new[] { "slice", "0-11" }, new[] { "slice", "10-11", "class", "car" }, new[] { "slice", "6-8", "o_type", "res", "d_type", "res", "purpose", "home" },
            new[] { "class", "pedestrian", "purpose", "work", "o_type", "res_medium", "d_type", "office", "origin", "A", "dest", "B" },
        };
        int totalMatches = 0;
        foreach (string[] kv in filters)
        {
            OdFilter f = Parse(store, kv);
            var adapter = new OdFlowTripFilter(f);
            long viaCells = 0;
            f.Scan(store, (d, k, cell) => viaCells += cell.N);
            long viaAdapter = 0;
            for (int c = 0; c < hours.Length; c++)
                for (int i = c; i < trips.Count; i += hours.Length)
                {
                    OdTrip t = trips[i];
                    if (adapter.Match(in t, cycleSlice[c]))
                        viaAdapter++;
                }
            Check(viaAdapter == viaCells, "adapter == store filter for [" + string.Join(" ", kv) + "]: adapter " + viaAdapter + ", cells " + viaCells);
            totalMatches += (int)viaAdapter;
        }
        Check(totalMatches > 1000, "the filters match a spread of trips (" + totalMatches + ")");

        // single, explicit cases
        OdFilter fa = Parse(store, "o_type", "res", "d_type", "commercial", "class", "car", "slice", "6-8");
        var ad = new OdFlowTripFilter(fa);
        OdTrip good = new OdTrip { Class = "car", Purpose = "shopping", OriginZone = "A", DestZone = "B", OriginType = "res_high", DestType = "commercial", Line = "" };
        Check(ad.Match(in good, 7), "a res -> commercial car trip in slice 7 matches");
        Check(!ad.Match(in good, 9), "the same trip in slice 9 is outside 6-8");
        OdTrip wrongMode = good; wrongMode.Class = "bus";
        Check(!ad.Match(in wrongMode, 7), "a bus trip does not match mode car");
        OdTrip wrongType = good; wrongType.OriginType = "commercial";
        Check(!ad.Match(in wrongType, 7), "origin type commercial is not res");
        OdTrip nullType = good; nullType.OriginType = null;
        Check(!ad.Match(in nullType, 7), "an unknown (null) typology never matches a typology filter");
        Check(ad.Describe().Contains("origin type res") && ad.Describe().Contains("dest type commercial") && ad.Describe().Contains("mode car") && ad.Describe().Contains("time 12-18"), "describe: " + ad.Describe());
        Check(new OdFlowTripFilter(new OdFilter()).Describe() == "all trips", "an empty filter describes as all trips");
        Check(ad.SliceOk(6) && ad.SliceOk(8) && !ad.SliceOk(5) && !ad.SliceOk(9), "slice range");
    }

    // ------------------------------------------------------------------------------------------------------------------------ cost
    private static void PerformanceNumbers()
    {
        // the numbers the doc quotes: the cost of closing a cycle (the merge of the window into the ranked view) at the cap, whole and in slices of 6000 operations, and of the per-trip work
        OdFlowTracker t = NewTracker(6, 1.0, 20000);
        OdFlowTracker td = NewTracker(6, 1.0, 20000);
        var rnd = new Random(1);
        long id = 0;
        var sw = new Stopwatch();
        double worstEnd = 0, addMs = 0, worstStep = 0, totalSteps = 0;
        int steps = 0;
        for (int c = 0; c < 8; c++)
        {
            var keys = new List<long>();
            t.BeginCycle(c, true);
            td.BeginCycle(c, true);
            sw.Restart();
            for (int trip = 0; trip < 6000; trip++)
            {
                ++id;
                t.BeginTrip(id);
                td.BeginTrip(id);
                for (int e = 0; e < 150; e++)
                {
                    long k = K(rnd.Next(24000));
                    t.Add(k, 1, 1.5f);
                    td.Add(k, 1, 1.5f);
                }
            }
            addMs += sw.Elapsed.TotalMilliseconds / 2;
            sw.Restart();
            t.EndCycle();
            worstEnd = Math.Max(worstEnd, sw.Elapsed.TotalMilliseconds);
            int version = td.Version;
            td.EndCycle(true);
            Check(td.RebuildPending && td.Version == version, "a deferred close leaves the previous view in place");
            double cyc = 0;
            while (true)
            {
                sw.Restart();
                bool done = td.Step(6000);
                double ms = sw.Elapsed.TotalMilliseconds;
                cyc += ms;
                if (c >= 2) worstStep = Math.Max(worstStep, ms);
                steps++;
                if (done)
                    break;
            }
            totalSteps += cyc;
            Check(!td.RebuildPending && td.Version == version + 1, "the stepped rebuild swaps the new view in");
            Check(td.Count == t.Count && td.TripsInView == t.TripsInView && Math.Abs(td.Total - t.Total) < 1e-6, "the stepped rebuild equals the synchronous one at cycle " + c);
            for (int i = 0; i < t.Count; i += 997)
                Check(td.ValueAt(i) == t.ValueAt(i), "ranked value " + i + " equal");
        }
        Console.WriteLine("cost: 6000 trips x 150 pieces per cycle = " + (addMs / 8).ToString("0.0", CultureInfo.InvariantCulture) + " ms of Add per cycle ("
            + (addMs / 8 / 6000 / 150 * 1e6).ToString("0", CultureInfo.InvariantCulture) + " ns per piece); closing a cycle with " + t.Count + " pieces x 6 cycles: whole "
            + worstEnd.ToString("0.0", CultureInfo.InvariantCulture) + " ms, or in 6000-op steps: worst step " + worstStep.ToString("0.0", CultureInfo.InvariantCulture) + " ms, "
            + (totalSteps / 8).ToString("0.0", CultureInfo.InvariantCulture) + " ms per cycle over about " + (steps / 8) + " frames");
        Check(t.Count <= 20000 && t.CyclesInView == 6, "the benchmark ran at the cap");
        Check(worstEnd < 400, "closing a cycle at the cap is not absurdly slow: " + worstEnd);
    }

    // ------------------------------------------------------------------------------------------------------------------------ scenarios for the Python parity test
    private static OdTrip TripOf(object o)
    {
        return new OdTrip
        {
            Id = (long)D(o, "id"),
            Class = OdJsonReader.S(G(o, "class")),
            Purpose = OdJsonReader.S(G(o, "purpose")),
            OriginZone = OdJsonReader.S(G(o, "origin_zone")),
            DestZone = OdJsonReader.S(G(o, "dest_zone")),
            OriginType = OdJsonReader.S(G(o, "origin_type")),
            DestType = OdJsonReader.S(G(o, "dest_type")),
            Line = OdJsonReader.S(G(o, "line")) ?? string.Empty,
        };
    }

    // The legend and settings blocks of the status the game publishes, as the real C# writes them: the front end's tests read this as their fixture (ui/test/fixtures/flow_status.json).
    private static int DumpStatus()
    {
        OdFlowTracker t = NewTracker(6, 1.0, 20000);
        t.BeginCycle(3, true);
        for (int i = 1; i <= 60; i++)
        {
            t.BeginTrip(i);
            for (int e = 0; e < i; e++)
                t.Add(K(e), 1, e % 2 == 0 ? 1.75f : -1.75f);
        }
        t.EndCycle();
        var s = OdFlowSettings.Apply(new OdFlowSettings(), "{\"enabled\":true,\"window\":6}", null);
        var w = new OdJsonWriter();
        w.Obj();
        w.Key("settings");
        s.Write(w);
        OdFlowLegend.Write(w, "legend", t, s, 58, "trips");
        w.EndObj();
        Console.WriteLine(w.ToString());
        return 0;
    }

    private static int MatchScenario(string path)
    {
        object fx = J(File.ReadAllText(path));
        var trips = new List<OdTrip>();
        foreach (object o in (List<object>)G(fx, "trips"))
            trips.Add(TripOf(o));
        var store = new OdStore(null);
        var w = new OdJsonWriter();
        w.Obj().Key("results").Arr();
        foreach (object c in (List<object>)G(fx, "filters"))
        {
            var q = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in (Dictionary<string, object>)G(c, "query"))
                q[kv.Key] = kv.Value as string ?? OdConst.Inv(OdJsonReader.D(kv.Value));
            var adapter = new OdFlowTripFilter(OdFilter.Parse(q, store));
            w.Obj().P("name", OdJsonReader.S(G(c, "name")));
            w.Key("by_slice").Arr();
            for (int slice = 0; slice < OdConst.Slices; slice++)
            {
                w.Arr();
                for (int i = 0; i < trips.Count; i++)
                {
                    OdTrip t = trips[i];
                    if (adapter.Match(in t, slice))
                        w.Int(i);
                }
                w.EndArr();
            }
            w.EndArr().EndObj();
        }
        w.EndArr().EndObj();
        Console.WriteLine(w.ToString());
        return 0;
    }

    private static int TrackerScenario(string path)
    {
        object fx = J(File.ReadAllText(path));
        var t = new OdFlowTracker();
        t.Configure((int)D(fx, "window"), D(fx, "decay"), (int)D(fx, "max_edges"));
        var counted = new List<object>();
        foreach (object cy in (List<object>)G(fx, "cycles"))
        {
            bool inSlice = OdJsonReader.B(G(cy, "in_slice"), true);
            bool opened = t.BeginCycle((int)D(cy, "slice"), inSlice);
            int n = 0;
            foreach (object tr in (List<object>)G(cy, "trips"))
            {
                if (!t.BeginTrip((long)D(tr, "id")))
                    continue;
                n++;
                foreach (object e in (List<object>)G(tr, "edges"))
                    t.Add((long)D(e, "key"), D(tr, "w"), (float)D(e, "lat"));
            }
            if (OdJsonReader.B(G(cy, "abort")))
                t.AbortCycle();
            else
                t.EndCycle();
            counted.Add((double)(opened ? n : -1));
        }
        var w = new OdJsonWriter();
        w.Obj().P("cycles_in_view", t.CyclesInView).P("trips_in_view", t.TripsInView).P("count", t.Count).P("max", t.Max, 9).P("min", t.Min, 9).P("median", t.Median, 9).P("total", t.Total, 9);
        w.Key("counted").Arr();
        foreach (object c in counted) w.Int((long)(double)c);
        w.EndArr();
        w.Key("entries").Arr();
        for (int i = 0; i < t.Count; i++)
            w.Arr().Int(t.KeyAt(i)).Num(t.ValueAt(i), 9).Num(t.LateralAt(i), 5).EndArr();
        w.EndArr().EndObj();
        Console.WriteLine(w.ToString());
        return 0;
    }
}
