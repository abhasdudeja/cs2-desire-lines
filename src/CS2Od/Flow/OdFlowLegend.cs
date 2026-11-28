using CS2Od;

namespace CS2Od.Flow
{
    /// <summary>The legend block of the flow status: the numbers the colour ramp stands for (game-free, tested). Values are in the filter's measure (trips, est or pax).</summary>
    public static class OdFlowLegend
    {
        public static readonly double[] StopT = { 0.0, 0.25, 0.5, 0.75, 1.0 };

        /// <summary>The scale maximum in use: the user's value, else the largest value in the window.</summary>
        public static double ScaleMax(OdFlowTracker tracker, OdFlowSettings s) => s.ScaleMax > 0 ? s.ScaleMax : tracker.Max;

        public static void Write(OdJsonWriter w, string key, OdFlowTracker tracker, OdFlowSettings s, int drawn, string measure)
        {
            double max = ScaleMax(tracker, s);
            w.Key(key).Obj();
            w.P("measure", measure).P("min", tracker.Min, 2).P("median", tracker.Median, 2).P("max", tracker.Max, 2).P("total", tracker.Total, 1)
                .P("scale_max", max, 2).P("scale_mode", s.ScaleMode).P("auto_scale", s.ScaleMax <= 0).P("pieces", tracker.Count).P("drawn", drawn);
            w.Key("stops").Arr();
            foreach (double t in StopT)
            {
                w.Obj().P("t", t, 2).P("value", OdFlowRamp.ValueAt(t, max, s.ScaleMode), 2).P("color", OdFlowRamp.Hex(t)).P("width_m", OdFlowRamp.Width(t, s.WidthM), 2)
                    .P("alpha", OdFlowRamp.Alpha(t, s.Opacity), 2).EndObj();
            }
            w.EndArr().EndObj();
        }
    }
}
