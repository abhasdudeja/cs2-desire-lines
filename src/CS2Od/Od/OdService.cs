using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace CS2Od
{
    /// <summary>
    /// The one object a host talks to: five reads (Days, Matrix, Spider, Compare, Status) and one action (Set). All methods take the query as a case-insensitive
    /// dictionary and return the JSON text of the body (the host puts it under od_days, od_matrix, od_spider, od_compare, od_status, od_recorder_set); malformed input throws OdBadRequest, a module that cannot answer throws OdUnavailable. Game-free: the game
    /// system (OdRecorderSystem) owns one instance and feeds it the clock.
    /// </summary>
    public sealed class OdService
    {
        /// <summary>The instance of the running system, or null before the system exists / after it was destroyed.</summary>
        public static OdService Instance;

        public readonly OdRecorderCore Core;
        public readonly OdStore Store;

        // set by the game system every tick
        public bool CityActive;
        public long Frame;
        public int Day;
        public double Hour;

        public OdService(OdStore store, OdRecorderCore core)
        {
            Store = store;
            Core = core;
        }

        /// <summary>
        /// The service over a data root with one folder per city. The store starts unbound (no city's data is shown) until the game layer tells the recorder which city is loaded
        /// (OdRecorderCore.BindCity). Day files left in the root by versions without city keys are moved to the folder "_legacy"; keep_days is applied to every city folder.
        /// </summary>
        public static OdService Create(string dataRoot, Func<DateTime> now = null)
        {
            var store = new OdStore(null);
            OdCities cities = new OdCities(dataRoot);
            if (now != null)
                cities.Now = now;
            var core = new OdRecorderCore(store, cities);
            core.LoadSettings();
            if (cities.HasDisk)
            {
                try
                {
                    cities.MigrateLegacy();
                    cities.PruneAll(core.Settings.KeepDays);
                    cities.EnforceCap(core.Settings.MaxDiskBytes, null, null, 0, int.MinValue);
                }
                catch (Exception ex)
                {
                    core.LastError = "start-up clean-up: " + ex.Message;
                }
            }
            return new OdService(store, core);
        }

        public static IDictionary<string, string> Query(IEnumerable<KeyValuePair<string, string>> raw)
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (raw != null)
                foreach (KeyValuePair<string, string> kv in raw)
                    d[kv.Key] = kv.Value;
            return d;
        }

        /// <summary>{"root": body}: a host that wants the whole reply text can wrap the bodies the methods return.</summary>
        public static string Wrap(string root, string body) => "{\"" + root + "\":" + body + "}";

        // ---------------------------------------------------------------- reads ----

        // The in-process API (the UI calls these; see docs/OD_STORE.md "In-process API for the UI"): typed filters in, JSON text of the body out. The query reads below them
        // parse their query into the same OdFilter and call the same methods, so a UI panel and /state/od_* give identical answers.

        /// <summary>The recorded days (counts, closed flag, per-class coverage, file size, slice labels).</summary>
        public string Days() => WithFrame(OdQueries.Days(Store, Core.Settings, Core.Current != null ? Core.Current.Day : Day));

        /// <summary>Every city with recorded data (name, days, size on disk, last played) and the overall disk numbers.</summary>
        public string Cities()
        {
            var w = new OdJsonWriter();
            w.Obj();
            w.P("current", Core.CityKey).P("disk_cap_mb", Core.Settings.MaxDiskMb).P("cap_freed_bytes", Core.CapFreedBytes);
            w.P("directory", Core.Cities != null ? Core.Cities.Root : Store.Directory);
            w.Key("cities").Arr();
            long total = 0;
            if (Core.Cities != null)
            {
                foreach (OdCityInfo c in Core.Cities.List(Core.CityKey))
                {
                    total += c.Bytes;
                    w.Obj().P("key", c.Key).P("name", c.Name).P("map", c.Map).P("source", c.Source).P("current", c.Current).P("days", c.Days).P("files", c.Files).P("branches", c.Branches)
                        .P("first_day", c.FirstDay).P("last_day", c.LastDay).P("bytes", c.Bytes).P("first_seen", c.FirstSeen).P("last_seen", c.LastSeen).P("game_version", c.GameVersion)
                        .P("legacy", c.Key == OdCities.LegacyKey).EndObj();
                }
            }
            else
            {
                // the single-folder mode (the demo city): one entry for what the store holds
                List<OdDayInfo> days = Store.Days();
                long bytes = 0;
                foreach (OdDayInfo i in days) bytes += i.Bytes;
                total = bytes;
                w.Obj().P("key", Store.Meta.Key.Length > 0 ? Store.Meta.Key : "demo").P("name", Store.Meta.Name.Length > 0 ? Store.Meta.Name : "Demo city").P("map", Store.Meta.Map).P("source", "demo").P("current", true)
                    .P("days", days.Count).P("files", days.Count).P("branches", Store.Branches().Count).P("first_day", days.Count > 0 ? days[0].Day : -1).P("last_day", days.Count > 0 ? days[days.Count - 1].Day : -1)
                    .P("bytes", bytes).P("first_seen", Store.Meta.FirstSeen).P("last_seen", Store.Meta.LastSeen).P("game_version", Store.Meta.GameVersion).P("legacy", false).EndObj();
            }
            w.EndArr();
            w.P("total_bytes", total);
            w.Key("notes").Arr()
                .Str("one folder per city, named by the game's session id of the playthrough; deleting a city removes its folder with all its days and timelines")
                .Str("the overall disk cap deletes the oldest days of the least recently played city first")
                .EndArr();
            w.EndObj();
            return w.ToString();
        }

        /// <summary>Zone-pair rows. Build the filter with OdFilter.ForDays(Store, "latest") and set the public fields (SliceFrom/SliceTo, Classes, Purposes, OTypes, DTypes, Origins, Dests, Line, MinValue, TopN, ...).</summary>
        public string Matrix(OdFilter f) => WithFrame(OdQueries.Matrix(Store, f));

        /// <summary>One zone's partners: f.Zone, f.Direction, f.TopN, f.Radar plus the same filters.</summary>
        public string Spider(OdFilter f) => WithFrame(OdQueries.Spider(Store, f));

        /// <summary>Selection a against selection b.</summary>
        public string Compare(OdFilter a, OdFilter b) => WithFrame(OdQueries.Compare(Store, a, b));

        /// <summary>Recorder state, cycle cost, per-class coverage.</summary>
        public string Status() => StatusBody();

        /// <summary>A filter for these days (latest, N, N-M, all, latest-K) over this service's store.</summary>
        public OdFilter NewFilter(string days = "latest") => OdFilter.ForDays(Store, days);

        /// <summary>True when the recorder is switched on.</summary>
        public bool RecorderEnabled => Core.Settings.Enabled;

        // ---- the query forms: query dictionary -> OdFilter -> the methods above ----
        public string Days(IDictionary<string, string> q) => Days();
        public string Cities(IDictionary<string, string> q) => Cities();
        public string Matrix(IDictionary<string, string> q) => Matrix(OdFilter.ParseMatrix(q, Store));
        public string Spider(IDictionary<string, string> q) => Spider(OdFilter.ParseSpider(q, Store));
        public string Compare(IDictionary<string, string> q)
        {
            OdFilter a = OdFilter.ParseCompare(q, Store, out OdFilter b);
            return Compare(a, b);
        }

        public string Status(IDictionary<string, string> q) => Status();

        // body is an object text "{...}": add frame and day first
        private string WithFrame(string body)
        {
            return "{\"frame\":" + Frame.ToString(CultureInfo.InvariantCulture) + ",\"game_day\":" + Day.ToString(CultureInfo.InvariantCulture) + "," + body.Substring(1);
        }

        // ---------------------------------------------------------------- status ----

        private static void WriteCycle(OdJsonWriter w, string key, OdCycleStats c)
        {
            w.Key(key);
            if (c == null)
            {
                w.Null();
                return;
            }
            w.Obj().P("frame", c.Frame).P("day", c.Day).P("hour", c.Hour, 2).P("slice", c.Slice).P("ms", c.Ms, 2).P("max_tick_ms", c.MaxTickMs, 2).P("ticks", c.Ticks)
                .P("groups", c.Groups).P("movers", c.Movers).P("counted_new", c.Counted).P("duplicates", c.Duplicates).P("skipped", c.Skipped).P("errors", c.Errors);
            w.Key("skipped_by_reason").Obj();
            for (int i = 0; i < c.SkipReason.Length; i++)
                if (c.SkipReason[i] > 0)
                    w.P(OdConst.SkipReasons[i], c.SkipReason[i]);
            w.EndObj();
            w.Key("skipped_by_class").Obj();
            for (int i = 0; i < c.SkipByClass.Length; i++)
                if (c.SkipByClass[i] > 0)
                    w.P(OdConst.AllClasses[i], c.SkipByClass[i]);
            w.EndObj();
            w.Key("movers_by_class").Obj();
            for (int i = 0; i < c.ByClass.Length; i++)
                if (c.ByClass[i] > 0)
                    w.P(OdConst.AllClasses[i], c.ByClass[i]);
            w.EndObj().EndObj();
        }

        public string StatusBody()
        {
            OdSettings s = Core.Settings;
            OdDay cur = Core.Current;
            var w = new OdJsonWriter();
            w.Obj();
            w.P("frame", Frame).P("game_day", Day).P("hour", Hour, 2).P("city_active", CityActive);
            w.P("enabled", s.Enabled).P("interval_game_minutes", s.IntervalMin).P("keep_days", s.KeepDays).P("max_disk_mb", s.MaxDiskMb).P("budget_ms", s.BudgetMs, 2)
                .P("idle_reason", Core.IdleReason).P("cycle_in_progress", Core.Cycle != null).P("cycles_run", Core.CyclesRun);
            w.Key("city").Obj().P("bound", Core.CityKey != null || !Core.NeedsCity).P("key", Core.CityKey).P("name", Store.Meta.Name).P("source", Store.Meta.Source)
                .P("branch", cur != null ? cur.Branch : Store.WriteBranch).P("view_branch", Store.EffectiveViewBranch).P("branches", Store.Branches().Count);
            if (Core.BranchNotice != null)
                w.P("branch_notice", Core.BranchNotice);
            w.EndObj();
            w.Key("classes").Arr();
            foreach (string c in s.Classes) w.Str(c);
            w.EndArr();
            WriteCycle(w, "last_cycle", Core.Last);
            WriteCycle(w, "worst_cycle", Core.Worst);
            w.P("worst_cycle_ms", Core.Worst != null ? Core.Worst.Ms : 0.0, 2).P("last_cycle_ms", Core.Last != null ? Core.Last.Ms : 0.0, 2)
                .P("worst_tick_ms", Core.WorstTickMs, 2);
            w.Key("today").Obj();
            if (cur != null)
            {
                w.P("day", cur.Day).P("trips", cur.Trips).P("est", cur.Est, 1).P("cells", cur.Cells.Count).P("zones", cur.Zones.Count - 1).P("cycles", cur.Cycles)
                    .P("dropped", cur.Dropped).P("dedupe_set", cur.Seen.Count).P("dedupe_bytes", cur.Seen.Bytes).P("first_frame", cur.FirstFrame).P("last_frame", cur.LastFrame);
                w.Key("slice_cycles").Arr();
                foreach (int v in cur.SliceCycles) w.Int(v);
                w.EndArr();
                w.Key("coverage").Obj();
                for (int i = 0; i < OdConst.AllClasses.Length; i++)
                {
                    if (cur.ClsCounted[i] <= 0 && cur.ClsSeen[i] <= 0)
                        continue;
                    double est = cur.ClsEst[i];
                    w.Key(OdConst.AllClasses[i]).Obj()
                        .P("movers_per_cycle", cur.Cycles > 0 ? cur.ClsSeen[i] / (double)cur.Cycles : 0.0, 1)
                        .P("trips", cur.ClsCounted[i]).P("est", est, 1).P("coverage", est > 0 ? cur.ClsCounted[i] / est : 1.0, 3)
                        .P("without_duration", cur.ClsNoDuration[i]).EndObj();
                }
                w.EndObj();
            }
            w.EndObj();
            w.Key("disk").Obj().P("directory", Store.Directory).P("root", Core.Cities != null ? Core.Cities.Root : Store.Directory).P("days", Store.Days().Count).P("writes", Store.Writes).P("last_write_ms", Store.LastWriteMs)
                .P("last_write_bytes", Store.LastWriteBytes).P("last_snapshot_ms", Store.LastSnapshotMs, 2).P("write_in_flight", Store.WriteInFlight).P("cap_freed_bytes", Core.CapFreedBytes);
            if (Store.LastIoError != null)
                w.P("io_error", Store.LastIoError);
            w.EndObj();
            if (Core.LastError != null)
                w.P("last_error", Core.LastError);
            w.Key("notes").Arr()
                .Str("coverage = unique trips counted / expansion estimate of all trips of the class; a trip is seen by a cycle only while it is under way, so short trips are under-counted unless interval_game_minutes is small")
                .Str("trips are counted once per day by mover and trip identity; entity ids change on a save load, so a trip under way across a load can be counted twice")
                .EndArr();
            w.EndObj();
            return w.ToString();
        }

        // ---------------------------------------------------------------- the one action ----

        private static bool Flag(string v, string what)
        {
            switch (v.Trim().ToLowerInvariant())
            {
                case "1": case "true": case "yes": case "on": return true;
                case "0": case "false": case "no": case "off": return false;
                default: throw new OdBadRequest(what + " must be 0 or 1");
            }
        }

        /// <summary>od_recorder_set: enabled, interval_game_minutes, classes, keep_days, max_disk_mb, budget_ms, flush, run_now, view_branch, clear_day (N or all, with confirm=clear), delete_city (a city key or all, with confirm=delete_city). Validates everything first.</summary>
        public string Set(IDictionary<string, string> q)
        {
            var r = new OdRecorderRequest();
            string v;
            if ((v = OdFilter.Get(q, "enabled")) != null) r.Enabled = Flag(v, "enabled");
            if ((v = OdFilter.Get(q, "interval_game_minutes")) != null || (v = OdFilter.Get(q, "interval_min")) != null)
            {
                if (!int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out int im))
                    throw new OdBadRequest("interval_game_minutes must be " + OdConst.MinIntervalMin + ".." + OdConst.MaxIntervalMin);
                r.IntervalMin = im;
            }
            if ((v = OdFilter.Get(q, "classes")) != null) r.Classes = OdSettings.ParseClasses(v);
            if ((v = OdFilter.Get(q, "keep_days")) != null)
            {
                if (!int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out int kd))
                    throw new OdBadRequest("keep_days must be 1.." + OdConst.MaxKeepDays);
                r.KeepDays = kd;
            }
            if ((v = OdFilter.Get(q, "max_disk_mb")) != null)
            {
                if (!int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out int md))
                    throw new OdBadRequest("max_disk_mb must be 0 (no cap) or " + OdConst.MinMaxDiskMb + ".." + OdConst.MaxMaxDiskMb);
                r.MaxDiskMb = md;
            }
            if ((v = OdFilter.Get(q, "view_branch")) != null)
            {
                if (!int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out int vb))
                    throw new OdBadRequest("view_branch must be a branch number (od_days lists them), 0 = the newest");
                r.ViewBranch = vb;
            }
            if ((v = OdFilter.Get(q, "budget_ms")) != null)
            {
                if (!double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out double bm))
                    throw new OdBadRequest("budget_ms must be 0.5.." + OdConst.MaxBudgetMs.ToString(CultureInfo.InvariantCulture));
                r.BudgetMs = bm;
            }
            r.Flush = (v = OdFilter.Get(q, "flush")) != null && Flag(v, "flush");
            r.RunNow = (v = OdFilter.Get(q, "run_now")) != null && Flag(v, "run_now");
            r.ClearDay = OdFilter.Get(q, "clear_day");
            r.ClearConfirmed = string.Equals(OdFilter.Get(q, "confirm"), "clear", StringComparison.OrdinalIgnoreCase);
            r.DeleteCity = OdFilter.Get(q, "delete_city");
            r.DeleteConfirmed = string.Equals(OdFilter.Get(q, "confirm"), "delete_city", StringComparison.OrdinalIgnoreCase);
            return Configure(r);
        }

        /// <summary>Switches the recorder on or off (the typed call for a UI toggle); everything else stays as it is. Returns the same body as Configure.</summary>
        public string SetEnabled(bool enabled) => Configure(new OdRecorderRequest { Enabled = enabled });

        /// <summary>The typed form of od_recorder_set: validates every field first (a bad one applies none), then applies, saves the settings and returns {enabled, ..., applied, status}.</summary>
        public string Configure(OdRecorderRequest r)
        {
            OdSettings s = Core.Settings.Clone();
            var applied = new List<string>();
            if (r.Enabled.HasValue) { s.Enabled = r.Enabled.Value; applied.Add("enabled"); }
            if (r.IntervalMin.HasValue)
            {
                if (r.IntervalMin.Value < OdConst.MinIntervalMin || r.IntervalMin.Value > OdConst.MaxIntervalMin)
                    throw new OdBadRequest("interval_game_minutes must be " + OdConst.MinIntervalMin + ".." + OdConst.MaxIntervalMin);
                s.IntervalMin = r.IntervalMin.Value;
                applied.Add("interval_game_minutes");
            }
            if (r.Classes != null)
            {
                if (r.Classes.Length == 0)
                    throw new OdBadRequest("classes is empty");
                foreach (string c in r.Classes)
                    if (OdConst.ClassIndex(c) < 0)
                        throw new OdBadRequest("classes: unknown class '" + c + "' (use " + string.Join(", ", OdConst.AllClasses) + ")");
                s.Classes = (string[])r.Classes.Clone();
                applied.Add("classes");
            }
            if (r.KeepDays.HasValue)
            {
                if (r.KeepDays.Value < 1 || r.KeepDays.Value > OdConst.MaxKeepDays)
                    throw new OdBadRequest("keep_days must be 1.." + OdConst.MaxKeepDays);
                s.KeepDays = r.KeepDays.Value;
                applied.Add("keep_days");
            }
            if (r.MaxDiskMb.HasValue)
            {
                if (!OdSettings.ValidMaxDiskMb(r.MaxDiskMb.Value))
                    throw new OdBadRequest("max_disk_mb must be 0 (no cap) or " + OdConst.MinMaxDiskMb + ".." + OdConst.MaxMaxDiskMb);
                s.MaxDiskMb = r.MaxDiskMb.Value;
                applied.Add("max_disk_mb");
            }
            if (r.ViewBranch.HasValue && r.ViewBranch.Value < 0)
                throw new OdBadRequest("view_branch must be a branch number (od_days lists them), 0 = the newest");
            if (r.BudgetMs.HasValue)
            {
                if (double.IsNaN(r.BudgetMs.Value) || r.BudgetMs.Value < 0.5 || r.BudgetMs.Value > OdConst.MaxBudgetMs)
                    throw new OdBadRequest("budget_ms must be 0.5.." + OdConst.MaxBudgetMs.ToString(CultureInfo.InvariantCulture));
                s.BudgetMs = r.BudgetMs.Value;
                applied.Add("budget_ms");
            }
            int clearDay = 0;
            bool clearAll = false;
            if (r.ClearDay != null)
            {
                if (!r.ClearConfirmed)
                    throw new OdBadRequest("clear_day deletes recorded data: add confirm=clear");
                if (string.Equals(r.ClearDay, "all", StringComparison.OrdinalIgnoreCase))
                    clearAll = true;
                else if (!int.TryParse(r.ClearDay, NumberStyles.Integer, CultureInfo.InvariantCulture, out clearDay))
                    throw new OdBadRequest("clear_day must be a game day number or all");
            }
            bool deleteAll = false;
            string deleteKey = null;
            if (r.DeleteCity != null)
            {
                if (!r.DeleteConfirmed)
                    throw new OdBadRequest("delete_city deletes a city's recorded data: add confirm=delete_city");
                if (Core.Cities == null || !Core.Cities.HasDisk)
                    throw new OdBadRequest("delete_city needs the data folder (there are no city folders in this mode)");
                if (string.Equals(r.DeleteCity, "all", StringComparison.OrdinalIgnoreCase))
                    deleteAll = true;
                else if (OdCities.IsValidKey(r.DeleteCity) && (r.DeleteCity == Core.CityKey || Directory.Exists(Core.Cities.DirOf(r.DeleteCity))))
                    deleteKey = r.DeleteCity;
                else
                    throw new OdBadRequest("delete_city: no such city '" + r.DeleteCity + "' (the Cities list shows the keys)");
            }
            if (r.RunNow && !s.Enabled)
                throw new OdBadRequest("run_now needs the recorder enabled (enabled=1)");

            Core.Apply(s);
            if (r.ViewBranch.HasValue)
            {
                Store.ViewBranch = r.ViewBranch.Value;
                applied.Add("view_branch");
            }
            if (clearAll)
            {
                Store.ForgetAll();
                Core.AfterClear();
                applied.Add("clear_day=all");
            }
            else if (r.ClearDay != null)
            {
                OdDay cd = Core.Current;
                if (cd != null && cd.Day == clearDay && Store.Has(cd.Branch, clearDay))
                {
                    Store.ForgetDay(cd.Branch, clearDay);
                    Core.Current = null;
                }
                else
                {
                    Store.ForgetDay(clearDay);
                }
                applied.Add("clear_day=" + clearDay.ToString(CultureInfo.InvariantCulture));
            }
            if (deleteAll)
            {
                foreach (string key in new List<string>(Core.Cities.CityKeys()))
                {
                    if (key == Core.CityKey)
                        continue;
                    Store.WaitForWrites(5000);
                    Core.Cities.Delete(key);
                }
                if (Core.CityKey != null)
                {
                    Store.ForgetAll();
                    Core.AfterClear();
                }
                applied.Add("delete_city=all");
            }
            else if (deleteKey != null)
            {
                if (deleteKey == Core.CityKey)
                {
                    Store.ForgetAll();
                    Core.AfterClear();
                }
                else
                {
                    Store.WaitForWrites(5000);
                    Core.Cities.Delete(deleteKey);
                }
                applied.Add("delete_city=" + deleteKey);
            }
            if (r.Flush)
            {
                Core.Flush(true);
                applied.Add("flush");
            }
            if (r.RunNow)
            {
                Core.RequestRunNow();
                applied.Add("run_now");
            }
            var w = new OdJsonWriter();
            w.Obj().P("enabled", s.Enabled).P("interval_game_minutes", s.IntervalMin).P("keep_days", s.KeepDays).P("max_disk_mb", s.MaxDiskMb).P("budget_ms", s.BudgetMs, 2);
            w.Key("classes").Arr();
            foreach (string c in s.Classes) w.Str(c);
            w.EndArr();
            w.Key("applied").Arr();
            foreach (string a in applied) w.Str(a);
            w.EndArr();
            w.P("settings_file", Core.SettingsDir != null ? Path.Combine(Core.SettingsDir, OdRecorderCore.SettingsFile) : null);
            w.Key("status").Raw(StatusBody());
            w.Key("notes").Arr()
                .Str("only the mod's own recorder state changes; no game state is written. The recorder is OFF until enabled=1; the settings persist across launches")
                .EndArr();
            w.EndObj();
            return w.ToString();
        }
    }

    /// <summary>A change of the recorder settings; null fields stay as they are. See OdService.Configure.</summary>
    public sealed class OdRecorderRequest
    {
        public bool? Enabled;
        public int? IntervalMin;
        public string[] Classes;
        public int? KeepDays;
        /// <summary>Overall disk cap over all cities in MB; 0 = no cap.</summary>
        public int? MaxDiskMb;
        /// <summary>The branch (timeline) the reads show; 0 = the newest.</summary>
        public int? ViewBranch;
        public double? BudgetMs;
        public bool Flush, RunNow;
        /// <summary>A game day number or "all" (needs ClearConfirmed).</summary>
        public string ClearDay;
        public bool ClearConfirmed;
        /// <summary>A city key, or "all" (every city's data, the loaded city's included); needs DeleteConfirmed.</summary>
        public string DeleteCity;
        public bool DeleteConfirmed;
    }
}
