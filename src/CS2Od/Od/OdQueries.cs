using System;
using System.Collections.Generic;
using System.Globalization;

namespace CS2Od
{
    /// <summary>
    /// The analysis reads. Every method works only on the accumulated day tables (OdStore) and returns the JSON of its body (the host wraps it under the root key).
    /// Zone centres, shares, mode splits, radar blocks and day-to-day comparisons are all computed here, game-free.
    /// </summary>
    public static class OdQueries
    {
        // ---------------------------------------------------------------- zone positions ----

        public sealed class ZoneBook
        {
            private sealed class Z
            {
                public int Kind;
                public bool HasPoly;
                public double Px, Pz, Sx, Sz, Obs;
            }

            private readonly Dictionary<string, Z> _z = new Dictionary<string, Z>(StringComparer.OrdinalIgnoreCase);

            public ZoneBook(OdStore store, IEnumerable<int> days)
            {
                foreach (int day in days)
                {
                    OdDay d = store.Get(day, false);
                    if (d == null)
                        continue;
                    for (int i = 1; i < d.Zones.Count; i++)
                    {
                        string name = d.Zones.Names[i];
                        if (!_z.TryGetValue(name, out Z z))
                        {
                            z = new Z { Kind = d.ZoneKind[i] };
                            _z[name] = z;
                        }
                        if (!double.IsNaN(d.ZonePolyX[i]))
                        {
                            z.HasPoly = true;
                            z.Px = d.ZonePolyX[i];
                            z.Pz = d.ZonePolyZ[i];
                        }
                        z.Sx += d.ZoneSumX[i];
                        z.Sz += d.ZoneSumZ[i];
                        z.Obs += d.ZoneObs[i];
                    }
                }
            }

            public bool Has(string name) => _z.ContainsKey(name);

            public IEnumerable<string> Names => _z.Keys;

            public static string KindName(int k) => k == 0 ? "district" : k == 1 ? "cell" : k == 2 ? "outside" : "other";

            public string Kind(string name) => _z.TryGetValue(name, out Z z) ? KindName(z.Kind) : "other";

            public bool Pos(string name, out double x, out double zed)
            {
                x = zed = 0;
                if (name == null || !_z.TryGetValue(name, out Z z))
                    return false;
                if (z.HasPoly)
                {
                    x = z.Px;
                    zed = z.Pz;
                    return true;
                }
                if (z.Kind == 1 && OdZoneMap.TryCellCentre(name, out x, out zed))
                    return true;
                if (z.Obs > 0)
                {
                    x = z.Sx / z.Obs;
                    zed = z.Sz / z.Obs;
                    return true;
                }
                return false;
            }

            public void Write(OdJsonWriter w, string name)
            {
                w.P("zone", name).P("kind", Kind(name));
                if (Pos(name, out double x, out double z))
                    w.P("x", x, 1).P("z", z, 1);
                else
                    w.Key("x").Null().Key("z").Null();
            }
        }

        // ---------------------------------------------------------------- accumulators ----

        private sealed class Acc
        {
            public double N, Est, Pax, V;
            public readonly double[] Cls = new double[OdConst.AllClasses.Length];
            public readonly double[] Grp = new double[OdConst.PurposeGroups.Length];

            public void Add(OdFilter f, OdDay d, OdKey k, OdCell c)
            {
                double v = f.Value(c);
                N += c.N;
                Est += c.Est;
                Pax += c.Pax;
                V += v;
                Cls[k.Cls] += v;
                Grp[d.PurposeGroupIdx()[k.Purpose]] += v;
            }
        }

        private static int Dec(OdFilter f) => f.Measure == "est" ? 1 : 0;

        private static void WriteAcc(OdJsonWriter w, Acc a)
        {
            w.P("trips", a.N, 0).P("est", a.Est, 1).P("pax", a.Pax, 0);
        }

        private static void WriteModes(OdJsonWriter w, string key, double[] cls, double total, bool share, OdFilter f)
        {
            w.Key(key).Obj();
            for (int i = 0; i < cls.Length; i++)
            {
                if (cls[i] <= 0)
                    continue;
                w.Key(OdConst.AllClasses[i]);
                if (share)
                    w.Num(total > 0 ? cls[i] / total : 0, 4);
                else
                    w.Num(cls[i], Dec(f));
            }
            w.EndObj();
        }

        private static string Dominant(double[] cls)
        {
            int best = -1;
            double bv = 0;
            for (int i = 0; i < cls.Length; i++)
                if (cls[i] > bv)
                {
                    bv = cls[i];
                    best = i;
                }
            return best < 0 ? null : OdConst.AllClasses[best];
        }

        private static double Share(double v, double total) => total > 0 ? v / total : 0.0;

        private static int IntArg(IDictionary<string, string> q, string key, int def, int lo, int hi)
        {
            string s = OdFilter.Get(q, key);
            if (s == null)
                return def;
            if (!int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) || v < lo || v > hi)
                throw new OdBadRequest(key + " must be a whole number " + lo + ".." + hi);
            return v;
        }

        private static string Str(IDictionary<string, string> q, string key, string def, params string[] allowed)
        {
            string s = (OdFilter.Get(q, key) ?? def).ToLowerInvariant();
            if (allowed.Length > 0 && Array.IndexOf(allowed, s) < 0)
                throw new OdBadRequest(key + " must be one of " + string.Join(", ", allowed));
            return s;
        }

        // ---------------------------------------------------------------- od_days ----

        public static string Days(OdStore store, OdSettings settings, int currentDay)
        {
            var w = new OdJsonWriter();
            w.Obj();
            w.P("current_day", currentDay).P("keep_days", settings.KeepDays).P("slice_hours", OdConst.SliceHours).P("slices", OdConst.Slices);
            w.Key("slice_labels").Arr();
            for (int i = 0; i < OdConst.Slices; i++) w.Str(OdClock.SliceLabel(i));
            w.EndArr();
            w.P("directory", store.Directory);
            w.Key("city").Obj().P("key", store.Meta.Key).P("name", store.Meta.Name).P("map", store.Meta.Map).P("source", store.Meta.Source)
                .P("first_seen", store.Meta.FirstSeen).P("last_seen", store.Meta.LastSeen).P("game_version", store.Meta.GameVersion).EndObj();
            w.P("branch", store.EffectiveViewBranch);
            w.Key("branches").Arr();
            foreach (OdBranchInfo b in store.Branches())
                w.Obj().P("id", b.Id).P("parent", b.Parent).P("fork_day", b.ForkDay).P("created", b.Created).P("active", b.Active).P("viewed", b.Viewed).P("days", b.Days)
                    .P("first_day", b.FirstDay).P("last_day", b.LastDay).P("trips", b.Trips).P("bytes", b.Bytes).P("first_frame", b.FirstFrame).P("last_frame", b.LastFrame).EndObj();
            w.EndArr();
            if (store.LastIoError != null)
                w.P("io_error", store.LastIoError);
            w.Key("days").Arr();
            long bytes = 0;
            foreach (OdDayInfo i in store.Days())
            {
                bytes += i.Bytes;
                w.Obj().P("day", i.Day).P("branch", i.Branch).P("trips", i.Trips).P("est", i.Est, 1).P("cycles", i.Cycles).P("cells", i.Cells).P("zones", i.Zones)
                    .P("closed", i.Closed).P("in_memory", i.InMemory).P("bytes", i.Bytes).P("interval_min", i.IntervalMin)
                    .P("first_frame", i.FirstFrame).P("last_frame", i.LastFrame);
                w.Key("classes").Arr();
                foreach (string c in i.Classes) w.Str(c);
                w.EndArr();
                w.Key("by_class").Obj();
                for (int c = 0; c < OdConst.AllClasses.Length; c++)
                {
                    if (i.ClsCounted[c] <= 0)
                        continue;
                    w.Key(OdConst.AllClasses[c]).Obj().P("trips", i.ClsCounted[c]).P("est", i.ClsEst[c], 1)
                        .P("coverage", i.ClsEst[c] > 0 ? i.ClsCounted[c] / i.ClsEst[c] : 1.0, 3).EndObj();
                }
                w.EndObj();
                w.EndObj();
            }
            w.EndArr();
            w.P("bytes_total", bytes);
            w.Key("notes").Arr()
                .Str("day = the game's day number (TimeSystem.GetDay); the newest day is the one in progress (closed=false) and holds only the cycles so far")
                .Str("trips = unique trips counted once per day; est = expansion estimate of all trips (short trips are seen with probability duration/interval, so they weigh more)")
                .EndArr();
            w.EndObj();
            return w.ToString();
        }

        // ---------------------------------------------------------------- od_matrix ----

        private static readonly string[] MatrixDims = { "class", "purpose", "purpose_group", "slice", "o_type", "d_type", "line", "day" };

        private sealed class Row
        {
            public string Origin, Dest;
            public string[] Dim;
            public Acc A = new Acc();
        }

        /// <summary>The query form: parses the query into an OdFilter and calls the typed Matrix.</summary>
        public static string Matrix(OdStore store, IDictionary<string, string> q) => Matrix(store, OdFilter.ParseMatrix(q, store));

        /// <summary>Zone-pair rows over the filter (days, slices, classes, purposes, typologies, lines, zones, measure) with f.By extra dimensions, f.TopN (default 200), f.MinValue, f.Internal. In-process entry point.</summary>
        public static string Matrix(OdStore store, OdFilter f)
        {
            int top = f.TopOr(200, 5000);
            double min = f.MinValue;
            var by = new List<string>();
            foreach (string raw in f.By)
            {
                string n = raw.Trim().ToLowerInvariant();
                if (n.Length == 0)
                    continue;
                if (Array.IndexOf(MatrixDims, n) < 0)
                    throw new OdBadRequest("by: unknown dimension '" + n + "' (use " + string.Join(", ", MatrixDims) + ")");
                if (!by.Contains(n))
                    by.Add(n);
            }
            bool internalToo = f.Internal;

            var rows = new Dictionary<string, Row>(StringComparer.Ordinal);
            var outTot = new Dictionary<string, double>(StringComparer.Ordinal);
            var inTot = new Dictionary<string, double>(StringComparer.Ordinal);
            var intTot = new Dictionary<string, double>(StringComparer.Ordinal);
            var total = new Acc();
            var sb = new System.Text.StringBuilder();
            f.Scan(store, (d, k, c) =>
            {
                string o = d.Zones.Names[k.Origin], de = d.Zones.Names[k.Dest];
                bool self = k.Origin == k.Dest;
                if (self && !internalToo)
                    return;
                double v = f.Value(c);
                total.Add(f, d, k, c);
                outTot[o] = (outTot.TryGetValue(o, out double ov) ? ov : 0) + v;
                inTot[de] = (inTot.TryGetValue(de, out double iv) ? iv : 0) + v;
                if (self)
                    intTot[o] = (intTot.TryGetValue(o, out double sv) ? sv : 0) + v;
                sb.Length = 0;
                sb.Append(o).Append('\u0001').Append(de);
                string[] dim = by.Count == 0 ? null : new string[by.Count];
                for (int i = 0; i < by.Count; i++)
                {
                    string val;
                    switch (by[i])
                    {
                        case "class": val = OdConst.AllClasses[k.Cls]; break;
                        case "purpose": val = d.Purposes.Names[k.Purpose]; break;
                        case "purpose_group": val = OdConst.PurposeGroups[d.PurposeGroupIdx()[k.Purpose]]; break;
                        case "slice": val = k.Slice.ToString(CultureInfo.InvariantCulture); break;
                        case "o_type": val = d.Types.Names[k.OType]; break;
                        case "d_type": val = d.Types.Names[k.DType]; break;
                        case "line": val = d.Lines.Names[k.Line]; break;
                        default: val = d.Day.ToString(CultureInfo.InvariantCulture); break;
                    }
                    dim[i] = val;
                    sb.Append('\u0001').Append(val);
                }
                string key = sb.ToString();
                if (!rows.TryGetValue(key, out Row r))
                {
                    r = new Row { Origin = o, Dest = de, Dim = dim };
                    rows[key] = r;
                }
                r.A.Add(f, d, k, c);
            });

            var list = new List<Row>(rows.Values);
            if (min > 0)
                list.RemoveAll(r => r.A.V < min);
            list.Sort((a, b) =>
            {
                int c = b.A.V.CompareTo(a.A.V);
                if (c != 0) return c;
                c = string.CompareOrdinal(a.Origin, b.Origin);
                if (c != 0) return c;
                c = string.CompareOrdinal(a.Dest, b.Dest);
                if (c != 0 || a.Dim == null) return c;
                for (int i = 0; i < a.Dim.Length; i++)
                {
                    c = string.CompareOrdinal(a.Dim[i], b.Dim[i]);
                    if (c != 0) return c;
                }
                return 0;
            });
            bool truncated = list.Count > top;
            int nRows = Math.Min(top, list.Count);

            var book = new ZoneBook(store, f.Days);
            var w = new OdJsonWriter();
            w.Obj();
            f.WriteRequest(w);
            w.Key("by").Arr();
            foreach (string b in by) w.Str(b);
            w.EndArr();
            w.Key("totals").Obj();
            WriteAcc(w, total);
            w.P("value", total.V, Dec(f)).P("rows_total", rows.Count).EndObj();
            WriteModes(w, "modes", total.Cls, total.V, false, f);
            w.Key("rows").Arr();
            var zoneSet = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < nRows; i++)
            {
                Row r = list[i];
                zoneSet.Add(r.Origin);
                zoneSet.Add(r.Dest);
                w.Obj().P("origin", r.Origin).P("destination", r.Dest);
                for (int j = 0; j < by.Count; j++)
                    w.P(by[j], r.Dim[j]);
                WriteAcc(w, r.A);
                w.P("value", r.A.V, Dec(f)).P("share", Share(r.A.V, total.V), 5);
                outTot.TryGetValue(r.Origin, out double ot);
                w.P("share_of_origin", Share(r.A.V, ot), 5);
                if (by.Count == 0 || !by.Contains("class"))
                {
                    string dom = Dominant(r.A.Cls);
                    if (dom != null)
                        w.P("dominant_mode", dom);
                }
                w.EndObj();
            }
            w.EndArr();
            w.P("truncated", truncated).P("rows_returned", nRows);
            w.Key("zones").Arr();
            var names = new List<string>(zoneSet);
            names.Sort(StringComparer.Ordinal);
            foreach (string n in names)
            {
                w.Obj();
                book.Write(w, n);
                outTot.TryGetValue(n, out double o2);
                inTot.TryGetValue(n, out double i2);
                intTot.TryGetValue(n, out double s2);
                w.P("out", o2, Dec(f)).P("in", i2, Dec(f)).P("internal", s2, Dec(f)).EndObj();
            }
            w.EndArr();
            w.Key("notes").Arr()
                .Str("rows are zone pairs (district names; cell_X_Z = 500 m cell outside every district; outside = outside connections), summed over the selected days and slices")
                .Str("trips = unique trips counted once per day; est = expansion estimate; pax = passengers aboard counted vehicles; value = the chosen measure")
                .EndArr();
            w.EndObj();
            return w.ToString();
        }

        // ---------------------------------------------------------------- radar ----

        private sealed class RadarAcc
        {
            public double Out, In, Internal;
            public readonly double[] OutCls = new double[OdConst.AllClasses.Length], InCls = new double[OdConst.AllClasses.Length];
            public readonly double[] OutGrp = new double[OdConst.PurposeGroups.Length], InGrp = new double[OdConst.PurposeGroups.Length];
            public readonly double[] OutSlice = new double[OdConst.Slices], InSlice = new double[OdConst.Slices];
            public readonly double[] OutType = new double[OdConst.TypeAxes.Length], InType = new double[OdConst.TypeAxes.Length];
            public readonly double[] OutCompass = new double[8], InCompass = new double[8];
            public double OutCompassN, InCompassN;
        }

        private static void RadarAdd(RadarAcc ra, bool asOrigin, OdDay d, OdKey k, double v, double bearingKnown, double bearing)
        {
            if (asOrigin)
            {
                ra.Out += v;
                ra.OutCls[k.Cls] += v;
                ra.OutGrp[d.PurposeGroupIdx()[k.Purpose]] += v;
                ra.OutSlice[k.Slice] += v;
                ra.OutType[d.TypeAxisIdx()[k.OType]] += v;
                if (bearingKnown > 0)
                {
                    ra.OutCompass[OdConst.CompassSector(bearing)] += v;
                    ra.OutCompassN += v;
                }
            }
            else
            {
                ra.In += v;
                ra.InCls[k.Cls] += v;
                ra.InGrp[d.PurposeGroupIdx()[k.Purpose]] += v;
                ra.InSlice[k.Slice] += v;
                ra.InType[d.TypeAxisIdx()[k.DType]] += v;
                if (bearingKnown > 0)
                {
                    ra.InCompass[OdConst.CompassSector(bearing)] += v;
                    ra.InCompassN += v;
                }
            }
        }

        private static void WriteAxis(OdJsonWriter w, string key, IList<string> labels, double[] outV, double outTotal, double[] inV, double inTotal, int dec, bool dropEmpty)
        {
            w.Key(key).Obj();
            var idx = new List<int>();
            for (int i = 0; i < labels.Count; i++)
                if (!dropEmpty || outV[i] > 0 || inV[i] > 0)
                    idx.Add(i);
            w.Key("labels").Arr();
            foreach (int i in idx) w.Str(labels[i]);
            w.EndArr();
            w.Key("out").Arr();
            foreach (int i in idx) w.Num(Share(outV[i], outTotal), 4);
            w.EndArr();
            w.Key("in").Arr();
            foreach (int i in idx) w.Num(Share(inV[i], inTotal), 4);
            w.EndArr();
            w.Key("out_n").Arr();
            foreach (int i in idx) w.Num(outV[i], dec);
            w.EndArr();
            w.Key("in_n").Arr();
            foreach (int i in idx) w.Num(inV[i], dec);
            w.EndArr();
            w.EndObj();
        }

        private static string[] _sliceLabels;

        private static string[] SliceLabels()
        {
            if (_sliceLabels == null)
            {
                var l = new string[OdConst.Slices];
                for (int i = 0; i < l.Length; i++)
                    l[i] = OdClock.SliceLabel(i);
                _sliceLabels = l;
            }
            return _sliceLabels;
        }

        private static void WriteRadar(OdJsonWriter w, string zone, RadarAcc ra, OdFilter f)
        {
            int dec = Dec(f);
            w.Obj().P("zone", zone).P("measure", f.Measure).P("out_total", ra.Out, dec).P("in_total", ra.In, dec).P("internal", ra.Internal, dec);
            w.P("self_containment_out", Share(ra.Internal, ra.Out), 4).P("self_containment_in", Share(ra.Internal, ra.In), 4);
            w.Key("axes").Obj();
            WriteAxis(w, "modes", OdConst.AllClasses, ra.OutCls, ra.Out, ra.InCls, ra.In, dec, true);
            WriteAxis(w, "purposes", OdConst.PurposeGroups, ra.OutGrp, ra.Out, ra.InGrp, ra.In, dec, false);
            WriteAxis(w, "time_of_day", SliceLabels(), ra.OutSlice, ra.Out, ra.InSlice, ra.In, dec, false);
            WriteAxis(w, "compass", OdConst.Compass, ra.OutCompass, ra.OutCompassN, ra.InCompass, ra.InCompassN, dec, false);
            WriteAxis(w, "typology", OdConst.TypeAxes, ra.OutType, ra.Out, ra.InType, ra.In, dec, false);
            w.EndObj().EndObj();
        }

        // ---------------------------------------------------------------- od_spider ----

        /// <summary>The query form: parses the query into an OdFilter (Zone, Direction, TopN, Radar included) and calls the typed Spider.</summary>
        public static string Spider(OdStore store, IDictionary<string, string> q) => Spider(store, OdFilter.ParseSpider(q, store));

        /// <summary>One zone's (f.Zone) top f.TopN partners (default 10) for f.Direction out | in | both, mode split, centroids and the radar blocks (f.Radar none | centre | top | all). In-process entry point.</summary>
        public static string Spider(OdStore store, OdFilter f)
        {
            string zone = f.Zone;
            if (string.IsNullOrWhiteSpace(zone))
                throw new OdBadRequest("zone is required (a district name, a cell_X_Z label or outside; od_matrix lists the zones)");
            string direction = OdFilter.OneOf("direction", f.Direction, "both", "out", "in", "both");
            int topN = f.TopOr(10, 100);
            string radarMode = OdFilter.OneOf("radar", f.Radar, "centre", "none", "centre", "center", "top", "all");

            var book = new ZoneBook(store, f.Days);
            string centre = null;
            foreach (string n in book.Names)
                if (string.Equals(n, zone, StringComparison.OrdinalIgnoreCase))
                {
                    centre = n;
                    break;
                }
            bool found = centre != null;
            var similar = new List<string>();
            if (!found)
            {
                // a typo or a zone without trips in these days is not an error (a probe asks for any zone): found=false and the similar names
                foreach (string n in book.Names)
                    if (n.IndexOf(zone, StringComparison.OrdinalIgnoreCase) >= 0 || zone.IndexOf(n, StringComparison.OrdinalIgnoreCase) >= 0)
                        similar.Add(n);
                similar.Sort(StringComparer.Ordinal);
                centre = zone;
            }
            bool hasCentre = book.Pos(centre, out double cx, out double cz);

            var outP = new Dictionary<string, Acc>(StringComparer.Ordinal);
            var inP = new Dictionary<string, Acc>(StringComparer.Ordinal);
            var cOut = new Acc();
            var cIn = new Acc();
            var cSelf = new Acc();
            var radar = new Dictionary<string, RadarAcc>(StringComparer.OrdinalIgnoreCase);
            bool radarAll = radarMode == "top" || radarMode == "all";
            bool radarCentre = radarMode != "none";
            double grand = 0;
            f.Scan(store, (d, k, c) =>
            {
                string o = d.Zones.Names[k.Origin], de = d.Zones.Names[k.Dest];
                double v = f.Value(c);
                grand += v;
                bool oc = string.Equals(o, centre, StringComparison.OrdinalIgnoreCase), dc = string.Equals(de, centre, StringComparison.OrdinalIgnoreCase);
                if (oc)
                {
                    cOut.Add(f, d, k, c);
                    if (dc)
                        cSelf.Add(f, d, k, c);
                    else
                    {
                        if (!outP.TryGetValue(de, out Acc a)) { a = new Acc(); outP[de] = a; }
                        a.Add(f, d, k, c);
                    }
                }
                if (dc)
                {
                    cIn.Add(f, d, k, c);
                    if (!oc)
                    {
                        if (!inP.TryGetValue(o, out Acc a)) { a = new Acc(); inP[o] = a; }
                        a.Add(f, d, k, c);
                    }
                }
                if (radarAll || (radarCentre && (oc || dc)))
                {
                    if (radarAll || oc) RadarFor(radar, o, book, de, true, d, k, v);
                    if (radarAll || dc) RadarFor(radar, de, book, o, false, d, k, v);
                }
            });

            var w = new OdJsonWriter();
            w.Obj();
            f.WriteRequest(w);
            w.P("zone", centre).P("found", found).P("direction", direction).P("top_n", topN);
            if (!found)
            {
                w.Key("similar").Arr();
                for (int i = 0; i < similar.Count && i < 8; i++) w.Str(similar[i]);
                w.EndArr();
            }
            w.Key("centre").Obj();
            book.Write(w, centre);
            w.P("total_out", cOut.V, Dec(f)).P("total_in", cIn.V, Dec(f)).P("internal", cSelf.V, Dec(f))
                .P("self_containment_out", Share(cSelf.V, cOut.V), 4).P("self_containment_in", Share(cSelf.V, cIn.V), 4)
                .P("trips_out", cOut.N, 0).P("trips_in", cIn.N, 0).P("est_out", cOut.Est, 1).P("est_in", cIn.Est, 1)
                .P("share_of_city_out", Share(cOut.V, grand), 5).P("share_of_city_in", Share(cIn.V, grand), 5);
            WriteModes(w, "modes_out", cOut.Cls, cOut.V, false, f);
            WriteModes(w, "modes_in", cIn.Cls, cIn.V, false, f);
            w.EndObj();
            w.P("city_total", grand, Dec(f));
            if (direction == "out" || direction == "both")
            {
                w.Key("out");
                WritePartners(w, outP, cOut, cSelf.V, topN, book, hasCentre, cx, cz, f);
            }
            if (direction == "in" || direction == "both")
            {
                w.Key("in");
                WritePartners(w, inP, cIn, cSelf.V, topN, book, hasCentre, cx, cz, f);
            }
            if (radarMode != "none")
            {
                w.Key("radar").Obj();
                var order = new List<string>();
                order.Add(centre);
                if (radarMode == "top")
                {
                    AddTop(order, outP, topN);
                    AddTop(order, inP, topN);
                }
                else if (radarMode == "all")
                {
                    var all = new List<string>(radar.Keys);
                    all.Sort(StringComparer.Ordinal);
                    foreach (string n in all)
                        if (!order.Contains(n))
                            order.Add(n);
                }
                foreach (string n in order)
                {
                    if (!radar.TryGetValue(n, out RadarAcc ra))
                        continue;
                    w.Key(n);
                    WriteRadar(w, n, ra, f);
                }
                w.EndObj();
            }
            w.Key("notes").Arr()
                .Str("share_of_total = the partner's value / total_out (or total_in), which include the internal trips of the zone; partner rows leave the internal pair out (see centre.internal)")
                .Str("x / z are zone centres (district outline centroid, cell centre, or the mean of the observed trip ends for outside); bearing_deg is 0 = north (+z), clockwise")
                .Str("radar.axes.*.out / in are shares of the zone's trips leaving / arriving (compass: the direction of the other end); out_n / in_n are the values in the chosen measure")
                .EndArr();
            w.EndObj();
            return w.ToString();
        }

        private static void AddTop(List<string> order, Dictionary<string, Acc> partners, int top)
        {
            var l = new List<KeyValuePair<string, Acc>>(partners);
            l.Sort((a, b) => b.Value.V.CompareTo(a.Value.V));
            for (int i = 0; i < l.Count && i < top; i++)
                if (!order.Contains(l[i].Key))
                    order.Add(l[i].Key);
        }

        private static void RadarFor(Dictionary<string, RadarAcc> map, string zone, ZoneBook book, string other, bool asOrigin, OdDay d, OdKey k, double v)
        {
            if (!map.TryGetValue(zone, out RadarAcc ra))
            {
                ra = new RadarAcc();
                map[zone] = ra;
            }
            double known = 0, bearing = 0;
            if (book.Pos(zone, out double zx, out double zz) && book.Pos(other, out double ox, out double oz) && (zx != ox || zz != oz))
            {
                known = 1;
                bearing = Math.Atan2(ox - zx, oz - zz) * 180.0 / Math.PI;
            }
            if (string.Equals(zone, other, StringComparison.OrdinalIgnoreCase))
            {
                // an internal trip counts once as leaving and once as arriving; it has no direction
                ra.Internal += asOrigin ? v : 0;
                known = 0;
            }
            RadarAdd(ra, asOrigin, d, k, v, known, bearing);
        }

        private static void WritePartners(OdJsonWriter w, Dictionary<string, Acc> partners, Acc centreTotal, double internalV, int topN, ZoneBook book,
            bool hasCentre, double cx, double cz, OdFilter f)
        {
            var l = new List<KeyValuePair<string, Acc>>(partners);
            l.Sort((a, b) =>
            {
                int c = b.Value.V.CompareTo(a.Value.V);
                return c != 0 ? c : string.CompareOrdinal(a.Key, b.Key);
            });
            w.Arr();
            double listed = 0;
            double lt = 0, le = 0, lp = 0;
            for (int i = 0; i < l.Count && i < topN; i++)
            {
                string name = l[i].Key;
                Acc a = l[i].Value;
                listed += a.V;
                lt += a.N; le += a.Est; lp += a.Pax;
                w.Obj();
                book.Write(w, name);
                WriteAcc(w, a);
                w.P("value", a.V, Dec(f)).P("share_of_total", Share(a.V, centreTotal.V), 5);
                string dom = Dominant(a.Cls);
                if (dom != null)
                    w.P("dominant_mode", dom);
                WriteModes(w, "modes", a.Cls, a.V, false, f);
                WriteModes(w, "mode_share", a.Cls, a.V, true, f);
                w.Key("purpose_groups").Obj();
                for (int g = 0; g < a.Grp.Length; g++)
                    if (a.Grp[g] > 0)
                        w.Key(OdConst.PurposeGroups[g]).Num(a.Grp[g], Dec(f));
                w.EndObj();
                if (hasCentre && book.Pos(name, out double px, out double pz))
                {
                    w.P("distance_m", Math.Sqrt((px - cx) * (px - cx) + (pz - cz) * (pz - cz)), 0);
                    w.P("bearing_deg", (Math.Atan2(px - cx, pz - cz) * 180.0 / Math.PI + 360.0) % 360.0, 1);
                }
                w.EndObj();
            }
            double restV = 0, restN = 0, restE = 0, restP = 0;
            int restCount = 0;
            for (int i = topN; i < l.Count; i++)
            {
                restV += l[i].Value.V; restN += l[i].Value.N; restE += l[i].Value.Est; restP += l[i].Value.Pax;
                restCount++;
            }
            if (restCount > 0)
            {
                w.Obj().P("zone", "(others)").P("kind", "others").P("zones", restCount).P("trips", restN, 0).P("est", restE, 1).P("pax", restP, 0)
                    .P("value", restV, Dec(f)).P("share_of_total", Share(restV, centreTotal.V), 5).EndObj();
            }
            w.EndArr();
        }

        // ---------------------------------------------------------------- od_compare ----

        private sealed class Side
        {
            public OdFilter F;
            public readonly Dictionary<string, Acc> Pairs = new Dictionary<string, Acc>(StringComparer.Ordinal);
            public readonly Dictionary<string, double> ZoneOut = new Dictionary<string, double>(StringComparer.Ordinal);
            public readonly Dictionary<string, double> ZoneIn = new Dictionary<string, double>(StringComparer.Ordinal);
            public readonly Acc Total = new Acc();
        }

        private static Side Collect(OdStore store, OdFilter f)
        {
            var s = new Side { F = f };
            f.Scan(store, (d, k, c) =>
            {
                string o = d.Zones.Names[k.Origin], de = d.Zones.Names[k.Dest];
                string key = o + "\u0001" + de;
                if (!s.Pairs.TryGetValue(key, out Acc a)) { a = new Acc(); s.Pairs[key] = a; }
                a.Add(f, d, k, c);
                s.Total.Add(f, d, k, c);
                double v = f.Value(c);
                s.ZoneOut[o] = (s.ZoneOut.TryGetValue(o, out double ov) ? ov : 0) + v;
                s.ZoneIn[de] = (s.ZoneIn.TryGetValue(de, out double iv) ? iv : 0) + v;
            });
            return s;
        }

        /// <summary>The query form: day_a / day_b / slice_a / slice_b and the shared filters become two OdFilters.</summary>
        public static string Compare(OdStore store, IDictionary<string, string> q)
        {
            OdFilter fa = OdFilter.ParseCompare(q, store, out OdFilter fb);
            return Compare(store, fa, fb);
        }

        /// <summary>Selection A against selection B (each an OdFilter with its own days and slices; the other filters should be equal). The options (TopN default 50, MinValue, Sort, PerDay, ZonesTop, Measure) are read from A. In-process entry point.</summary>
        public static string Compare(OdStore store, OdFilter fa, OdFilter fb)
        {
            int top = fa.TopOr(50, 1000);
            string sort = OdFilter.OneOf("sort", fa.Sort, "delta", "delta", "share", "a", "b");
            bool perDay = fa.PerDay;
            double minValue = fa.MinValue;
            fb.Measure = fa.Measure;
            Side a = Collect(store, fa), b = Collect(store, fb);
            double da = perDay ? Math.Max(1, fa.Days.Count) : 1.0, db = perDay ? Math.Max(1, fb.Days.Count) : 1.0;
            double ta = a.Total.V / da, tb = b.Total.V / db;
            int dec = Dec(fa) == 0 && perDay ? 1 : Dec(fa);

            var keys = new HashSet<string>(a.Pairs.Keys, StringComparer.Ordinal);
            keys.UnionWith(b.Pairs.Keys);
            var rows = new List<(string key, double va, double vb)>();
            foreach (string key in keys)
            {
                double va = a.Pairs.TryGetValue(key, out Acc x) ? x.V / da : 0;
                double vb = b.Pairs.TryGetValue(key, out Acc y) ? y.V / db : 0;
                if (Math.Max(va, vb) < minValue)
                    continue;
                rows.Add((key, va, vb));
            }
            Func<(string key, double va, double vb), double> rank;
            if (sort == "share") rank = r => Math.Abs(Share(r.vb, tb) - Share(r.va, ta));
            else if (sort == "a") rank = r => r.va;
            else if (sort == "b") rank = r => r.vb;
            else rank = r => Math.Abs(r.vb - r.va);
            rows.Sort((p, r) =>
            {
                int c = rank(r).CompareTo(rank(p));
                return c != 0 ? c : string.CompareOrdinal(p.key, r.key);
            });

            var book = new ZoneBook(store, fa.Days);
            var book2 = new ZoneBook(store, fb.Days);
            var w = new OdJsonWriter();
            w.Obj();
            w.Key("a").Obj();
            fa.WriteRequest(w);
            w.P("days_with_data", fa.Days.Count).P("total", ta, dec).P("total_raw", a.Total.V, Dec(fa)).EndObj();
            w.Key("b").Obj();
            fb.WriteRequest(w);
            w.P("days_with_data", fb.Days.Count).P("total", tb, dec).P("total_raw", b.Total.V, Dec(fb)).EndObj();
            w.P("measure", fa.Measure).P("per_day", perDay).P("sort", sort);
            bool overlap = false;
            foreach (int d in fa.Days)
                if (fb.Days.Contains(d)) overlap = true;
            w.P("overlapping_days", overlap);
            w.P("total_delta", tb - ta, dec).P("total_delta_pct", ta > 0 ? (tb - ta) / ta * 100.0 : double.NaN, 2);

            w.Key("rows").Arr();
            int n = Math.Min(top, rows.Count);
            for (int i = 0; i < n; i++)
            {
                var r = rows[i];
                int sep = r.key.IndexOf('\u0001');
                w.Obj().P("origin", r.key.Substring(0, sep)).P("destination", r.key.Substring(sep + 1));
                w.P("a", r.va, dec).P("b", r.vb, dec).P("delta", r.vb - r.va, dec);
                if (r.va > 0)
                    w.P("delta_pct", (r.vb - r.va) / r.va * 100.0, 1);
                else
                    w.Key("delta_pct").Null();
                w.P("share_a", Share(r.va, ta), 5).P("share_b", Share(r.vb, tb), 5).P("share_delta_pp", (Share(r.vb, tb) - Share(r.va, ta)) * 100.0, 3).EndObj();
            }
            w.EndArr();
            w.P("rows_total", rows.Count).P("truncated", rows.Count > n);

            w.Key("mode_share").Arr();
            for (int c = 0; c < OdConst.AllClasses.Length; c++)
            {
                double va = a.Total.Cls[c] / da, vb = b.Total.Cls[c] / db;
                if (va <= 0 && vb <= 0)
                    continue;
                w.Obj().P("class", OdConst.AllClasses[c]).P("a", va, dec).P("b", vb, dec).P("share_a", Share(va, ta), 5).P("share_b", Share(vb, tb), 5)
                    .P("shift_pp", (Share(vb, tb) - Share(va, ta)) * 100.0, 3).EndObj();
            }
            w.EndArr();

            // zones: trips touching the zone (leaving plus arriving), and the share of the city total
            var zn = new HashSet<string>(a.ZoneOut.Keys, StringComparer.Ordinal);
            zn.UnionWith(a.ZoneIn.Keys); zn.UnionWith(b.ZoneOut.Keys); zn.UnionWith(b.ZoneIn.Keys);
            var zrows = new List<(string name, double za, double zb)>();
            foreach (string name in zn)
            {
                double za = ((a.ZoneOut.TryGetValue(name, out double ao) ? ao : 0) + (a.ZoneIn.TryGetValue(name, out double ai) ? ai : 0)) / da;
                double zb = ((b.ZoneOut.TryGetValue(name, out double bo) ? bo : 0) + (b.ZoneIn.TryGetValue(name, out double bi) ? bi : 0)) / db;
                zrows.Add((name, za, zb));
            }
            Func<(string name, double za, double zb), double> zd = r => r.zb - r.za;
            zrows.Sort((p, r) =>
            {
                int c = zd(r).CompareTo(zd(p));
                return c != 0 ? c : string.CompareOrdinal(p.name, r.name);
            });
            if (fa.ZonesTop < 1 || fa.ZonesTop > 100)
                throw new OdBadRequest("zones_top must be 1..100");
            int zTop = fa.ZonesTop;
            w.Key("zones").Obj();
            w.Key("gained").Arr();
            for (int i = 0; i < zrows.Count && i < zTop; i++)
                if (zd(zrows[i]) > 0) WriteZoneDelta(w, zrows[i].name, zrows[i].za, zrows[i].zb, ta, tb, dec, book, book2);
            w.EndArr();
            w.Key("lost").Arr();
            for (int i = zrows.Count - 1, c = 0; i >= 0 && c < zTop; i--, c++)
                if (zd(zrows[i]) < 0) WriteZoneDelta(w, zrows[i].name, zrows[i].za, zrows[i].zb, ta, tb, dec, book, book2);
            w.EndArr();
            w.EndObj();
            w.Key("notes").Arr()
                .Str("with per_day=1 (default) each side is divided by its number of days with data, so ranges of different length compare; a day in progress counts as a whole day")
                .Str("slice_a / slice_b (default: slice) pick the time-of-day slices of each side; a slice-matched comparison uses the same slice on both")
                .Str("share_delta_pp = change of the pair's share of its side's total in percentage points; zones.gained / lost rank zones by the change of trips touching them")
                .EndArr();
            w.EndObj();
            return w.ToString();
        }

        private static void WriteZoneDelta(OdJsonWriter w, string name, double za, double zb, double ta, double tb, int dec, ZoneBook b1, ZoneBook b2)
        {
            w.Obj();
            (b1.Has(name) ? b1 : b2).Write(w, name);
            w.P("a", za, dec).P("b", zb, dec).P("delta", zb - za, dec);
            if (za > 0)
                w.P("delta_pct", (zb - za) / za * 100.0, 1);
            else
                w.Key("delta_pct").Null();
            w.P("share_a", Share(za, ta * 2), 5).P("share_b", Share(zb, tb * 2), 5).EndObj();
        }
    }
}
