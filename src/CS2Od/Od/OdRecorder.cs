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

        public OdRecorderCore(OdStore store)
        {
            Store = store;
        }

        // ---------------------------------------------------------------- settings ----

        private string SettingsPath => Store.HasDisk ? Path.Combine(Store.Directory, SettingsFile) : null;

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
                Directory.CreateDirectory(Store.Directory);
                var w = new OdJsonWriter();
                w.Obj().P("enabled", Settings.Enabled).P("interval_min", Settings.IntervalMin).P("keep_days", Settings.KeepDays).P("budget_ms", Settings.BudgetMs, 2);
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

        // ---------------------------------------------------------------- scheduling ----

        public void RequestRunNow() { _runNow = true; }

        /// <summary>True when a new cycle should start at this frame.</summary>
        public bool CycleDue(long frame)
        {
            LastFrame = frame;
            if (!Settings.Enabled || Cycle != null)
                return false;
            if (_runNow || _lastCycleFrame < 0 || frame < _lastCycleFrame || frame >= _nextCycleFrame)
                return true;
            return false;
        }

        public void BeginCycle(long frame, double hour, int day, OdZoneMap zones)
        {
            _runNow = false;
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
            if (Current != null)
            {
                Current.Seen.Clear(); Current.PendingCounts.Clear();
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
                Current.Seen.Clear(); Current.PendingCounts.Clear();
            }
            OdDay d = Store.Get(day, true);
            d.Closed = false;
            d.Seen.Clear(); d.PendingCounts.Clear();
            d.MaxCells = OdDay.DefaultMaxCells;
            Current = d;
            Store.Evict(day);
            if (Settings.Enabled)
                Store.Prune(Settings.KeepDays);
            _cyclesSinceFlush = 0;
        }

        /// <summary>Writes the day in progress (async on a worker thread unless sync).</summary>
        public void Flush(bool sync)
        {
            _cyclesSinceFlush = 0;
            if (Current == null || !Store.HasDisk)
                return;
            if (!Current.Dirty && Store.Has(Current.Day) && !sync)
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
        }
    }
}
