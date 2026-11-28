using System;
using System.Collections.Generic;
using CS2Od;

namespace CS2Od.Flow
{
    /// <summary>
    /// Settings of the road-flow overlay (docs/OD_FLOW.md). Session state only: the overlay is OFF at every start. A request is validated as a whole first (a bad value
    /// applies none), like od_recorder_set. Keys are the JSON names the front end sends.
    /// </summary>
    public sealed class OdFlowSettings
    {
        public const int MaxWindow = 24, MaxCurvesCap = 3000, MaxEdgesCap = 50000, MaxPathCap = 1200;

        public bool Enabled;
        /// <summary>Recorder cycles that make up the window (each is interval_game_minutes of game time).</summary>
        public int Window = 6;
        /// <summary>Weight of a cycle one step older than the newest: 1 = plain total over the window (trips), below 1 = recent cycles count more.</summary>
        public double Decay = 1.0;
        /// <summary>Road pieces kept per cycle and in the window; the weakest are dropped past it.</summary>
        public int MaxEdges = 20000;
        /// <summary>Curves drawn (the strongest).</summary>
        public int MaxCurves = 2000;
        /// <summary>Path elements walked per trip.</summary>
        public int MaxPathElements = 800;
        public bool Junctions = true;
        public bool Riders;
        /// <summary>Width in metres of the strongest flow (weaker flows are thinner).</summary>
        public double WidthM = 6.0;
        public double Opacity = 0.85;
        /// <summary>Metres the ribbons are lifted above the lane curve (0 = on it).</summary>
        public double YLift = 0.3;
        /// <summary>Paint onto the surface below (the game's Projected style) instead of at the curve's height.</summary>
        public bool Projected;
        /// <summary>Value that gets the hottest colour; 0 = the largest value in the window.</summary>
        public double ScaleMax;
        /// <summary>sqrt (default: low flows stay visible) or linear.</summary>
        public string ScaleMode = "sqrt";
        /// <summary>Flows below this value are not drawn.</summary>
        public double MinValue;
        /// <summary>The front end follows the OD panel's filter (information only, echoed back).</summary>
        public bool Follow = true;

        public OdFlowSettings Clone() => (OdFlowSettings)MemberwiseClone();

        private static void Num(Dictionary<string, object> d, string key, double lo, double hi, ref double v, List<string> applied)
        {
            if (!d.TryGetValue(key, out object o) || o == null)
                return;
            if (!(o is double x) || double.IsNaN(x) || x < lo || x > hi)
                throw new OdBadRequest(key + " must be a number " + OdConst.Inv(lo) + ".." + OdConst.Inv(hi));
            v = x;
            applied.Add(key);
        }

        private static void Int(Dictionary<string, object> d, string key, int lo, int hi, ref int v, List<string> applied)
        {
            if (!d.TryGetValue(key, out object o) || o == null)
                return;
            if (!(o is double dd) || dd != Math.Floor(dd) || dd < lo || dd > hi)
                throw new OdBadRequest(key + " must be a whole number " + lo + ".." + hi);
            v = (int)dd;
            applied.Add(key);
        }

        private static void Flag(Dictionary<string, object> d, string key, ref bool v, List<string> applied)
        {
            if (!d.TryGetValue(key, out object o) || o == null)
                return;
            if (o is bool b)
                v = b;
            else if (o is double x && (x == 0 || x == 1))
                v = x == 1;
            else
                throw new OdBadRequest(key + " must be true or false");
            applied.Add(key);
        }

        /// <summary>Applies a JSON object of settings to a copy and returns it (cur is not changed); throws OdBadRequest on any bad value, nothing applied.</summary>
        public static OdFlowSettings Apply(OdFlowSettings cur, string json, List<string> applied)
        {
            object root;
            try { root = string.IsNullOrWhiteSpace(json) ? new Dictionary<string, object>() : OdJsonReader.Parse(json); }
            catch (Exception ex) { throw new OdBadRequest("the settings are not valid JSON: " + ex.Message); }
            var d = root as Dictionary<string, object>;
            if (d == null)
                throw new OdBadRequest("the settings must be a JSON object");
            OdFlowSettings s = cur.Clone();
            applied = applied ?? new List<string>();
            Flag(d, "enabled", ref s.Enabled, applied);
            Int(d, "window", 1, MaxWindow, ref s.Window, applied);
            Num(d, "decay", 0.3, 1.0, ref s.Decay, applied);
            Int(d, "max_edges", 1000, MaxEdgesCap, ref s.MaxEdges, applied);
            Int(d, "max_curves", 50, MaxCurvesCap, ref s.MaxCurves, applied);
            Int(d, "max_path_elements", 50, MaxPathCap, ref s.MaxPathElements, applied);
            Flag(d, "junctions", ref s.Junctions, applied);
            Flag(d, "riders", ref s.Riders, applied);
            Num(d, "width_m", 1.0, 20.0, ref s.WidthM, applied);
            Num(d, "opacity", 0.1, 1.0, ref s.Opacity, applied);
            Num(d, "y_lift", 0.0, 3.0, ref s.YLift, applied);
            Flag(d, "projected", ref s.Projected, applied);
            Num(d, "scale_max", 0.0, 10000000.0, ref s.ScaleMax, applied);
            Num(d, "min_value", 0.0, 10000000.0, ref s.MinValue, applied);
            Flag(d, "follow", ref s.Follow, applied);
            if (d.TryGetValue("scale_mode", out object sm) && sm != null)
            {
                string m = (sm as string ?? string.Empty).ToLowerInvariant();
                if (m != "sqrt" && m != "linear")
                    throw new OdBadRequest("scale_mode must be sqrt or linear");
                s.ScaleMode = m;
                applied.Add("scale_mode");
            }
            return s;
        }

        public void Write(OdJsonWriter w)
        {
            w.Obj().P("enabled", Enabled).P("window", Window).P("decay", Decay, 3).P("max_edges", MaxEdges).P("max_curves", MaxCurves)
                .P("max_path_elements", MaxPathElements).P("junctions", Junctions).P("riders", Riders).P("width_m", WidthM, 2).P("opacity", Opacity, 2)
                .P("y_lift", YLift, 2).P("projected", Projected).P("scale_max", ScaleMax, 3).P("scale_mode", ScaleMode).P("min_value", MinValue, 3).P("follow", Follow).EndObj();
        }
    }
}
