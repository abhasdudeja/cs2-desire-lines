using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace CS2Od
{
    /// <summary>Numbers of one recorder cycle (all movers of the wanted classes, time-sliced over ticks).</summary>
    public sealed class OdCycleStats
    {
        public long Frame;
        public int Day, Slice;
        public double Hour;
        public double Ms;           // sum of the work of all ticks of the cycle
        public double MaxTickMs;
        public int Ticks;
        public int Movers;          // movers decoded into a trip candidate
        public int Counted;         // new unique trips
        public int Duplicates;      // candidates already counted today
        public int Skipped;         // not a wanted class, rider, carriage, path not computed yet ...
        public readonly int[] SkipReason = new int[5];   // gone, class_not_wanted, carriage, rider_aboard, no_route (indexes OdConst.SkipReasons)
        public readonly int[] SkipByClass = new int[OdConst.AllClasses.Length];  // skipped movers per class (-1 unknown class is not listed)
        public int Errors;
        public int Groups;          // UpdateFrame groups enumerated
        public readonly int[] ByClass = new int[OdConst.AllClasses.Length];
    }

    /// <summary>
    /// The game-free brain of the recorder: settings, the day in progress, dedupe and weighting, day rollover, flushing to the store, cycle statistics.
    /// The game layer (OdRecorderSystem) decodes movers into OdTrip values and calls BeginCycle / Observe / EndCycle.
    /// </summary>
    public sealed class OdRecorderCore
    {
        public const string SettingsFile = "od_settings.json";
        public const int FlushEveryCycles = 3;
        public const double MinDurationFrames = 600.0;     // a trip is observable for at least ~10 s of the pathfinder's seconds
        public const double MaxWeight = 20.0;

        public readonly OdStore Store;
        /// <summary>The city folders under the data root; null = one store folder without cities (unit tests, the demo city).</summary>
        public readonly OdCities Cities;
        /// <summary>The key of the city the store is bound to (null: none yet; with Cities set, no cycle runs until a city is bound).</summary>
        public string CityKey;
        public OdCityIdentity Identity;
        /// <summary>Set when the last branch decision started a new timeline (an older save of the city was loaded): the text the panel can show.</summary>
        public string BranchNotice;
        public long CapFreedBytes;
        public OdSettings Settings = new OdSettings();
        public OdDay Current;
        public OdCycleStats Cycle;          // the cycle in progress, else null
        public OdCycleStats Last;
        public OdCycleStats Worst;          // the cycle with the largest summed work
        public double WorstTickMs;
        public int CyclesRun;
        public string LastError;
        public string IdleReason = "disabled";
        public long LastFrame;              // last frame the system saw

        private long _nextCycleFrame, _lastCycleFrame = -1;
        private bool _runNow;
        private int _cyclesSinceFlush;
        private bool _branchCheckPending = true;

        public OdRecorderCore(OdStore store, OdCities cities = null)
        {
            Store = store;
            Cities = cities;
            if (cities != null)
                IdleReason = "waiting for the city identity";
        }

        /// <summary>True when a city must be bound before any cycle runs.</summary>
        public bool NeedsCity => Cities != null;

        // ---------------------------------------------------------------- settings ----

        /// <summary>The folder of od_settings.json: the data root (global to all cities), or the store's folder in the single-folder mode.</summary>
        public string SettingsDir => Cities != null ? Cities.Root : Store.Directory;

        private string SettingsPath => string.IsNullOrEmpty(SettingsDir) ? null : Path.Combine(SettingsDir, SettingsFile);

        public void LoadSettings()
        {
            string p = SettingsPath;
            if (p == null || !File.Exists(p))
                return;
            try
            {
                object h = OdJsonReader.Parse(File.ReadAllText(p, Encoding.UTF8));
                var s = new OdSettings
                {
                    Enabled = OdJsonReader.B(OdJsonReader.Get(h, "enabled")),
                    IntervalMin = Clamp(OdJsonReader.I(OdJsonReader.Get(h, "interval_min"), OdConst.DefaultIntervalMin), OdConst.MinIntervalMin, OdConst.MaxIntervalMin),
                    KeepDays = Clamp(OdJsonReader.I(OdJsonReader.Get(h, "keep_days"), OdConst.DefaultKeepDays), 1, OdConst.MaxKeepDays),
                    MaxDiskMb = ClampDisk(OdJsonReader.I(OdJsonReader.Get(h, "max_disk_mb"), OdConst.DefaultMaxDiskMb)),
                    BudgetMs = Math.Max(0.5, Math.Min(OdConst.MaxBudgetMs, OdJsonReader.D(OdJsonReader.Get(h, "budget_ms"), OdConst.DefaultBudgetMs))),
                };
                if (OdJsonReader.Get(h, "classes") is List<object> cl && cl.Count > 0)
                {
                    var names = new List<string>();
                    foreach (object c in cl)
                    {
                        string n = OdJsonReader.S(c);
                        if (n != null && OdConst.ClassIndex(n) >= 0 && !names.Contains(n))
                            names.Add(n);
                    }
                    if (names.Count > 0)
                        s.Classes = names.ToArray();
                }
                Settings = s;
                IdleReason = s.Enabled ? "waiting for the first cycle" : "disabled";
                if (Cities != null && CityKey == null)
                    IdleReason = "waiting for the city identity";
            }
            catch (Exception ex)
            {
                LastError = "settings: " + ex.Message;
            }
        }

        public void SaveSettings()
        {
            string p = SettingsPath;
            if (p == null)
                return;
            try
            {
                Directory.CreateDirectory(SettingsDir);
                var w = new OdJsonWriter();
                w.Obj().P("enabled", Settings.Enabled).P("interval_min", Settings.IntervalMin).P("keep_days", Settings.KeepDays).P("max_disk_mb", Settings.MaxDiskMb).P("budget_ms", Settings.BudgetMs, 2);
                w.Key("classes").Arr();
                foreach (string c in Settings.Classes) w.Str(c);
                w.EndArr().EndObj();
                string tmp = p + ".tmp";
                File.WriteAllText(tmp, w.ToString(), new UTF8Encoding(false));
                if (File.Exists(p))
                    File.Replace(tmp, p, null);
                else
                    File.Move(tmp, p);
            }
            catch (Exception ex)
            {
                LastError = "settings write: " + ex.Message;
            }
        }

        private static int Clamp(int v, int lo, int hi) => v < lo ? lo : v > hi ? hi : v;

        private static int ClampDisk(int v) => v <= 0 ? 0 : Clamp(v, OdConst.MinMaxDiskMb, OdConst.MaxMaxDiskMb);

        // ---------------------------------------------------------------- scheduling ----

        public void RequestRunNow() { _runNow = true; }

        /// <summary>True when a new cycle should start at this frame.</summary>
        public bool CycleDue(long frame)
        {
            LastFrame = frame;
            if (!Settings.Enabled || Cycle != null)
                return false;
            if (Cities != null && CityKey == null)
                return false;           // a load whose city identity is not known yet waits
            if (_runNow || _lastCycleFrame < 0 || frame < _lastCycleFrame || frame >= _nextCycleFrame)
                return true;
            return false;
        }

        public void BeginCycle(long frame, double hour, int day, OdZoneMap zones)
        {
            _runNow = false;
            // the frame goes forward inside one timeline: after a load, or when it jumps back, decide which timeline of the city this is
            if (_branchCheckPending || (_lastCycleFrame >= 0 && frame + OdStore.BranchToleranceFrames < _lastCycleFrame))
                ChooseBranch(frame, day);
            SwitchDay(day, frame);
            Current.IntervalMin = Settings.IntervalMin;
            Current.RecordedClasses = (string[])Settings.Classes.Clone();
            int slice = OdClock.SliceOf(hour);
            Cycle = new OdCycleStats { Frame = frame, Day = day, Hour = hour, Slice = slice };
            if (Current.FirstFrame < 0 || frame < Current.FirstFrame)
                Current.FirstFrame = frame;
            if (frame > Current.LastFrame)
                Current.LastFrame = frame;
            if (zones != null)
            {
                foreach (OdZoneMap.Zone z in zones.Zones)
                    Current.SetPolygonCentre(z.Name, z.Cx, z.Cz);
            }
            _lastCycleFrame = frame;
            _nextCycleFrame = frame + (long)Settings.IntervalFrames;
            IdleReason = "cycle in progress";
        }

        /// <summary>Counts a mover that has a decodable route (before the duplicate test): the denominator of the per-class coverage.</summary>
        public void NoteMover(int cls)
        {
            if (Cycle == null)
                return;
            Cycle.Movers++;
            if (cls >= 0 && cls < Cycle.ByClass.Length)
                Cycle.ByClass[cls]++;
        }

        /// <summary>Counts the trip once per game day; returns true when it was new.</summary>
        public bool Observe(ref OdTrip t)
        {
            if (Cycle == null || Current == null)
                return false;
            int cls = OdConst.ClassIndex(t.Class);
            double w = 1.0;
            if (t.DurationFrames > 0)
            {
                double p = Math.Max(t.DurationFrames, MinDurationFrames) / Math.Max(1.0, Settings.IntervalFrames);
                if (p < 1.0)
                    w = Math.Min(MaxWeight, 1.0 / p);
            }
            else if (cls >= 0)
            {
                Current.ClsNoDuration[cls]++;
            }
            bool added = Current.Add(ref t, Cycle.Slice, w);
            if (added)
                Cycle.Counted++;
            else
                Cycle.Duplicates++;
            return added;
        }

        public void NoteSkipped() { if (Cycle != null) Cycle.Skipped++; }
        public void NoteSkipped(int reason, int cls)
        {
            if (Cycle == null) return;
            Cycle.Skipped++;
            if (reason >= 0 && reason < Cycle.SkipReason.Length) Cycle.SkipReason[reason]++;
            if (cls >= 0 && cls < Cycle.SkipByClass.Length) Cycle.SkipByClass[cls]++;
        }
        public void NoteError() { if (Cycle != null) Cycle.Errors++; }

        public void EndCycle(double ms, double maxTickMs, int ticks, int groups)
        {
            OdCycleStats c = Cycle;
            if (c == null)
                return;
            c.Ms = ms;
            c.MaxTickMs = maxTickMs;
            c.Ticks = ticks;
            c.Groups = groups;
            Cycle = null;
            Last = c;
            CyclesRun++;
            if (Worst == null || c.Ms > Worst.Ms)
                Worst = c;
            if (maxTickMs > WorstTickMs)
                WorstTickMs = maxTickMs;
            for (int i = 0; i < c.ByClass.Length; i++)
                Current.ClsSeen[i] += c.ByClass[i];
            Current.Cycles++;
            Current.SliceCycles[c.Slice]++;
            if (c.Frame > Current.LastFrame)
                Current.LastFrame = c.Frame;
            IdleReason = Settings.Enabled ? "between cycles" : "disabled";
            if (++_cyclesSinceFlush >= FlushEveryCycles)
                Flush(false);
        }

        /// <summary>The game was (re)loaded or the city changed: entity identities are void, a cycle in progress is dropped, the day keeps its counts.</summary>
        public void OnReload()
        {
            Cycle = null;
            _branchCheckPending = true;
            if (Current != null)
            {
                Current.ReleaseIdentity();
                Flush(false);
            }
            _lastCycleFrame = -1;
            _nextCycleFrame = 0;
            IdleReason = Settings.Enabled ? "waiting for the first cycle after a load" : "disabled";
        }

        // ---------------------------------------------------------------- days ----

        public void SwitchDay(int day, long frame)
        {
            if (Current != null && Current.Day == day)
                return;
            if (Current != null)
            {
                // a later day closes the one in progress; an earlier one (a restored older save) leaves it open
                Current.Closed = day > Current.Day;
                Store.Save(Current, true);
                Store.CellCapacityHint = (int)Math.Min(OdDay.DefaultMaxCells + OdDay.DefaultMaxCells / 4, Current.Cells.Count * 5L / 4);
                Current.ReleaseIdentity();
            }
            OdDay d = Store.GetWrite(day);
            d.Closed = false;
            d.ReleaseIdentity();
            d.MaxCells = OdDay.DefaultMaxCells;
            Current = d;
            Store.Evict(d);
            if (Settings.Enabled)
                Store.Prune(Settings.KeepDays);
            EnforceDiskCap();
            _cyclesSinceFlush = 0;
        }

        // ---------------------------------------------------------------- cities and timelines ----

        /// <summary>
        /// The city the game has loaded (null = its identity is not known yet: nothing is recorded and no city's data is shown). A different city flushes the day in progress and
        /// re-opens the store on that city's folder; the same city only refreshes its name. Returns true when the store was re-opened.
        /// </summary>
        public bool BindCity(OdCityIdentity id)
        {
            if (Cities == null)
                return false;
            if (id == null || !OdCities.IsValidKey(id.Key))
            {
                if (CityKey != null)
                    UnbindCity();
                IdleReason = "waiting for the city identity";
                return false;
            }
            if (CityKey == id.Key)
            {
                string nm = id.Name ?? Store.Meta.Name;
                if (Store.Meta.Name != nm || (!string.IsNullOrEmpty(id.Map) && Store.Meta.Map != id.Map))
                {
                    Store.Meta.Name = nm;
                    if (!string.IsNullOrEmpty(id.Map)) Store.Meta.Map = id.Map;
                    Store.SaveMeta();
                }
                Identity = id;
                return false;
            }
            if (CityKey != null)
                UnbindCity();
            Store.Now = Cities.Now;
            Cities.Open(Store, id);
            CityKey = id.Key;
            Identity = id;
            Current = null;
            Cycle = null;
            _branchCheckPending = true;
            _lastCycleFrame = -1;
            _nextCycleFrame = 0;
            _cyclesSinceFlush = 0;
            BranchNotice = null;
            IdleReason = Settings.Enabled ? "waiting for the first cycle in this city" : "disabled";
            if (Settings.Enabled)
                Store.Prune(Settings.KeepDays);
            EnforceDiskCap();
            return true;
        }

        private void UnbindCity()
        {
            Cycle = null;
            if (Current != null)
            {
                Current.ReleaseIdentity();
                Flush(false);
            }
            Current = null;
            CityKey = null;
            Identity = null;
            Store.Bind(null);
            _lastCycleFrame = -1;
            _nextCycleFrame = 0;
            _branchCheckPending = true;
        }

        /// <summary>All of the city's data was deleted (or the day in progress): the next cycle decides the timeline afresh.</summary>
        public void AfterClear()
        {
            Cycle = null;
            Current = null;
            _branchCheckPending = true;
            _lastCycleFrame = -1;
            _nextCycleFrame = 0;
        }

        private void ChooseBranch(long frame, int day)
        {
            _branchCheckPending = false;
            if (Current != null)
                Flush(false);
            int b = Store.ChooseWriteBranch(frame, day, out bool created);
            if (created)
                BranchNotice = "An older save of this city was loaded (frame " + frame + " is before the last recorded frame): recording continues in a new timeline, branch " + b + ", from game day " + day + ".";
            if (Current != null && Current.Branch != b)
            {
                Current.ReleaseIdentity();
                Current = null;
            }
        }

        /// <summary>Applies the overall disk cap (settings MaxDiskMb) over all cities: oldest days of the least recently played city first. Returns the bytes freed.</summary>
        public long EnforceDiskCap()
        {
            if (Cities == null || !Cities.HasDisk || Settings.MaxDiskMb <= 0)
                return 0;
            long freed = Cities.EnforceCap(Settings.MaxDiskBytes, Store, CityKey, Current != null ? Current.Branch : Store.WriteBranch, Current != null ? Current.Day : int.MinValue);
            CapFreedBytes += freed;
            return freed;
        }

        /// <summary>Writes the day in progress (async on a worker thread unless sync).</summary>
        public void Flush(bool sync)
        {
            _cyclesSinceFlush = 0;
            if (Current == null || !Store.HasDisk)
                return;
            if (Cities != null && CityKey != null)
            {
                Store.Meta.LastSeen = Cities.NowText();
                Store.SaveMeta();
            }
            if (!Current.Dirty && Store.Has(Current.Branch, Current.Day) && !sync)
                return;
            Store.Save(Current, !sync);
        }

        public void Apply(OdSettings s)
        {
            bool wasEnabled = Settings.Enabled;
            Settings = s;
            Store.MemoryDays = OdConst.DefaultMemoryDays;
            SaveSettings();
            if (!s.Enabled && wasEnabled)
            {
                Cycle = null;
                Flush(true);
                IdleReason = "disabled";
            }
            else if (s.Enabled && !wasEnabled)
            {
                IdleReason = "waiting for the first cycle";
            }
            if (Current != null && s.Enabled)
                Store.Prune(s.KeepDays);
            EnforceDiskCap();
        }
    }
}
