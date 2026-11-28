using System;
using System.Collections.Generic;

namespace CS2Od.World
{
    /// <summary>Where the drawing goes. The game adapter (OverlaySink) implements it on OverlayRenderSystem.Buffer; the tests implement it with a recorder.</summary>
    public interface IOdOverlaySink
    {
        /// <summary>One curve segment. roundEnd draws a rounded end cap (0..1). projected selects the game's projected (decal) style.</summary>
        void Curve(Bez curve, Rgba color, float width, float roundStart, float roundEnd, bool projected);

        void Line(V3 a, V3 b, Rgba color, float width);

        /// <summary>A ring: outline colour + faint fill, drawn flat at pos (or projected).</summary>
        void Ring(V3 pos, float diameter, Rgba outline, Rgba fill, float outlineWidth, bool projected);
    }

    /// <summary>Camera at draw time (for width scaling and culling).</summary>
    public struct OdWorldView
    {
        public bool HasCamera;
        public float CamX, CamY, CamZ;
        public float FwdX, FwdY, FwdZ;
    }

    /// <summary>
    /// The geometry core of the in-world desire lines: arc control points (bowed sideways, one side per direction), width / opacity scaling, colour, level of detail, view culling
    /// and the cap of at most 150 arcs. Pure: terrain heights come in through a delegate and the drawing goes out through IOdOverlaySink.
    /// Build() is the expensive part (samples terrain) and its result is cached by the controller; Emit() is cheap and runs every frame.
    /// </summary>
    public static class OdWorldGeometry
    {
        // ------------------------------------------------------------------------------------------------ build

        /// <summary>Segment length in metres for the number of arcs in the scene: fewer arcs get a finer terrain fit.</summary>
        public static float SegmentLength(int arcCount, bool projected)
        {
            float len = arcCount <= 40 ? 80f : arcCount <= 100 ? 120f : 200f;
            return projected ? len * 1.5f : len;
        }

        public static int SegmentsFor(float arcLength, float segLen)
        {
            int n = (int)Math.Ceiling(arcLength / Math.Max(10f, segLen));
            return Math.Max(OdWorldLimits.MinSegmentsPerArc, Math.Min(OdWorldLimits.MaxSegmentsPerArc, n));
        }

        /// <summary>Sideways bulge (m) of an arc of the given length: to the RIGHT of the travel direction, so the two directions of a pair bow to opposite sides.</summary>
        public static float BowFor(float length, OdWorldSettings s)
        {
            float bow = s.BowFraction * length;
            bow = Math.Max(bow, s.MinBowM);
            return Math.Min(bow, s.MaxBowFraction * length);
        }

        /// <summary>Extra lift (m) at the middle of the span (sin shaped), so that long arcs clear hills.</summary>
        public static float ArchHeight(float length, OdWorldSettings s) => Math.Min(s.ArchMaxM, s.ArchFraction * length);

        /// <summary>The main (flat) cubic of an arc from a to b in the xz plane; y is 0 (set while sampling). Control points sit at 1/3 and 2/3 pushed sideways by bow*4/3, so the mid point is bow off the chord.</summary>
        public static Bez MainCurve(float ax, float az, float bx, float bz, float bow)
        {
            float dx = bx - ax, dz = bz - az;
            float len = (float)Math.Sqrt(dx * dx + dz * dz);
            if (len < 1e-3f)
                return new Bez(new V3(ax, 0, az), new V3(ax, 0, az), new V3(bx, 0, bz), new V3(bx, 0, bz));
            float ux = dx / len, uz = dz / len;
            float nx = uz, nz = -ux;                      // right of the travel direction (x east, z north, seen from above)
            float h = bow * (4f / 3f);
            var a = new V3(ax, 0, az);
            var b = new V3(ax + dx / 3f + nx * h, 0, az + dz / 3f + nz * h);
            var c = new V3(ax + dx * 2f / 3f + nx * h, 0, az + dz * 2f / 3f + nz * h);
            var d = new V3(bx, 0, bz);
            return new Bez(a, b, c, d);
        }

        /// <summary>
        /// Builds the arcs and rings of a scene. heightAt(x, z) is the terrain height (null = flat 0). At most min(s.MaxCurves, 150) arcs are kept, the largest flows first
        /// (ties: origin then destination name, so the result is deterministic).
        /// </summary>
        public static OdArcSet Build(OdArcScene scene, OdWorldSettings s, Func<float, float, float> heightAt)
        {
            if (scene == null)
                return new OdArcSet { Projected = s.Projected };
            var set = new OdArcSet { Mode = scene.Kind, Projected = s.Projected };
            if (scene.Error != null || scene.Flows.Count == 0)
                return set;
            Func<float, float, float> h = heightAt ?? ((x, z) => 0f);
            int cap = Math.Max(1, Math.Min(OdWorldLimits.HardCapCurves, s.MaxCurves));

            var order = new List<int>();
            for (int i = 0; i < scene.Flows.Count; i++)
            {
                OdArcFlow f = scene.Flows[i];
                OdArcZone a = scene.Zones[f.From], b = scene.Zones[f.To];
                if (!a.HasPos || !b.HasPos || f.Value <= 0)
                    continue;
                float dx = b.X - a.X, dz = b.Z - a.Z;
                if (Math.Sqrt(dx * dx + dz * dz) < s.MinArcLengthM)
                {
                    set.DroppedShort++;
                    continue;
                }
                order.Add(i);
            }
            order.Sort((p, q) =>
            {
                OdArcFlow fp = scene.Flows[p], fq = scene.Flows[q];
                int c = fq.Value.CompareTo(fp.Value);
                if (c != 0) return c;
                c = string.CompareOrdinal(scene.Zones[fp.From].Name, scene.Zones[fq.From].Name);
                if (c != 0) return c;
                return string.CompareOrdinal(scene.Zones[fp.To].Name, scene.Zones[fq.To].Name);
            });
            if (order.Count > cap)
            {
                set.DroppedByCap = order.Count - cap;
                order.RemoveRange(cap, order.Count - cap);
            }
            if (order.Count == 0)
                return set;

            set.MaxValue = scene.Flows[order[0]].Value;
            float segLen = SegmentLength(order.Count, s.Projected);
            var used = new HashSet<int>();
            foreach (int fi in order)
            {
                OdArcFlow f = scene.Flows[fi];
                OdArcZone za = scene.Zones[f.From], zb = scene.Zones[f.To];
                float dx = zb.X - za.X, dz = zb.Z - za.Z;
                float len = (float)Math.Sqrt(dx * dx + dz * dz);
                float bow = BowFor(len, s);
                float arch = ArchHeight(len, s);
                Bez main = MainCurve(za.X, za.Z, zb.X, zb.Z, bow);
                int n = SegmentsFor(len, segLen);
                var arc = new OdArc
                {
                    FromName = za.Name,
                    ToName = zb.Name,
                    Mode = f.Mode ?? "other",
                    Value = f.Value,
                    Value01 = (float)(f.Value / set.MaxValue),
                    Color = OdModePalette.Color(f.Mode),
                    Length = len,
                };
                for (int k = 0; k < n; k++)
                {
                    float t0 = (float)k / n, t1 = (float)(k + 1) / n;
                    Bez seg = main.Sub(t0, t1);
                    // heights: terrain under the curve at the segment's four parameter stops (so the joints share one height), plus the offset and the arch
                    seg.A.Y = HeightOnCurve(main, t0, h, s, arch);
                    seg.B.Y = HeightOnCurve(main, t0 + (t1 - t0) / 3f, h, s, arch);
                    seg.C.Y = HeightOnCurve(main, t0 + (t1 - t0) * 2f / 3f, h, s, arch);
                    seg.D.Y = HeightOnCurve(main, t1, h, s, arch);
                    arc.Segments.Add(seg);
                }
                set.SegmentCount += n;
                arc.Mid = HeightPoint(main, 0.5f, h, s, arch);
                arc.Tip = arc.Segments[n - 1].D;
                Bez last = arc.Segments[n - 1];
                float tx = last.D.X - last.C.X, tz = last.D.Z - last.C.Z;
                float tl = (float)Math.Sqrt(tx * tx + tz * tz);
                if (tl < 1e-3f)
                {
                    tx = last.D.X - last.A.X;
                    tz = last.D.Z - last.A.Z;
                    tl = (float)Math.Sqrt(tx * tx + tz * tz);
                }
                arc.TipDirX = tl > 0 ? tx / tl : 0f;
                arc.TipDirZ = tl > 0 ? tz / tl : 1f;
                set.Arcs.Add(arc);
                used.Add(f.From);
                used.Add(f.To);
            }

            // rings: every zone that has an arc end (and the centre zone), sized by sqrt(total / largest total)
            double maxTotal = 0;
            foreach (int zi in used)
                maxTotal = Math.Max(maxTotal, scene.Zones[zi].Total);
            foreach (int zi in used)
            {
                OdArcZone z = scene.Zones[zi];
                set.Rings.Add(new OdRing
                {
                    Name = z.Name,
                    Total = z.Total,
                    IsCentre = z.IsCentre,
                    Size01 = maxTotal > 0 ? (float)Math.Sqrt(Math.Max(0, z.Total) / maxTotal) : 0.5f,
                    Pos = new V3(z.X, RingHeight(z.X, z.Z, h, s), z.Z),
                });
            }
            set.Rings.Sort((p, q) => q.Total.CompareTo(p.Total) != 0 ? q.Total.CompareTo(p.Total) : string.CompareOrdinal(p.Name, q.Name));
            return set;
        }

        private static float HeightOnCurve(Bez main, float t, Func<float, float, float> h, OdWorldSettings s, float arch)
        {
            V3 p = main.At(Math.Max(0f, Math.Min(1f, t)));
            return Safe(h(p.X, p.Z)) + s.HeightOffsetM + arch * (float)Math.Sin(Math.PI * Math.Max(0f, Math.Min(1f, t)));
        }

        private static V3 HeightPoint(Bez main, float t, Func<float, float, float> h, OdWorldSettings s, float arch)
        {
            V3 p = main.At(t);
            p.Y = HeightOnCurve(main, t, h, s, arch);
            return p;
        }

        /// <summary>The highest terrain at the centre and four points of the ring's radius (+ a small offset), so a flat ring is not buried on a slope.</summary>
        public static float RingHeight(float x, float z, Func<float, float, float> h, OdWorldSettings s)
        {
            float r = s.RingMaxM * 0.5f;
            float m = Safe(h(x, z));
            m = Math.Max(m, Safe(h(x + r, z)));
            m = Math.Max(m, Safe(h(x - r, z)));
            m = Math.Max(m, Safe(h(x, z + r)));
            m = Math.Max(m, Safe(h(x, z - r)));
            return m + s.HeightOffsetM * 0.5f;
        }

        private static float Safe(float v) => float.IsNaN(v) || float.IsInfinity(v) ? 0f : v;

        // ------------------------------------------------------------------------------------------------ width, opacity, zoom

        /// <summary>Width multiplier for a camera distance: 1 up to RefDistanceM, then proportional (constant screen width), capped at ZoomMax.</summary>
        public static float ZoomFactor(float distance, OdWorldSettings s)
        {
            if (!(distance > 0f))
                return 1f;
            return Math.Max(1f, Math.Min(s.ZoomMax, distance / Math.Max(1f, s.RefDistanceM)));
        }

        /// <summary>Arc width in metres at the reference distance: proportional to value / max value, clamped to [MinWidthM, MaxWidthM], times the owner's width scale.</summary>
        public static float BaseWidth(float value01, OdWorldSettings s)
        {
            float w = s.MaxWidthM * Math.Max(0f, Math.Min(1f, value01));
            w = Math.Max(s.MinWidthM, Math.Min(s.MaxWidthM, w));
            return w * s.WidthFactor;
        }

        /// <summary>Opacity of an arc: the owner's setting scaled by the flow's rank (the smallest flow gets MinOpacityFactor of it).</summary>
        public static float Alpha(float value01, OdWorldSettings s)
        {
            float v = Math.Max(0f, Math.Min(1f, value01));
            float f = s.MinOpacityFactor + (1f - s.MinOpacityFactor) * (float)Math.Sqrt(v);
            return Math.Max(0.04f, Math.Min(1f, s.Opacity * f));
        }

        // ------------------------------------------------------------------------------------------------ culling

        /// <summary>True when a bounding sphere (centre, radius) is worth drawing for this camera: inside the view distance and not behind the camera.</summary>
        public static bool Visible(V3 centre, float radius, OdWorldView view, OdWorldSettings s)
        {
            if (!view.HasCamera)
                return true;
            float vx = centre.X - view.CamX, vy = centre.Y - view.CamY, vz = centre.Z - view.CamZ;
            float d = (float)Math.Sqrt(vx * vx + vy * vy + vz * vz);
            if (d - radius > s.MaxViewDistanceM)
                return false;
            if (d <= radius || d < 1e-3f)
                return true;
            float cos = (vx * view.FwdX + vy * view.FwdY + vz * view.FwdZ) / d;
            // the cone test is widened by the angular radius of the sphere
            float slack = Math.Min(1f, radius / d);
            return cos + slack >= s.CullCosAngle;
        }

        public static float Distance(V3 p, OdWorldView view)
        {
            if (!view.HasCamera)
                return 0f;
            float vx = p.X - view.CamX, vy = p.Y - view.CamY, vz = p.Z - view.CamZ;
            return (float)Math.Sqrt(vx * vx + vy * vy + vz * vz);
        }

        // ------------------------------------------------------------------------------------------------ emit

        public sealed class EmitStats
        {
            public int Curves, Lines, Rings, ArcsDrawn, ArcsCulled, ArcsOverBudget;
        }

        /// <summary>
        /// Draws the set through the sink: per arc its segments (width and opacity by value, width widened by camera distance), a rounded start cap, a thicker last segment and an
        /// arrowhead of two barbs at the destination, then the zone rings. Stops adding arcs once MaxSegmentsDrawn segments are out (largest flows are first, so the small ones drop).
        /// </summary>
        public static EmitStats Emit(OdArcSet set, OdWorldSettings s, OdWorldView view, IOdOverlaySink sink)
        {
            var st = new EmitStats();
            if (set == null || sink == null)
                return st;
            int budget = s.MaxSegmentsDrawn;
            foreach (OdArc arc in set.Arcs)
            {
                if (st.Curves >= budget)
                {
                    st.ArcsOverBudget++;
                    continue;
                }
                float baseW = BaseWidth(arc.Value01, s);
                float alpha = Alpha(arc.Value01, s);
                Rgba col = arc.Color.WithAlpha(alpha);
                bool any = false;
                int n = arc.Segments.Count;
                for (int i = 0; i < n; i++)
                {
                    Bez seg = arc.Segments[i];
                    V3 c = new V3((seg.A.X + seg.D.X) * 0.5f, (seg.A.Y + seg.D.Y) * 0.5f, (seg.A.Z + seg.D.Z) * 0.5f);
                    float segLen = (float)Math.Sqrt((seg.D.X - seg.A.X) * (seg.D.X - seg.A.X) + (seg.D.Z - seg.A.Z) * (seg.D.Z - seg.A.Z));
                    float zoom = ZoomFactor(Distance(c, view), s);
                    float w = baseW * zoom;
                    if (!Visible(c, segLen * 0.75f + w, view, s))
                        continue;
                    if (st.Curves >= budget)
                        break;
                    bool last = i == n - 1;
                    sink.Curve(seg, col, last ? w * 1.35f : w, i == 0 ? 1f : 0f, 0f, s.Projected);
                    st.Curves++;
                    any = true;
                }
                if (any)
                {
                    st.ArcsDrawn++;
                    EmitArrowHead(arc, baseW, col, s, view, sink, st);
                }
                else
                    st.ArcsCulled++;
            }
            if (s.Markers)
                foreach (OdRing r in set.Rings)
                {
                    float zoom = ZoomFactor(Distance(r.Pos, view), s);
                    float diameter = (s.RingMinM + (s.RingMaxM - s.RingMinM) * Math.Max(0f, Math.Min(1f, r.Size01))) * zoom * (r.IsCentre ? 1.15f : 1f);
                    if (!Visible(r.Pos, diameter, view, s))
                        continue;
                    float a = Math.Max(0.2f, s.Opacity);
                    Rgba outline = r.IsCentre ? new Rgba(1f, 0.93f, 0.55f, a) : new Rgba(0.95f, 0.97f, 1f, a * 0.85f);
                    Rgba fill = outline.WithAlpha(0.05f * s.Opacity);
                    sink.Ring(r.Pos, diameter, outline, fill, Math.Max(2f, diameter * 0.045f), s.Projected);
                    st.Rings++;
                }
            return st;
        }

        /// <summary>Two barbs back from the destination tip (about 30 degrees either side of the arc's tangent).</summary>
        private static void EmitArrowHead(OdArc arc, float baseW, Rgba col, OdWorldSettings s, OdWorldView view, IOdOverlaySink sink, EmitStats st)
        {
            float zoom = ZoomFactor(Distance(arc.Tip, view), s);
            float w = baseW * zoom;
            float head = Math.Max(12f, Math.Min(Math.Max(12f, arc.Length * 0.25f), w * 3.2f));
            if (!Visible(arc.Tip, head, view, s))
                return;
            float dx = arc.TipDirX, dz = arc.TipDirZ;
            float px = dz, pz = -dx;                       // perpendicular
            const float spread = 0.55f;                    // tan of the barb angle
            V3 tip = arc.Tip;
            V3 b1 = new V3(tip.X - dx * head + px * head * spread, tip.Y, tip.Z - dz * head + pz * head * spread);
            V3 b2 = new V3(tip.X - dx * head - px * head * spread, tip.Y, tip.Z - dz * head - pz * head * spread);
            float bw = Math.Max(1.5f, w * 0.7f);
            sink.Line(b1, tip, col, bw);
            sink.Line(b2, tip, col, bw);
            st.Lines += 2;
        }
    }

    /// <summary>
    /// Counts failures of the rendering path and says when to switch the overlay off for good (until the owner re-enables it): MaxConsecutive failures in a row, or MaxTotal overall.
    /// A frame that succeeds resets the consecutive count.
    /// </summary>
    public sealed class OdFailureGuard
    {
        public int MaxConsecutive = 5;
        public int MaxTotal = 20;
        public int Consecutive { get; private set; }
        public int Total { get; private set; }
        public bool Tripped { get; private set; }
        public string LastMessage { get; private set; }

        /// <summary>Records a failure; returns true when the guard has just tripped (the caller switches the feature off).</summary>
        public bool Failure(string message)
        {
            Consecutive++;
            Total++;
            LastMessage = message;
            if (!Tripped && (Consecutive >= MaxConsecutive || Total >= MaxTotal))
            {
                Tripped = true;
                return true;
            }
            return false;
        }

        public void Success() => Consecutive = 0;

        public void Reset()
        {
            Consecutive = 0;
            Total = 0;
            Tripped = false;
            LastMessage = null;
        }
    }
}
