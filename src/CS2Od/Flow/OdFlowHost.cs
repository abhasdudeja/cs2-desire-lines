using System;
using System.Collections.Generic;
using CS2Od;
using CS2Od.Ui;

namespace CS2Od.Flow
{
    /// <summary>
    /// The shared state of the road-flow overlay (docs/OD_FLOW.md): one collector (settings, filter, tracker), the installed hook, and the numbers the render system reports back.
    /// Static so that it survives the systems being recreated by a city reload within one session; everything is touched from the game's main thread only.
    /// The overlay is OFF at every start: nothing is installed in the recorder until the UI switches it on.
    /// </summary>
    public static class OdFlowHost
    {
        public static readonly OdFlowCollector Collector = new OdFlowCollector();

        /// <summary>Incremented on every settings or filter change, so the renderer rebuilds its segments.</summary>
        public static int ConfigVersion;
        public static string FilterJson = "{}";
        public static string FilterError;
        public static string LastError;

        // reported by the render system
        public static int Drawn;
        public static double RenderBuildMs, WorstRenderBuildMs, WorstMergeStepMs;
        public static int RenderFaults;
        public static string RenderDisabledReason;

        private static OdStore s_scratchStore;

        static OdFlowHost()
        {
            Collector.SetFilter(new OdFlowTripFilter(new OdFilter()));
        }

        public static OdFlowSettings Settings => Collector.Settings;

        // ------------------------------------------------------------------------------------------------------------ settings

        /// <summary>Applies a JSON object of settings (see OdFlowSettings.Apply). Returns null on success, else the message; a bad request applies nothing.</summary>
        public static string ApplySettings(string json)
        {
            try
            {
                var applied = new List<string>();
                OdFlowSettings next = OdFlowSettings.Apply(Collector.Settings, json, applied);
                bool turnedOn = next.Enabled && !Collector.Settings.Enabled;
                Collector.Configure(next);
                if (turnedOn)
                {
                    // a fresh start after a fault: forget the reasons and the count
                    OdRecorderSystem.ObserverFaults = 0;
                    OdRecorderSystem.ObserverDisabledReason = null;
                    RenderFaults = 0;
                    RenderDisabledReason = null;
                    Collector.ClearWindow();
                }
                Sync();
                ConfigVersion++;
                LastError = null;
                return null;
            }
            catch (OdBadRequest ex)
            {
                LastError = ex.Message;
                return ex.Message;
            }
            catch (Exception ex)
            {
                LastError = ex.GetType().Name + ": " + ex.Message;
                return LastError;
            }
        }

        /// <summary>Installs or removes the hook in the recorder to match the settings.</summary>
        public static void Sync()
        {
            bool want = Collector.Settings.Enabled && RenderDisabledReason == null;
            if (want && OdRecorderSystem.ObserverDisabledReason == null)
            {
                if (OdRecorderSystem.PathObserver != Collector)
                    OdRecorderSystem.PathObserver = Collector;
            }
            else if (OdRecorderSystem.PathObserver == Collector)
            {
                OdRecorderSystem.PathObserver = null;
            }
        }

        // ------------------------------------------------------------------------------------------------------------ filter

        /// <summary>Sets the filter from a flat JSON object with the keys of the OD reads (slice, class, purpose, o_type, d_type, type, line, origin, dest, any_zone, measure;
        /// day and the table options are ignored). Returns null on success, else the message (the previous filter stays).</summary>
        public static string SetFilter(string json)
        {
            try
            {
                Dictionary<string, string> q = OdUiQuery.Parse(string.IsNullOrWhiteSpace(json) ? "{}" : json);
                OdStore store = OdService.Instance != null ? OdService.Instance.Store : (s_scratchStore ?? (s_scratchStore = new OdStore(null)));
                OdFilter f = OdFilter.Parse(q, store);
                var tf = new OdFlowTripFilter(f);
                if (Collector.Filter != null && Same(Collector.Filter.Filter, f))
                    return null;
                Collector.SetFilter(tf);
                FilterJson = json ?? "{}";
                FilterError = null;
                ConfigVersion++;
                if (Collector.Settings.Enabled)
                    RequestRun();
                return null;
            }
            catch (OdBadRequest ex)
            {
                FilterError = ex.Message;
                return ex.Message;
            }
            catch (Exception ex)
            {
                FilterError = ex.GetType().Name + ": " + ex.Message;
                return FilterError;
            }
        }

        // two filters are the same when their JSON of the matching fields is: compare through the request writer
        private static bool Same(OdFilter a, OdFilter b)
        {
            var wa = new OdJsonWriter();
            a.WriteRequest(wa);
            var wb = new OdJsonWriter();
            b.WriteRequest(wb);
            return wa.ToString() == wb.ToString();
        }

        /// <summary>Asks the recorder to start a cycle now, so a new filter shows after one cycle instead of after the next interval. Only when the recorder is on.</summary>
        public static void RequestRun()
        {
            try
            {
                OdService s = OdService.Instance;
                if (s != null && s.RecorderEnabled)
                    s.Core.RequestRunNow();
            }
            catch (Exception ex)
            {
                LastError = "run now: " + ex.Message;
            }
        }

        /// <summary>The UI's button: switch the OD recorder on (the overlay needs it).</summary>
        public static string EnableRecorder()
        {
            try
            {
                OdService s = OdService.Instance;
                if (s == null)
                    return "the OD module is not running (no city is loaded yet)";
                s.SetEnabled(true);
                s.Core.RequestRunNow();
                return null;
            }
            catch (Exception ex)
            {
                return ex.Message;
            }
        }

        // ------------------------------------------------------------------------------------------------------------ status

        public static string StatusJson()
        {
            OdFlowCollector c = Collector;
            OdFlowTracker tr = c.Tracker;
            OdFlowSettings s = c.Settings;
            OdService svc = OdService.Instance;
            bool recOn = svc != null && svc.RecorderEnabled;
            bool inCycle = svc != null && svc.Core.Cycle != null;
            int curSlice = svc != null ? OdClock.SliceOf(svc.Hour) : -1;
            bool sliceNow = c.Filter != null && curSlice >= 0 && c.Filter.SliceOk(curSlice);

            string state, message;
            if (!s.Enabled)
            {
                state = "off";
                message = "The overlay is off.";
            }
            else if (OdRecorderSystem.ObserverDisabledReason != null)
            {
                state = "faulted";
                message = "The hook in the OD recorder was removed after faults: " + OdRecorderSystem.ObserverDisabledReason;
            }
            else if (RenderDisabledReason != null)
            {
                state = "faulted";
                message = "Drawing was switched off after faults: " + RenderDisabledReason;
            }
            else if (svc == null)
            {
                state = "no_city";
                message = "No city is loaded: the OD recorder is not running.";
            }
            else if (!recOn)
            {
                state = "recorder_off";
                message = "The OD recorder is off. The overlay is fed by it: switch it on.";
            }
            else if (tr.CyclesInView == 0)
            {
                if (!sliceNow)
                {
                    state = "outside_slice";
                    message = "The game clock (" + OdClock.SliceLabel(curSlice) + ") is outside the chosen time slice: nothing is recorded until the slice starts.";
                }
                else
                {
                    state = "waiting";
                    message = inCycle ? "Reading the movers of the first cycle..." : "Waiting for the next recorder cycle (every " + svc.Core.Settings.IntervalMin + " game minutes).";
                }
            }
            else if (!sliceNow)
            {
                state = "frozen";
                message = "Showing the last window inside the time slice; the clock (" + OdClock.SliceLabel(curSlice) + ") is outside it.";
            }
            else
            {
                state = "showing";
                message = tr.CyclesInView < s.Window ? "The window is filling (" + tr.CyclesInView + " of " + s.Window + " cycles)." : "Showing the last " + tr.CyclesInView + " cycles.";
            }

            var w = new OdJsonWriter();
            w.Obj().P("state", state).P("message", message).P("version", tr.Version).P("config_version", ConfigVersion);
            w.Key("settings");
            s.Write(w);
            w.P("filter_text", c.Filter != null ? c.Filter.Describe() : "all trips").P("measure", c.Filter != null ? c.Filter.Measure : "trips");
            if (FilterError != null)
                w.P("filter_error", FilterError);
            w.Key("filter").Raw(string.IsNullOrWhiteSpace(FilterJson) ? "{}" : FilterJson);
            w.P("recorder_enabled", recOn).P("cycle_in_progress", inCycle).P("clock_slice", curSlice).P("clock_in_slice", sliceNow);
            w.Key("window").Obj().P("size", s.Window).P("in_view", tr.CyclesInView).P("decay", s.Decay, 3).P("trips_in_view", tr.TripsInView)
                .P("last_cycle_trips", tr.LastCycleTrips).P("last_cycle_slice", tr.LastCycleSlice).P("cycles_skipped_out_of_slice", tr.CyclesSkippedOutOfSlice).EndObj();
            OdFlowLegend.Write(w, "legend", tr, s, Drawn, c.Filter != null ? c.Filter.Measure : "trips");
            w.Key("cost").Obj().P("hook_ms_last_cycle", c.LastCycleHookMs, 2).P("hook_ms_worst_cycle", c.WorstCycleHookMs, 2)
                .P("offered_last_cycle", c.LastCycleOffered).P("matched_last_cycle", c.LastCycleMatched).P("elements_last_cycle", c.LastCycleElements)
                .P("truncated_trips_last_cycle", c.LastCycleTruncated).P("unresolved_lanes_this_cycle", c.CycleUnresolved)
                .P("render_build_ms", RenderBuildMs, 2).P("render_build_ms_worst", WorstRenderBuildMs, 2).P("merge_step_ms_worst", WorstMergeStepMs, 2).P("merge_pending", tr.RebuildPending)
                .P("trips_counted", tr.TripsCounted).P("trips_deduped", tr.TripsDeduped).P("pieces_overflow", tr.Overflow).P("pieces_dropped_weak", tr.DroppedWeak)
                .P("id_set", tr.IdSetSize).P("cycles", c.Cycles).P("cycles_aborted", c.CyclesAborted).P("observer_faults", OdRecorderSystem.ObserverFaults).P("render_faults", RenderFaults).EndObj();
            if (LastError != null)
                w.P("last_error", LastError);
            w.EndObj();
            return w.ToString();
        }
    }
}
