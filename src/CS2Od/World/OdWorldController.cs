using System;
using System.Diagnostics;
using CS2Od.Ui;
using CS2Od;

namespace CS2Od.World
{
    /// <summary>
    /// The shared holder and the brain of the in-world arcs, game-free. One static instance (OdWorldHolder.Controller) is read by the UI system (switches, status) and the rendering
    /// system (Tick every frame). It keeps the panel's current queries (pushed by the front end whenever the panel's filters change), reads the OD module through IOdUiData at most
    /// every RefreshSeconds (or at once when the queries or the mode change), parses the reply into a scene and builds the arc geometry (cached until something changes).
    /// Nothing is read and nothing is built while Settings.Enabled is false.
    /// </summary>
    public sealed class OdWorldController
    {
        public readonly OdWorldSettings Settings = new OdWorldSettings();
        public readonly OdFailureGuard Guard = new OdFailureGuard();

        // the panel's current view, as the HTTP-style query objects (JSON text) the panel itself would send
        public string SpiderQuery { get; private set; } = "";
        public string MatrixQuery { get; private set; } = "";
        public string CentreZone { get; private set; } = "";

        public OdArcSet Current { get; private set; }
        public OdArcScene Scene { get; private set; }
        public string State { get; private set; } = "off";
        public string Message { get; private set; } = "";
        public double LastFetchMs { get; private set; }
        public double LastBuildMs { get; private set; }
        public int Fetches { get; private set; }
        public int Builds { get; private set; }
        public int StatusVersion { get; private set; }

        private int _queryVersion, _fetchedQueryVersion = -1;
        private string _fetchedMode = "";
        private string _builtGeometryKey = "";
        private double _lastFetchAt = double.NegativeInfinity, _lastBuildAt = double.NegativeInfinity;
        private bool _dirtyBuild;

        // ---------------------------------------------------------------------------------------------- inputs from the UI

        /// <summary>The front end pushes the panel's current queries here (spider = the centre-zone read, matrix = the pair read). Returns true when anything changed.</summary>
        public bool SetQueries(string spiderJson, string matrixJson)
        {
            spiderJson = Limit(spiderJson);
            matrixJson = Limit(matrixJson);
            if (spiderJson == SpiderQuery && matrixJson == MatrixQuery)
                return false;
            SpiderQuery = spiderJson;
            MatrixQuery = matrixJson;
            CentreZone = ReadZone(spiderJson);
            _queryVersion++;
            Touch();
            return true;
        }

        public void SetEnabled(bool on)
        {
            if (on)
            {
                Guard.Reset();
                _fetchedQueryVersion = -1;          // read at once
                State = "waiting";
                Message = "reading the OD data...";
            }
            else
            {
                State = "off";
                Message = "";
            }
            Settings.Enabled = on;
            Touch();
        }

        /// <summary>Switch off for good (the guard tripped or something unexpected happened); the owner turns it back on.</summary>
        public void Disable(string reason)
        {
            Settings.Enabled = false;
            State = "disabled";
            Message = reason ?? "disabled";
            Current = null;
            Touch();
        }

        public void SettingsChanged()
        {
            Settings.Sanitize();
            _dirtyBuild = true;
            Touch();
        }

        private void Touch() => StatusVersion++;

        private static string Limit(string s) => string.IsNullOrEmpty(s) ? "" : s.Length > 20000 ? "" : s;

        private static string ReadZone(string queryJson)
        {
            if (string.IsNullOrEmpty(queryJson))
                return "";
            try
            {
                return OdJsonReader.S(OdJsonReader.Get(OdJsonReader.Parse(queryJson), "zone")) ?? "";
            }
            catch
            {
                return "";
            }
        }

        // ---------------------------------------------------------------------------------------------- the per-frame step

        /// <summary>
        /// Called on the main thread every frame by the rendering system. Returns the set to draw (null: draw nothing). data is the real OD source (null or "synthetic" = nothing to
        /// draw unless allowSynthetic, which only the tests use). heightAt is the terrain sampler (null = flat). now is seconds on any monotonic clock.
        /// </summary>
        public OdArcSet Tick(double now, IOdUiData data, bool allowSynthetic, Func<float, float, float> heightAt)
        {
            if (!Settings.Enabled)
            {
                if (Current != null)
                    Current = null;
                return null;
            }
            OdWorldSettings s = Settings;
            bool pairs = s.Mode == "pairs";
            string query = pairs ? MatrixQuery : SpiderQuery;
            if (data == null || (!allowSynthetic && data.Source != "real"))
            {
                SetState("demo", "no recorded OD data to draw (the demo city has no real map positions); turn the recorder on in the OD panel and let a day record");
                Current = null;
                return null;
            }
            if (string.IsNullOrEmpty(query) || (!pairs && string.IsNullOrEmpty(CentreZone)))
            {
                SetState("waiting", pairs ? "open the OD panel once so it can send its filters" : "pick a centre zone (World tab or Spider tab of the OD panel)");
                Current = null;
                return null;
            }

            bool needFetch = _fetchedQueryVersion != _queryVersion || _fetchedMode != s.Mode || now - _lastFetchAt >= s.RefreshSeconds;
            if (needFetch)
            {
                var sw = Stopwatch.StartNew();
                string body = pairs ? data.Matrix(query) : data.Spider(query);
                OdArcScene scene = pairs ? OdArcSceneParser.FromMatrix(body) : OdArcSceneParser.FromSpider(body);
                sw.Stop();
                LastFetchMs = sw.Elapsed.TotalMilliseconds;
                Fetches++;
                Scene = scene;
                _fetchedQueryVersion = _queryVersion;
                _fetchedMode = s.Mode;
                _lastFetchAt = now;
                _dirtyBuild = true;
            }
            if (Scene == null)
                return null;
            string geoKey = s.Drape + "|" + s.MaxCurves + "|" + s.Mode;
            if (_dirtyBuild || geoKey != _builtGeometryKey || now - _lastBuildAt >= s.TerrainRefreshSeconds)
            {
                var sw = Stopwatch.StartNew();
                Current = OdWorldGeometry.Build(Scene, s, heightAt);
                sw.Stop();
                LastBuildMs = sw.Elapsed.TotalMilliseconds;
                Builds++;
                _builtGeometryKey = geoKey;
                _lastBuildAt = now;
                _dirtyBuild = false;
            }
            if (Scene.Error != null)
            {
                SetState("error", Scene.Error);
                return null;
            }
            if (Current == null || Current.Arcs.Count == 0)
            {
                SetState("empty", "nothing to draw: no long enough zone pairs under these filters");
                return null;
            }
            SetState("ok", Describe());
            return Current;
        }

        private string Describe()
        {
            OdArcSet c = Current;
            string t = c.Arcs.Count + " arcs, " + c.SegmentCount + " segments";
            if (c.DroppedByCap > 0)
                t += ", " + c.DroppedByCap + " smaller flows left out (cap " + Math.Min(Settings.MaxCurves, OdWorldLimits.HardCapCurves) + ")";
            return t;
        }

        private void SetState(string state, string message)
        {
            if (State != state || Message != message)
            {
                State = state;
                Message = message;
                Touch();
            }
        }

        // ---------------------------------------------------------------------------------------------- status for the UI

        public string StatusJson()
        {
            var w = new OdJsonWriter();
            w.Obj().P("state", State).P("message", Message ?? "");
            w.P("mode", Settings.Mode).P("centre", CentreZone ?? "");
            w.P("arcs", Current != null ? Current.Arcs.Count : 0).P("segments", Current != null ? Current.SegmentCount : 0).P("rings", Current != null ? Current.Rings.Count : 0);
            w.P("dropped_by_cap", Current != null ? Current.DroppedByCap : 0);
            w.P("fetch_ms", LastFetchMs, 2).P("build_ms", LastBuildMs, 2).P("fetches", Fetches).P("builds", Builds);
            // legend of what is drawn (the in-world legend card of the UI): the modes present with their summed value, and the smallest / largest / total value of the arcs
            w.Key("legend").Obj();
            if (Current != null && Current.Arcs.Count > 0)
            {
                double mn = double.MaxValue, mx = 0, tot = 0;
                var modeValue = new System.Collections.Generic.Dictionary<string, double>();
                var modeArcs = new System.Collections.Generic.Dictionary<string, int>();
                var modeOrder = new System.Collections.Generic.List<string>();
                foreach (OdArc a in Current.Arcs)
                {
                    mn = Math.Min(mn, a.Value); mx = Math.Max(mx, a.Value); tot += a.Value;
                    string m = string.IsNullOrEmpty(a.Mode) ? "other" : a.Mode;
                    if (!modeValue.ContainsKey(m)) { modeValue[m] = 0; modeArcs[m] = 0; modeOrder.Add(m); }
                    modeValue[m] += a.Value; modeArcs[m]++;
                }
                modeOrder.Sort((x, y) => modeValue[y].CompareTo(modeValue[x]));
                w.P("min", mn, 1).P("max", mx, 1).P("total", tot, 1);
                w.Key("modes").Arr();
                foreach (string m in modeOrder)
                    w.Obj().P("mode", m).P("arcs", modeArcs[m]).P("value", modeValue[m], 1).EndObj();
                w.EndArr();
            }
            w.EndObj();
            w.P("failures", Guard.Total).P("disabled", Guard.Tripped);
            if (Guard.LastMessage != null)
                w.P("last_failure", Guard.LastMessage);
            w.EndObj();
            return w.ToString();
        }
    }

    /// <summary>The process-wide instance (the OD panel's world switches live for the whole session, like OdUiSystem's statics).</summary>
    public static class OdWorldHolder
    {
        public static readonly OdWorldController Controller = new OdWorldController();
    }
}
