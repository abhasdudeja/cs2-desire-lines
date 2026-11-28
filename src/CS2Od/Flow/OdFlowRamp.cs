using System;

namespace CS2Od.Flow
{
    /// <summary>
    /// The colour / width ramp of the overlay (game-free, tested). A flow value v is normalised to t in 0..1 against the scale maximum (sqrt by default: the
    /// heavy tail of road flows would otherwise leave most roads invisible), then t picks a colour (cool blue = little, through cyan and yellow, to hot red = most),
    /// an opacity (low flow is more transparent) and a width (low flow is thinner). Colour, opacity and width all carry the value, so the picture does not rest on hue alone.
    /// </summary>
    public static class OdFlowRamp
    {
        // blue, cyan, yellow, orange, red (sRGB 0..1); t of the stops 0, .25, .5, .75, 1
        private static readonly float[,] Stops =
        {
            { 0.231f, 0.435f, 0.847f },
            { 0.098f, 0.710f, 0.784f },
            { 0.949f, 0.886f, 0.231f },
            { 1.000f, 0.541f, 0.122f },
            { 0.878f, 0.125f, 0.106f },
        };

        public const float MinOpacityFactor = 0.45f, MinWidthFactor = 0.3f;

        /// <summary>v / max mapped to 0..1 (0 when max is not positive).</summary>
        public static double Normalize(double value, double max, string mode)
        {
            if (!(max > 0) || !(value > 0))
                return 0.0;
            double r = value / max;
            if (r > 1.0)
                r = 1.0;
            return mode == "linear" ? r : Math.Sqrt(r);
        }

        /// <summary>The flow value that maps to t (the inverse of Normalize), for the legend.</summary>
        public static double ValueAt(double t, double max, string mode)
        {
            if (t <= 0 || !(max > 0))
                return 0.0;
            return mode == "linear" ? max * t : max * t * t;
        }

        public static void Colour(double t, out float r, out float g, out float b)
        {
            if (t < 0) t = 0;
            if (t > 1) t = 1;
            double p = t * 4.0;
            int i = (int)p;
            if (i >= 4) i = 3;
            float f = (float)(p - i);
            r = Stops[i, 0] + (Stops[i + 1, 0] - Stops[i, 0]) * f;
            g = Stops[i, 1] + (Stops[i + 1, 1] - Stops[i, 1]) * f;
            b = Stops[i, 2] + (Stops[i + 1, 2] - Stops[i, 2]) * f;
        }

        /// <summary>Alpha for the ribbon: the setting's opacity at full flow, MinOpacityFactor of it at none.</summary>
        public static float Alpha(double t, double opacity)
        {
            if (t < 0) t = 0;
            if (t > 1) t = 1;
            return (float)(opacity * (MinOpacityFactor + (1f - MinOpacityFactor) * t));
        }

        /// <summary>Ribbon width in metres: the setting's width at full flow, MinWidthFactor of it at none.</summary>
        public static float Width(double t, double widthM)
        {
            if (t < 0) t = 0;
            if (t > 1) t = 1;
            return (float)(widthM * (MinWidthFactor + (1f - MinWidthFactor) * t));
        }

        public static string Hex(double t)
        {
            Colour(t, out float r, out float g, out float b);
            return "#" + Byte(r).ToString("x2") + Byte(g).ToString("x2") + Byte(b).ToString("x2");
        }

        private static int Byte(float v) => (int)Math.Max(0, Math.Min(255, Math.Round(v * 255f)));
    }
}
