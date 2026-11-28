using System;
using System.Collections.Generic;
using System.Globalization;

namespace CS2Od
{
    /// <summary>
    /// The filter of a read: days, slice range, class / purpose / typology / line / zone lists, and the measure. Parsed from the query of the read.
    /// day: latest (default) | N | N-M | all | latest-K (K days before the latest); slice: N | N-M (0..11, two game hours each);
    /// class: comma list of recorded classes; purpose: purpose names (going_to_work ...) or groups (work school shopping home leisure service other);
    /// o_type / d_type / type: typologies (res = every res_*), type = either end; line: substring of a transit line name; origin / dest / any_zone: zone names (any_zone = either end);
    /// measure: trips (unique trips counted) | est (expansion estimate of all trips) | pax (passengers aboard vehicles).
    /// </summary>
    public sealed class OdFilter
    {
        public List<int> Days = new List<int>();
        public string DayText = "latest";
        public List<int> MissingDays = new List<int>();
        public int SliceFrom, SliceTo = OdConst.Slices - 1;
        public HashSet<string> Classes, Purposes, OTypes, DTypes, AnyTypes, Origins, Dests, AnyZones;
        public string Line;
        public string Measure = "trips";

        // ---- options of the reads (the in-process API sets them directly; the query parsers fill them from the query dictionary) ----
        /// <summary>Rows / partners to return; 0 = the read's own default (matrix 200, spider 10, compare 50).</summary>
        public int TopN;
        /// <summary>Rows below this value (in the chosen measure) are dropped (matrix, compare).</summary>
        public double MinValue;
        /// <summary>Matrix: extra dimensions (class purpose purpose_group slice o_type d_type line day).</summary>
        public List<string> By = new List<string>();
        /// <summary>Matrix: false leaves the trips inside one zone out.</summary>
        public bool Internal = true;
        /// <summary>Spider: the centre zone (a district name, cell_X_Z or outside).</summary>
        public string Zone;
        /// <summary>Spider: out | in | both.</summary>
        public string Direction = "both";
        /// <summary>Spider: none | centre | top | all.</summary>
        public string Radar = "centre";
        /// <summary>Compare: delta | share | a | b.</summary>
        public string Sort = "delta";
        /// <summary>Compare: divide each side by its number of days.</summary>
        public bool PerDay = true;
        /// <summary>Compare: zones listed under gained / lost.</summary>
        public int ZonesTop = 10;

        /// <summary>A filter for the days named by dayText (latest, N, N-M, all, latest-K) and no other restriction.</summary>
        public static OdFilter ForDays(OdStore store, string dayText)
        {
            var f = new OdFilter();
            f.SelectDays(dayText ?? "latest", store);
            return f;
        }

        /// <summary>Replaces Days with the recorded days named by text (latest, N, N-M, all, latest-K).</summary>
        public void SelectDays(string text, OdStore store)
        {
            DayText = text;
            ResolveDays(text, store);
        }

        /// <summary>Count limit: TopN, or def when 0; a value outside 1..max is a bad request.</summary>
        public int TopOr(int def, int max)
        {
            if (TopN == 0)
                return def;
            if (TopN < 1 || TopN > max)
                throw new OdBadRequest("top / top_n must be a whole number 1.." + max);
            return TopN;
        }

        public static string OneOf(string what, string value, string def, params string[] allowed)
        {
            string s = (string.IsNullOrWhiteSpace(value) ? def : value.Trim()).ToLowerInvariant();
            if (Array.IndexOf(allowed, s) < 0)
                throw new OdBadRequest(what + " must be one of " + string.Join(", ", allowed));
            return s;
        }

        private static int IntOpt(IDictionary<string, string> q, string key, int def, int lo, int hi)
        {
            string s = Get(q, key);
            if (s == null)
                return def;
            if (!int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) || v < lo || v > hi)
                throw new OdBadRequest(key + " must be a whole number " + lo + ".." + hi);
            return v;
        }

        private static double MinOpt(IDictionary<string, string> q)
        {
            string s = Get(q, "min");
            if (s == null)
                return 0;
            if (!double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double v))
                throw new OdBadRequest("min must be a number");
            return v;
        }

        /// <summary>od_matrix query: the filters plus top, min, by, internal.</summary>
        public static OdFilter ParseMatrix(IDictionary<string, string> q, OdStore store)
        {
            OdFilter f = Parse(q, store);
            f.TopN = IntOpt(q, "top", 0, 1, 5000);
            f.MinValue = MinOpt(q);
            string by = Get(q, "by");
            if (by != null)
                f.By.AddRange(by.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries));
            f.Internal = (Get(q, "internal") ?? "1") != "0";
            return f;
        }

        /// <summary>od_spider query: the filters plus zone, direction, top_n (or top), radar.</summary>
        public static OdFilter ParseSpider(IDictionary<string, string> q, OdStore store)
        {
            OdFilter f = Parse(q, store);
            f.Zone = Get(q, "zone");
            f.Direction = OneOf("direction", Get(q, "direction"), "both", "out", "in", "both");
            f.TopN = IntOpt(q, "top_n", IntOpt(q, "top", 0, 1, 100), 1, 100);
            f.Radar = OneOf("radar", Get(q, "radar"), "centre", "none", "centre", "center", "top", "all");
            return f;
        }

        /// <summary>od_compare query: day_a (required), day_b (default latest), slice (both) or slice_a / slice_b, the shared filters and the options; returns A and B as out.</summary>
        public static OdFilter ParseCompare(IDictionary<string, string> q, OdStore store, out OdFilter b)
        {
            var qa = new Dictionary<string, string>(q, StringComparer.OrdinalIgnoreCase);
            var qb = new Dictionary<string, string>(q, StringComparer.OrdinalIgnoreCase);
            if (Get(q, "slice_a") != null) qa["slice"] = Get(q, "slice_a");
            if (Get(q, "slice_b") != null) qb["slice"] = Get(q, "slice_b");
            if (Get(q, "day_a") == null && Get(q, "day_a_from") == null)
                throw new OdBadRequest("day_a is required: the first day selection (N, N-M, latest, latest-K); day_b the second (default latest)");
            OdFilter a = Parse(qa, store, "day_a", "slice");
            b = Parse(qb, store, "day_b", "slice", "latest");
            a.TopN = IntOpt(q, "top", 0, 1, 1000);
            a.Sort = OneOf("sort", Get(q, "sort"), "delta", "delta", "share", "a", "b");
            a.PerDay = (Get(q, "per_day") ?? "1") != "0";
            a.MinValue = MinOpt(q);
            a.ZonesTop = IntOpt(q, "zones_top", 10, 1, 100);
            return a;
        }

        public static string Get(IDictionary<string, string> q, string key)
        {
            return q != null && q.TryGetValue(key, out string v) && !string.IsNullOrWhiteSpace(v) ? v.Trim() : null;
        }

        public static OdFilter Parse(IDictionary<string, string> q, OdStore store, string dayKey = "day", string sliceKey = "slice", string dayDefault = "latest")
        {
            var f = new OdFilter();
            string dayText = Get(q, dayKey);
            if (dayText == null)
            {
                string a = Get(q, dayKey + "_from"), b = Get(q, dayKey + "_to");
                if (a != null || b != null)
                    dayText = (a ?? b) + "-" + (b ?? a);
            }
            f.DayText = dayText ?? dayDefault;
            f.ResolveDays(f.DayText, store);
            ParseSlices(q, sliceKey, out f.SliceFrom, out f.SliceTo);
            f.Classes = List(q, "class", OdConst.AllClasses, "class");
            f.Purposes = List(q, "purpose", null, "purpose");
            f.OTypes = Types(q, "o_type");
            f.DTypes = Types(q, "d_type");
            f.AnyTypes = Types(q, "type");
            f.Origins = ZoneList(q, "origin");
            f.Dests = ZoneList(q, "dest");
            f.AnyZones = ZoneList(q, "any_zone");
            string line = Get(q, "line");
            f.Line = line == null ? null : line.ToLowerInvariant();
            string m = (Get(q, "measure") ?? "trips").ToLowerInvariant();
            if (m != "trips" && m != "est" && m != "pax")
                throw new OdBadRequest("measure must be trips, est or pax");
            f.Measure = m;
            return f;
        }

        public static void ParseSlices(IDictionary<string, string> q, string key, out int from, out int to)
        {
            from = 0;
            to = OdConst.Slices - 1;
            string s = Get(q, key);
            if (s == null)
            {
                string a = Get(q, key + "_from"), b = Get(q, key + "_to");
                if (a == null && b == null)
                    return;
                s = (a ?? "0") + "-" + (b ?? (OdConst.Slices - 1).ToString(CultureInfo.InvariantCulture));
            }
            if (!TryRange(s, out from, out to) || from < 0 || to >= OdConst.Slices || from > to)
                throw new OdBadRequest(key + " must be N or N-M with 0 <= N <= M <= " + (OdConst.Slices - 1) + " (slices of " + OdConst.SliceHours + " game hours: 0 = 00-02)");
        }

        public static bool TryRange(string s, out int from, out int to)
        {
            from = to = 0;
            int dash = s.IndexOf('-', Math.Min(1, s.Length));
            if (dash < 0)
            {
                if (!int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out from))
                    return false;
                to = from;
                return true;
            }
            return int.TryParse(s.Substring(0, dash), NumberStyles.Integer, CultureInfo.InvariantCulture, out from) &&
                   int.TryParse(s.Substring(dash + 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out to);
        }

        private void ResolveDays(string text, OdStore store)
        {
            Days.Clear();
            MissingDays.Clear();
            string t = text.Trim().ToLowerInvariant();
            List<OdDayInfo> all = store.Days();
            if (all.Count == 0)
                return;
            int latest = all[all.Count - 1].Day;
            if (t == "all")
            {
                foreach (OdDayInfo i in all) Days.Add(i.Day);
                return;
            }
            if (t == "latest" || t == "today")
            {
                Days.Add(latest);
                return;
            }
            if (t.StartsWith("latest-", StringComparison.Ordinal))
            {
                if (!int.TryParse(t.Substring(7), NumberStyles.Integer, CultureInfo.InvariantCulture, out int back) || back < 0)
                    throw new OdBadRequest("day: latest-K needs a whole number K");
                AddIfPresent(all, latest - back);
                return;
            }
            if (!TryRange(t, out int a, out int b) || a > b)
                throw new OdBadRequest("day must be latest, latest-K, all, N or N-M (game day numbers: od_days lists them)");
            if (b - a > 400)
                throw new OdBadRequest("day range is too long (at most 400 days)");
            for (int d = a; d <= b; d++)
                AddIfPresent(all, d);
        }

        private void AddIfPresent(List<OdDayInfo> all, int day)
        {
            foreach (OdDayInfo i in all)
                if (i.Day == day)
                {
                    Days.Add(day);
                    return;
                }
            MissingDays.Add(day);
        }

        // comma lists, lower-cased; class values are validated
        private static HashSet<string> List(IDictionary<string, string> q, string key, string[] allowed, string what)
        {
            string s = Get(q, key);
            if (s == null)
                return null;
            var set = new HashSet<string>(StringComparer.Ordinal);
            foreach (string raw in s.Split(new[] { ',', ';', '|' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string n = raw.Trim().ToLowerInvariant();
                if (n.Length == 0)
                    continue;
                if (n == "all")
                    return null;
                if (allowed != null && Array.IndexOf(allowed, n) < 0)
                    throw new OdBadRequest(what + ": unknown value '" + n + "' (use " + string.Join(", ", allowed) + ")");
                set.Add(n);
            }
            return set.Count == 0 ? null : set;
        }

        private static HashSet<string> Types(IDictionary<string, string> q, string key)
        {
            HashSet<string> set = List(q, key, null, key);
            if (set == null)
                return null;
            foreach (string t in set)
                if (t != "res" && Array.IndexOf(OdConst.Typologies, t) < 0)
                    throw new OdBadRequest(key + ": unknown typology '" + t + "' (use res or " + string.Join(", ", OdConst.Typologies) + ")");
            return set;
        }

        private static HashSet<string> ZoneList(IDictionary<string, string> q, string key)
        {
            string s = Get(q, key);
            if (s == null)
                return null;
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string raw in s.Split(new[] { ';', '|' }, StringSplitOptions.RemoveEmptyEntries))
                if (raw.Trim().Length > 0)
                    set.Add(raw.Trim());
            return set.Count == 0 ? null : set;
        }

        public bool PurposeOk(string purpose)
        {
            return Purposes == null || Purposes.Contains(purpose) || Purposes.Contains(OdConst.PurposeGroup(purpose));
        }

        private static bool TypeOk(HashSet<string> set, string typology)
        {
            if (set == null)
                return true;
            foreach (string f in set)
                if (OdTypology.Matches(typology, f))
                    return true;
            return false;
        }

        public bool LineOk(string line)
        {
            return Line == null || (line != null && line.ToLowerInvariant().IndexOf(Line, StringComparison.Ordinal) >= 0);
        }

        /// <summary>Per-day lookup tables so that a cell test is a few array reads.</summary>
        public sealed class Mask
        {
            public bool[] Cls, Pur, OT, DT, Line, Org, Dst, ZoneAny;
            public bool NeedType, NeedZone;
            public bool AnyTypeFilter;
            public bool[] AnyTypeOk;
        }

        public Mask BuildMask(OdDay d)
        {
            var m = new Mask();
            if (Classes != null)
            {
                m.Cls = new bool[OdConst.AllClasses.Length];
                for (int i = 0; i < m.Cls.Length; i++)
                    m.Cls[i] = Classes.Contains(OdConst.AllClasses[i]);
            }
            if (Purposes != null)
            {
                m.Pur = new bool[d.Purposes.Count];
                for (int i = 0; i < m.Pur.Length; i++)
                    m.Pur[i] = PurposeOk(d.Purposes.Names[i]);
            }
            if (OTypes != null)
            {
                m.OT = new bool[d.Types.Count];
                for (int i = 0; i < m.OT.Length; i++)
                    m.OT[i] = TypeOk(OTypes, d.Types.Names[i]);
            }
            if (DTypes != null)
            {
                m.DT = new bool[d.Types.Count];
                for (int i = 0; i < m.DT.Length; i++)
                    m.DT[i] = TypeOk(DTypes, d.Types.Names[i]);
            }
            if (AnyTypes != null)
            {
                m.AnyTypeFilter = true;
                m.AnyTypeOk = new bool[d.Types.Count];
                for (int i = 0; i < m.AnyTypeOk.Length; i++)
                    m.AnyTypeOk[i] = TypeOk(AnyTypes, d.Types.Names[i]);
            }
            if (Line != null)
            {
                m.Line = new bool[d.Lines.Count];
                for (int i = 0; i < m.Line.Length; i++)
                    m.Line[i] = LineOk(d.Lines.Names[i]);
            }
            if (Origins != null)
            {
                m.Org = new bool[d.Zones.Count];
                for (int i = 0; i < m.Org.Length; i++)
                    m.Org[i] = Origins.Contains(d.Zones.Names[i]);
            }
            if (Dests != null)
            {
                m.Dst = new bool[d.Zones.Count];
                for (int i = 0; i < m.Dst.Length; i++)
                    m.Dst[i] = Dests.Contains(d.Zones.Names[i]);
            }
            if (AnyZones != null)
            {
                m.ZoneAny = new bool[d.Zones.Count];
                for (int i = 0; i < m.ZoneAny.Length; i++)
                    m.ZoneAny[i] = AnyZones.Contains(d.Zones.Names[i]);
            }
            return m;
        }

        public bool Pass(Mask m, ref OdKey k)
        {
            if (k.Slice < SliceFrom || k.Slice > SliceTo)
                return false;
            if (m.Cls != null && !m.Cls[k.Cls]) return false;
            if (m.Pur != null && !m.Pur[k.Purpose]) return false;
            if (m.OT != null && !m.OT[k.OType]) return false;
            if (m.DT != null && !m.DT[k.DType]) return false;
            if (m.AnyTypeFilter && !m.AnyTypeOk[k.OType] && !m.AnyTypeOk[k.DType]) return false;
            if (m.Line != null && !m.Line[k.Line]) return false;
            if (m.Org != null && !m.Org[k.Origin]) return false;
            if (m.Dst != null && !m.Dst[k.Dest]) return false;
            if (m.ZoneAny != null && !m.ZoneAny[k.Origin] && !m.ZoneAny[k.Dest]) return false;
            return true;
        }

        public double Value(in OdCell c)
        {
            return Measure == "est" ? c.Est : Measure == "pax" ? c.Pax : c.N;
        }

        public void Scan(OdStore store, Action<OdDay, OdKey, OdCell> act)
        {
            foreach (int day in Days)
            {
                OdDay d = store.Get(day, false);
                if (d == null)
                    continue;
                Mask m = BuildMask(d);
                foreach (KeyValuePair<ulong, OdCell> kv in d.Cells)
                {
                    OdKey k = OdKey.Unpack(kv.Key);
                    if (!Pass(m, ref k))
                        continue;
                    act(d, k, kv.Value);
                }
            }
        }

        public void WriteRequest(OdJsonWriter w)
        {
            w.Key("request").Obj();
            w.P("day", DayText);
            w.Key("days").Arr();
            foreach (int d in Days) w.Int(d);
            w.EndArr();
            if (MissingDays.Count > 0)
            {
                w.Key("missing_days").Arr();
                foreach (int d in MissingDays) w.Int(d);
                w.EndArr();
            }
            w.P("slice_from", SliceFrom).P("slice_to", SliceTo).P("measure", Measure);
            WriteSet(w, "class", Classes);
            WriteSet(w, "purpose", Purposes);
            WriteSet(w, "o_type", OTypes);
            WriteSet(w, "d_type", DTypes);
            WriteSet(w, "type", AnyTypes);
            WriteSet(w, "origin", Origins);
            WriteSet(w, "dest", Dests);
            WriteSet(w, "any_zone", AnyZones);
            if (Line != null)
                w.P("line", Line);
            w.EndObj();
        }

        private static void WriteSet(OdJsonWriter w, string key, HashSet<string> set)
        {
            if (set == null)
                return;
            var l = new List<string>(set);
            l.Sort(StringComparer.Ordinal);
            w.Key(key).Arr();
            foreach (string s in l) w.Str(s);
            w.EndArr();
        }
    }
}
