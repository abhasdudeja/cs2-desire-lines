using System;
using System.Collections.Generic;

namespace CS2Od.World
{
    // Game-free value types and settings of the in-world OD desire lines (docs/OD_WORLD.md). Nothing here references Game.*, Unity* or Colossal*: the geometry core is
    // compiled and unit-tested on its own (tests/dotnet_od_world). The game adapters (OdWorldArcSystem, OverlaySink) convert these to float3 / Bezier4x3 / Color.

    /// <summary>A world position: X east, Y up, Z north (the game's world axes).</summary>
    public struct V3
    {
        public float X, Y, Z;

        public V3(float x, float y, float z)
        {
            X = x;
            Y = y;
            Z = z;
        }

        public static V3 operator +(V3 a, V3 b) => new V3(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static V3 operator -(V3 a, V3 b) => new V3(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static V3 operator *(V3 a, float s) => new V3(a.X * s, a.Y * s, a.Z * s);
        public static V3 Lerp(V3 a, V3 b, float t) => new V3(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t, a.Z + (b.Z - a.Z) * t);
        public float LengthXZ() => (float)Math.Sqrt(X * X + Z * Z);
        public override string ToString() => "(" + X.ToString("0.#") + "," + Y.ToString("0.#") + "," + Z.ToString("0.#") + ")";
    }

    /// <summary>A cubic Bezier segment (the game's Bezier4x3).</summary>
    public struct Bez
    {
        public V3 A, B, C, D;

        public Bez(V3 a, V3 b, V3 c, V3 d)
        {
            A = a;
            B = b;
            C = c;
            D = d;
        }

        /// <summary>Point at t (0..1).</summary>
        public V3 At(float t)
        {
            float u = 1f - t;
            float w0 = u * u * u, w1 = 3f * u * u * t, w2 = 3f * u * t * t, w3 = t * t * t;
            return new V3(w0 * A.X + w1 * B.X + w2 * C.X + w3 * D.X, w0 * A.Y + w1 * B.Y + w2 * C.Y + w3 * D.Y, w0 * A.Z + w1 * B.Z + w2 * C.Z + w3 * D.Z);
        }

        /// <summary>Exact sub-curve between t0 and t1 (de Casteljau).</summary>
        public Bez Sub(float t0, float t1)
        {
            Bez right = SplitRight(this, t0);
            float local = t0 >= 1f ? 1f : (t1 - t0) / (1f - t0);
            return SplitLeft(right, local);
        }

        private static Bez SplitLeft(Bez c, float t)
        {
            V3 ab = V3.Lerp(c.A, c.B, t), bc = V3.Lerp(c.B, c.C, t), cd = V3.Lerp(c.C, c.D, t);
            V3 abc = V3.Lerp(ab, bc, t), bcd = V3.Lerp(bc, cd, t);
            V3 abcd = V3.Lerp(abc, bcd, t);
            return new Bez(c.A, ab, abc, abcd);
        }

        private static Bez SplitRight(Bez c, float t)
        {
            V3 ab = V3.Lerp(c.A, c.B, t), bc = V3.Lerp(c.B, c.C, t), cd = V3.Lerp(c.C, c.D, t);
            V3 abc = V3.Lerp(ab, bc, t), bcd = V3.Lerp(bc, cd, t);
            V3 abcd = V3.Lerp(abc, bcd, t);
            return new Bez(abcd, bcd, cd, c.D);
        }
    }

    public struct Rgba
    {
        public float R, G, B, A;

        public Rgba(float r, float g, float b, float a)
        {
            R = r;
            G = g;
            B = b;
            A = a;
        }

        public Rgba WithAlpha(float a) => new Rgba(R, G, B, a);

        /// <summary>#rrggbb (the panel's palette form) to a colour.</summary>
        public static Rgba Hex(string hex, float a = 1f)
        {
            int v = Convert.ToInt32(hex.TrimStart('#'), 16);
            return new Rgba(((v >> 16) & 255) / 255f, ((v >> 8) & 255) / 255f, (v & 255) / 255f, a);
        }
    }

    /// <summary>One colour per travel mode: the SAME palette as the panel (ui/src/lib/format.js MODE_COLORS; a test compares the two).</summary>
    public static class OdModePalette
    {
        public static readonly string[] Names = { "pedestrian", "car", "bus", "taxi", "truck", "tram", "train", "subway", "ferry", "ship", "aircraft", "bicycle", "service", "other" };
        public static readonly string[] Hex = { "#7ed36b", "#5aa9ff", "#ffb347", "#f2e15b", "#c28bff", "#ff7aa8", "#ff6b5e", "#46d1c4", "#6fd3ff", "#8aa1ff", "#d8d8d8", "#b6e36a", "#c7a37a", "#9aa4b2" };

        public static Rgba Color(string mode)
        {
            for (int i = 0; i < Names.Length; i++)
                if (string.Equals(Names[i], mode, StringComparison.OrdinalIgnoreCase))
                    return Rgba.Hex(Hex[i]);
            return Rgba.Hex(Hex[Hex.Length - 1]);
        }
    }

    /// <summary>
    /// The owner-facing switches (set from the World tab through OdWorldUiSystem) and the tuning knobs (code constants; see docs/OD_WORLD.md). A plain class so the controller and the
    /// tests share it. Reads and writes happen on the game's main thread.
    /// </summary>
    public sealed class OdWorldSettings
    {
        // ---- switches (UI) ----
        public bool Enabled;                       // default OFF: nothing is read or drawn until the owner turns it on
        public string Mode = "centre";             // "centre" (spider of the panel's centre zone) | "pairs" (top-N zone pairs of the panel's matrix)
        public int WidthPct = 100;                 // 25..400, multiplies the arc width
        public int OpacityPct = 80;                // 10..100
        public bool Markers = true;                // ring at every zone centroid
        public string Drape = "lifted";            // "lifted" (absolute curves at sampled terrain height + offset) | "projected" (the game's projected decal style)

        // ---- tuning knobs ----
        public int MaxCurves = OdWorldLimits.HardCapCurves; // arcs (zone to zone), never more than the hard cap
        public int MaxSegmentsDrawn = 2400;        // overlay curve budget per frame (arcs are split into segments so they follow the terrain)
        public float MinWidthM = 3f;               // arc width at the reference camera distance for the smallest flow
        public float MaxWidthM = 28f;              // ... and for the largest
        public float MinOpacityFactor = 0.35f;     // the smallest flow is drawn at this fraction of the opacity setting
        public float BowFraction = 0.16f;          // sideways bulge (peak) as a fraction of the arc length
        public float MinBowM = 14f;
        public float MaxBowFraction = 0.30f;
        public float HeightOffsetM = 3f;           // above the terrain
        public float ArchFraction = 0.015f;        // extra lift at mid span as a fraction of the length (so long arcs clear hills), capped by ArchMaxM
        public float ArchMaxM = 40f;
        public float MinArcLengthM = 40f;          // shorter pairs are not drawn as arcs (intra-zone trips show on the ring)
        public float RefDistanceM = 500f;          // camera distance at which widths are as configured
        public float ZoomMax = 10f;                // width multiplier at the far end (keeps lines visible from the whole-map view)
        public float MaxViewDistanceM = 16000f;    // beyond this nothing is drawn
        public float CullCosAngle = 0.22f;         // cone (about 154 degrees) around the camera forward; segments outside are skipped
        public float RingMinM = 30f;
        public float RingMaxM = 110f;
        public float RefreshSeconds = 8f;          // the OD reads are repeated this often while on (the recorder keeps adding trips)
        public float TerrainRefreshSeconds = 30f;  // geometry heights are resampled this often (terraforming)

        public OdWorldSettings Clone() => (OdWorldSettings)MemberwiseClone();

        /// <summary>Clamps every value to its legal range (a bad trigger argument can never produce a degenerate scene).</summary>
        public void Sanitize()
        {
            Mode = string.Equals(Mode, "pairs", StringComparison.OrdinalIgnoreCase) ? "pairs" : "centre";
            Drape = string.Equals(Drape, "projected", StringComparison.OrdinalIgnoreCase) ? "projected" : "lifted";
            WidthPct = Math.Max(25, Math.Min(400, WidthPct));
            OpacityPct = Math.Max(10, Math.Min(100, OpacityPct));
            MaxCurves = Math.Max(1, Math.Min(OdWorldLimits.HardCapCurves, MaxCurves));
            MaxSegmentsDrawn = Math.Max(50, Math.Min(6000, MaxSegmentsDrawn));
        }

        public bool Projected => Drape == "projected";
        public float WidthFactor => WidthPct / 100f;
        public float Opacity => OpacityPct / 100f;
    }

    public static class OdWorldLimits
    {
        /// <summary>No scene ever holds more arcs than this, whatever the settings say.</summary>
        public const int HardCapCurves = 150;
        public const int MinSegmentsPerArc = 4;
        public const int MaxSegmentsPerArc = 24;
    }

    // ------------------------------------------------------------------------------------------------ input scene (from the OD reads)

    public sealed class OdArcZone
    {
        public string Name;
        public float X, Z;
        public bool HasPos;
        public double Total;      // trips in the chosen measure that touch the zone (ring size)
        public bool IsCentre;
    }

    public sealed class OdArcFlow
    {
        public int From, To;      // indexes into OdArcScene.Zones
        public double Value;
        public string Mode;       // dominant mode (colour)
    }

    /// <summary>What the OD reads say, reduced to zone nodes and directed flows. Built by OdArcSceneParser; the geometry builder turns it into arcs.</summary>
    public sealed class OdArcScene
    {
        public string Kind = "";                    // "spider" | "matrix"
        public string Direction = "";               // spider: out | in | both
        public string Centre = "";                  // spider: the centre zone name
        public string Measure = "trips";
        public string Error;                        // set when the read failed or found nothing usable (a message for the owner)
        public readonly List<OdArcZone> Zones = new List<OdArcZone>();
        public readonly List<OdArcFlow> Flows = new List<OdArcFlow>();
        public int SkippedNoPosition;               // flows dropped because an end has no coordinates
        public int SkippedInternal;                 // intra-zone rows (matrix)
        public bool Truncated;

        public int ZoneIndex(string name)
        {
            for (int i = 0; i < Zones.Count; i++)
                if (string.Equals(Zones[i].Name, name, StringComparison.Ordinal))
                    return i;
            return -1;
        }
    }

    // ------------------------------------------------------------------------------------------------ built geometry

    public sealed class OdArc
    {
        public string FromName, ToName, Mode;
        public double Value;
        public float Value01;                       // value / the largest value of the scene
        public Rgba Color;                          // opaque mode colour; the alpha is applied at emit
        public float Length;                        // straight distance between the centroids (m)
        public V3 Mid;                              // middle of the drawn arc
        public V3 Tip;                              // end point at the destination
        public float TipDirX, TipDirZ;              // unit tangent at the destination (xz), for the arrowhead
        public readonly List<Bez> Segments = new List<Bez>();
    }

    public sealed class OdRing
    {
        public string Name;
        public V3 Pos;
        public float Size01;                        // sqrt(total / the largest total)
        public double Total;
        public bool IsCentre;
    }

    public sealed class OdArcSet
    {
        public readonly List<OdArc> Arcs = new List<OdArc>();   // sorted by value, largest first
        public readonly List<OdRing> Rings = new List<OdRing>();
        public double MaxValue;
        public int SegmentCount;
        public int DroppedByCap;                                // flows left out because of MaxCurves
        public int DroppedShort;
        public string Mode = "";
        public bool Projected;
    }
}
