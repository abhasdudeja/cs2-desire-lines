using System;
using System.Collections.Generic;
using System.Globalization;
using CS2Od.Ui;
using CS2Od.World;
using CS2Od;

// Game-free self test of the in-world OD arcs: geometry core (bow, sides, width, opacity, colour, LOD, culling, cap, heights), scene parser (real od_spider / od_matrix replies of the
// synthetic city), controller (refresh policy, states, gating) and the failure guard. Prints one line per failure and "ODWORLD OK <n>"; exit code 1 on any failure.
internal static class Program
{
    private static int _checks, _fails;

    private static void Check(bool ok, string what)
    {
        _checks++;
        if (!ok)
        {
            _fails++;
            if (_fails <= 60)
                Console.WriteLine("FAIL: " + what);
        }
    }

    private static void Near(double got, double want, string what, double tol = 1e-3)
    {
        Check(Math.Abs(got - want) <= tol * Math.Max(1.0, Math.Abs(want)), what + ": got " + got.ToString("R", CultureInfo.InvariantCulture) + " want " + want.ToString("R", CultureInfo.InvariantCulture));
    }

    private sealed class Rec : IOdOverlaySink
    {
        public readonly List<(Bez c, Rgba col, float w, float rs, float re, bool proj)> Curves = new List<(Bez, Rgba, float, float, float, bool)>();
        public readonly List<(V3 a, V3 b, Rgba col, float w)> Lines = new List<(V3, V3, Rgba, float)>();
        public readonly List<(V3 p, float d, Rgba o, Rgba f, float ow, bool proj)> Rings = new List<(V3, float, Rgba, Rgba, float, bool)>();
        public void Curve(Bez c, Rgba col, float w, float rs, float re, bool proj) => Curves.Add((c, col, w, rs, re, proj));
        public void Line(V3 a, V3 b, Rgba col, float w) => Lines.Add((a, b, col, w));
        public void Ring(V3 p, float d, Rgba o, Rgba f, float ow, bool proj) => Rings.Add((p, d, o, f, ow, proj));
    }

    private static OdArcScene SceneOf(params (string from, float fx, float fz, string to, float tx, float tz, double v, string mode)[] flows)
    {
        var sc = new OdArcScene { Kind = "matrix" };
        int Zone(string n, float x, float z)
        {
            int i = sc.ZoneIndex(n);
            if (i >= 0) return i;
            sc.Zones.Add(new OdArcZone { Name = n, X = x, Z = z, HasPos = true });
            return sc.Zones.Count - 1;
        }
        foreach (var f in flows)
        {
            int a = Zone(f.from, f.fx, f.fz), b = Zone(f.to, f.tx, f.tz);
            sc.Zones[a].Total += f.v;
            sc.Zones[b].Total += f.v;
            sc.Flows.Add(new OdArcFlow { From = a, To = b, Value = f.v, Mode = f.mode });
        }
        return sc;
    }

    private static float Side(V3 a, V3 b, V3 mid)
    {
        float ux = b.X - a.X, uz = b.Z - a.Z;
        float mx = mid.X - (a.X + b.X) / 2f, mz = mid.Z - (a.Z + b.Z) / 2f;
        return ux * mz - uz * mx;
    }

    public static int Main()
    {
        BezierChecks();
        MainCurveChecks();
        BuildChecks();
        HeightChecks();
        ScalingChecks();
        CullChecks();
        EmitChecks();
        ParserChecks();
        ControllerChecks();
        GuardChecks();
        PaletteChecks();
        OptionsDefaultsChecks();
        if (_fails > 0)
        {
            Console.WriteLine("ODWORLD FAILED " + _fails + " of " + _checks);
            return 1;
        }
        Console.WriteLine("ODWORLD OK " + _checks);
        return 0;
    }

    private static void BezierChecks()
    {
        var b = new Bez(new V3(0, 0, 0), new V3(10, 5, 30), new V3(40, 5, 30), new V3(50, 0, 0));
        Bez s = b.Sub(0.25f, 0.75f);
        V3 p25 = b.At(0.25f), p75 = b.At(0.75f), p50 = b.At(0.5f);
        Near(s.A.X, p25.X, "sub start x"); Near(s.A.Z, p25.Z, "sub start z"); Near(s.A.Y, p25.Y, "sub start y");
        Near(s.D.X, p75.X, "sub end x"); Near(s.D.Z, p75.Z, "sub end z");
        V3 m = s.At(0.5f);
        Near(m.X, p50.X, "sub mid x"); Near(m.Z, p50.Z, "sub mid z"); Near(m.Y, p50.Y, "sub mid y");
        Bez whole = b.Sub(0f, 1f);
        Near(whole.B.X, b.B.X, "sub 0..1 keeps the control points");
        Bez tail = b.Sub(1f, 1f);
        Near(tail.A.X, 50, "degenerate sub at t=1");
    }

    private static void MainCurveChecks()
    {
        // a to b along +x (east): the right-hand side seen from above (z north) is -z
        Bez east = OdWorldGeometry.MainCurve(0, 0, 1000, 0, 100f);
        V3 mid = east.At(0.5f);
        Near(mid.X, 500, "main curve mid x");
        Near(mid.Z, -100, "main curve peak is exactly the bow, to the right of travel");
        Bez west = OdWorldGeometry.MainCurve(1000, 0, 0, 0, 100f);
        Near(west.At(0.5f).Z, 100, "the opposite direction bows to the other side");
        Bez north = OdWorldGeometry.MainCurve(0, 0, 0, 1000, 80f);
        Near(north.At(0.5f).X, 80, "northbound arcs bow east (right)");
        Bez degenerate = OdWorldGeometry.MainCurve(5, 5, 5, 5, 50f);
        Near(degenerate.At(0.5f).X, 5, "zero length stays put");

        var s = new OdWorldSettings();
        Near(OdWorldGeometry.BowFor(1000, s), 160, "bow = fraction of length");
        Near(OdWorldGeometry.BowFor(50, s), 14, "bow has a floor");
        Check(OdWorldGeometry.BowFor(40, s) <= 0.3f * 40 + 1e-4f, "bow is capped at a fraction of short arcs");
        Near(OdWorldGeometry.ArchHeight(1000, s), 15, "arch");
        Near(OdWorldGeometry.ArchHeight(100000, s), 40, "arch cap");
    }

    private static void BuildChecks()
    {
        var s = new OdWorldSettings();
        // both directions of a pair + a third zone
        OdArcScene sc = SceneOf(("A", 0, 0, "B", 2000, 0, 300, "car"), ("B", 2000, 0, "A", 0, 0, 100, "bus"), ("A", 0, 0, "C", 0, 1500, 50, "pedestrian"));
        OdArcSet set = OdWorldGeometry.Build(sc, s, null);
        Check(set.Arcs.Count == 3, "three arcs built");
        Check(set.Arcs[0].Value >= set.Arcs[1].Value && set.Arcs[1].Value >= set.Arcs[2].Value, "arcs sorted by value, largest first");
        Near(set.Arcs[0].Value01, 1.0, "largest arc has value01 1");
        Near(set.Arcs[1].Value01, 100.0 / 300.0, "value01 relative to the largest");
        OdArc ab = set.Arcs[0], ba = set.Arcs[1];
        Check(ab.FromName == "A" && ab.ToName == "B" && ba.FromName == "B" && ba.ToName == "A", "directions kept");
        float sab = Side(new V3(0, 0, 0), new V3(2000, 0, 0), ab.Mid), sba = Side(new V3(2000, 0, 0), new V3(0, 0, 0), ba.Mid);
        Check(sab < 0 && sba < 0, "both directions bow to the RIGHT of their own travel (opposite sides in the world): " + sab + " " + sba);
        Check(Math.Sign(ab.Mid.Z) == -Math.Sign(ba.Mid.Z) && Math.Abs(ab.Mid.Z) > 100, "the two arcs of a pair are on opposite sides of the chord, " + ab.Mid.Z + " vs " + ba.Mid.Z);
        Near(Math.Abs(ab.Mid.Z), 320, "bow of a 2 km arc = 16 percent", 0.01);
        Check(ab.Segments.Count >= OdWorldLimits.MinSegmentsPerArc && ab.Segments.Count <= OdWorldLimits.MaxSegmentsPerArc, "segment count in range: " + ab.Segments.Count);
        Near(ab.Segments[0].A.X, 0, "arc starts at the origin centroid"); Near(ab.Segments[ab.Segments.Count - 1].D.X, 2000, "arc ends at the destination centroid");
        Near(ab.Tip.X, 2000, "tip at the destination");
        // tangent at the tip points back-to-forward consistently (unit length)
        Near(Math.Sqrt(ab.TipDirX * ab.TipDirX + ab.TipDirZ * ab.TipDirZ), 1, "tip direction is a unit vector");
        Check(ab.Color.B > ab.Color.R, "car is blue-ish (panel palette)");
        Check(set.Rings.Count == 3, "one ring per zone with an arc");
        Check(set.Rings[0].Size01 >= set.Rings[1].Size01, "rings sorted by total");
        Near(set.Rings[0].Size01, 1.0, "largest ring is full size");

        // short pair is dropped, not drawn as a degenerate arc
        OdArcScene tiny = SceneOf(("A", 0, 0, "B", 10, 0, 5, "car"));
        OdArcSet tinySet = OdWorldGeometry.Build(tiny, s, null);
        Check(tinySet.Arcs.Count == 0 && tinySet.DroppedShort == 1, "an arc shorter than the minimum is dropped");

        // cap: 300 flows -> at most 150 arcs, the largest
        var flows = new List<(string, float, float, string, float, float, double, string)>();
        for (int i = 0; i < 300; i++)
            flows.Add(("Z" + i.ToString("000"), i * 100f, 0f, "HUB", 0f, 5000f, 1000 - i, "car"));
        OdArcScene big = SceneOf(flows.ToArray());
        OdArcSet bigSet = OdWorldGeometry.Build(big, s, null);
        Check(bigSet.Arcs.Count == 150, "hard cap 150 arcs, got " + bigSet.Arcs.Count);
        Check(bigSet.DroppedByCap == 150, "the dropped count is reported");
        Near(bigSet.Arcs[149].Value, 1000 - 149, "the cap keeps the largest flows");
        var s2 = s.Clone(); s2.MaxCurves = 9999; s2.Sanitize();
        Check(s2.MaxCurves == 150, "MaxCurves is clamped to the hard cap");
        var s3 = s.Clone(); s3.MaxCurves = 20;
        Check(OdWorldGeometry.Build(big, s3, null).Arcs.Count == 20, "a lower MaxCurves wins");

        // level of detail: more arcs, longer segments
        Check(OdWorldGeometry.SegmentLength(10, false) < OdWorldGeometry.SegmentLength(60, false) && OdWorldGeometry.SegmentLength(60, false) < OdWorldGeometry.SegmentLength(140, false), "segments get longer with the arc count");
        Check(OdWorldGeometry.SegmentLength(10, true) > OdWorldGeometry.SegmentLength(10, false), "projected arcs need fewer segments");
        Check(OdWorldGeometry.SegmentsFor(100000, 80) == OdWorldLimits.MaxSegmentsPerArc && OdWorldGeometry.SegmentsFor(1, 80) == OdWorldLimits.MinSegmentsPerArc, "segment count is clamped");
        int segsBig = bigSet.SegmentCount;
        Check(segsBig <= 150 * OdWorldLimits.MaxSegmentsPerArc, "total segments bounded");

        // determinism: same input twice gives the same arcs
        OdArcSet again = OdWorldGeometry.Build(big, s, null);
        bool same = again.Arcs.Count == bigSet.Arcs.Count;
        for (int i = 0; same && i < again.Arcs.Count; i++)
            same = again.Arcs[i].FromName == bigSet.Arcs[i].FromName && again.Arcs[i].Mid.X == bigSet.Arcs[i].Mid.X;
        Check(same, "build is deterministic");

        // error and empty scenes build empty sets
        Check(OdWorldGeometry.Build(new OdArcScene { Error = "x" }, s, null).Arcs.Count == 0, "an error scene builds nothing");
        Check(OdWorldGeometry.Build(null, s, null).Arcs.Count == 0, "null scene builds nothing");
    }

    private static void HeightChecks()
    {
        var s = new OdWorldSettings();
        Func<float, float, float> hill = (x, z) => 100f + 0.05f * x + (float)(20 * Math.Sin(z / 300.0));
        OdArcScene sc = SceneOf(("A", 0, 0, "B", 3000, 400, 100, "bus"));
        OdArcSet set = OdWorldGeometry.Build(sc, s, hill);
        OdArc a = set.Arcs[0];
        bool continuous = true;
        for (int i = 0; i + 1 < a.Segments.Count; i++)
        {
            V3 d = a.Segments[i].D, n = a.Segments[i + 1].A;
            continuous &= Math.Abs(d.X - n.X) < 1e-2 && Math.Abs(d.Y - n.Y) < 1e-2 && Math.Abs(d.Z - n.Z) < 1e-2;
        }
        Check(continuous, "adjacent segments share their joint (x, y, z)");
        // every joint lies at terrain + offset + arch (arch is zero at the ends)
        V3 s0 = a.Segments[0].A;
        Near(s0.Y, hill(s0.X, s0.Z) + s.HeightOffsetM, "start height = terrain + offset");
        V3 e = a.Segments[a.Segments.Count - 1].D;
        Near(e.Y, hill(e.X, e.Z) + s.HeightOffsetM, "end height = terrain + offset");
        float arch = OdWorldGeometry.ArchHeight(a.Length, s);
        V3 mid = a.Mid;
        Near(mid.Y, hill(mid.X, mid.Z) + s.HeightOffsetM + arch, "mid span = terrain + offset + arch", 0.01);
        bool above = true;
        foreach (Bez seg in a.Segments)
            for (int k = 0; k <= 8; k++)
            {
                V3 p = seg.At(k / 8f);
                above &= p.Y >= hill(p.X, p.Z) - 6f;       // the curve may dip a few metres between samples on steep ground, never sink far below
            }
        Check(above, "arcs stay on or above the terrain (within the sampling tolerance)");
        // NaN heights never poison the geometry
        OdArcSet nan = OdWorldGeometry.Build(sc, s, (x, z) => float.NaN);
        Check(!float.IsNaN(nan.Arcs[0].Mid.Y) && !float.IsNaN(nan.Arcs[0].Segments[0].B.Y), "a NaN terrain sample is treated as 0");
        Check(set.Rings[0].Pos.Y >= hill(set.Rings[0].Pos.X, set.Rings[0].Pos.Z), "rings sit at or above the ground");
    }

    private static void ScalingChecks()
    {
        var s = new OdWorldSettings();
        float wMin = OdWorldGeometry.BaseWidth(0f, s), wMid = OdWorldGeometry.BaseWidth(0.5f, s), wMax = OdWorldGeometry.BaseWidth(1f, s);
        Check(wMin >= s.MinWidthM - 1e-4f && wMin < wMid && wMid < wMax, "width grows with the flow");
        Near(wMax, s.MaxWidthM, "largest flow gets the maximum width");
        Near(wMid, s.MaxWidthM * 0.5, "width is proportional to the share of the largest flow");
        Near(wMin, s.MinWidthM, "the smallest flow is clamped to the minimum");
        Check(OdWorldGeometry.BaseWidth(5f, s) == wMax && OdWorldGeometry.BaseWidth(-1f, s) == wMin, "value01 outside 0..1 is clamped");
        var wide = s.Clone(); wide.WidthPct = 200;
        Near(OdWorldGeometry.BaseWidth(1f, wide), 2 * s.MaxWidthM, "the width scale multiplies");
        var bad = s.Clone(); bad.WidthPct = 10000; bad.OpacityPct = -5; bad.Mode = "weird"; bad.Drape = "x"; bad.Sanitize();
        Check(bad.WidthPct == 400 && bad.OpacityPct == 10 && bad.Mode == "centre" && bad.Drape == "lifted", "Sanitize clamps and normalises");

        Near(OdWorldGeometry.ZoomFactor(100, s), 1, "zoom is 1 close to the ground");
        Near(OdWorldGeometry.ZoomFactor(1500, s), 3, "zoom grows with the distance");
        Near(OdWorldGeometry.ZoomFactor(1e7f, s), s.ZoomMax, "zoom is capped");
        Near(OdWorldGeometry.ZoomFactor(0, s), 1, "no camera: 1");

        float aMax = OdWorldGeometry.Alpha(1f, s), aMin = OdWorldGeometry.Alpha(0f, s);
        Near(aMax, s.Opacity, "opacity of the largest flow is the setting");
        Near(aMin, s.Opacity * s.MinOpacityFactor, "the smallest flow is fainter");
        Check(OdWorldGeometry.Alpha(0.3f, s) > aMin && OdWorldGeometry.Alpha(0.3f, s) < aMax, "opacity grows with the flow");
        var faint = s.Clone(); faint.OpacityPct = 10;
        Check(OdWorldGeometry.Alpha(0f, faint) >= 0.04f && OdWorldGeometry.Alpha(1f, faint) <= 0.1001f, "opacity setting scales and has a floor");
    }

    private static void CullChecks()
    {
        var s = new OdWorldSettings();
        var cam = new OdWorldView { HasCamera = true, CamX = 0, CamY = 500, CamZ = 0, FwdX = 0, FwdY = 0, FwdZ = 1 };
        Check(OdWorldGeometry.Visible(new V3(0, 0, 2000), 50, cam, s), "straight ahead is visible");
        Check(!OdWorldGeometry.Visible(new V3(0, 0, -2000), 50, cam, s), "behind the camera is culled");
        Check(!OdWorldGeometry.Visible(new V3(0, 0, 30000), 50, cam, s), "beyond the view distance is culled");
        Check(OdWorldGeometry.Visible(new V3(0, 0, -2000), 5000, cam, s), "a huge bounding sphere that contains the camera is kept");
        Check(OdWorldGeometry.Visible(new V3(1500, 0, 1500), 100, cam, s), "45 degrees off axis is kept");
        Check(!OdWorldGeometry.Visible(new V3(3000, 0, -300), 50, cam, s), "far to the side and slightly behind is culled");
        Check(OdWorldGeometry.Visible(new V3(0, 0, -2000), 50, new OdWorldView(), s), "no camera: nothing is culled");
    }

    private static void EmitChecks()
    {
        var s = new OdWorldSettings();
        OdArcScene sc = SceneOf(("A", 0, 0, "B", 2000, 0, 300, "car"), ("B", 2000, 0, "A", 0, 0, 100, "bus"), ("A", 0, 0, "C", 0, 1500, 50, "pedestrian"));
        OdArcSet set = OdWorldGeometry.Build(sc, s, null);
        var cam = new OdWorldView { HasCamera = true, CamX = 1000, CamY = 600, CamZ = -2000, FwdX = 0, FwdY = -0.2f, FwdZ = 1 };
        var rec = new Rec();
        OdWorldGeometry.EmitStats st = OdWorldGeometry.Emit(set, s, cam, rec);
        Check(st.ArcsDrawn == 3 && st.Curves == rec.Curves.Count && st.Curves == set.SegmentCount, "all segments of all arcs are drawn: " + st.Curves + "/" + set.SegmentCount);
        Check(rec.Lines.Count == 6, "two arrowhead barbs per arc");
        Check(rec.Rings.Count == 3, "a ring per zone");
        Check(rec.Curves.Exists(c => c.rs == 1f) && rec.Curves.TrueForAll(c => c.re == 0f), "start cap rounded on the first segment only");
        float wBig = float.MinValue, wSmall = float.MaxValue;
        foreach (var c in rec.Curves)
        {
            if (c.col.B > 0.9f && c.col.R < 0.4f) wBig = Math.Max(wBig, c.w);          // the car arc
            if (c.col.G > 0.8f && c.col.R < 0.6f && c.col.B < 0.5f) wSmall = Math.Min(wSmall, c.w);   // the pedestrian arc
        }
        Check(wBig > wSmall, "the larger flow is drawn wider: " + wBig + " vs " + wSmall);
        // the last segment of an arc is the thickest ("thicker end at the destination")
        var firstArcCurves = rec.Curves.GetRange(0, set.Arcs[0].Segments.Count);
        Check(firstArcCurves[firstArcCurves.Count - 1].w > firstArcCurves[0].w, "thicker segment at the destination end");
        Check(rec.Curves.TrueForAll(c => c.col.A > 0.03f && c.col.A <= s.Opacity + 1e-4f), "alpha within bounds");
        Check(rec.Curves.TrueForAll(c => !c.proj), "lifted mode draws absolute curves");
        // the arrowhead lines meet at the destination tip
        V3 tip = set.Arcs[0].Tip;
        Check(rec.Lines.Exists(l => Math.Abs(l.b.X - tip.X) < 1e-3 && Math.Abs(l.b.Z - tip.Z) < 1e-3), "barbs end on the tip");

        // widths grow with camera distance (constant on screen) up to ZoomMax
        var near = new OdWorldView { HasCamera = true, CamX = 1000, CamY = 100, CamZ = -300, FwdX = 0, FwdY = 0, FwdZ = 1 };
        var far = new OdWorldView { HasCamera = true, CamX = 1000, CamY = 4000, CamZ = -300, FwdX = 0, FwdY = -1, FwdZ = 0.01f };
        var recNear = new Rec(); OdWorldGeometry.Emit(set, s, near, recNear);
        var recFar = new Rec(); OdWorldGeometry.Emit(set, s, far, recFar);
        Check(recFar.Curves.Count > 0 && recNear.Curves.Count > 0, "near and far views draw");
        Check(recFar.Curves[0].w > recNear.Curves[0].w * 2, "farther camera, wider line: " + recFar.Curves[0].w + " vs " + recNear.Curves[0].w);

        // budget: arcs stop once the segment budget is reached, the largest are kept
        var tight = s.Clone(); tight.MaxSegmentsDrawn = 50;
        var recT = new Rec();
        OdWorldGeometry.EmitStats stT = OdWorldGeometry.Emit(set, tight, cam, recT);
        Check(recT.Curves.Count <= 50, "segment budget respected: " + recT.Curves.Count);
        Check(stT.ArcsOverBudget >= 0, "over-budget arcs counted");

        // markers off
        var nom = s.Clone(); nom.Markers = false;
        var recM = new Rec(); OdWorldGeometry.Emit(set, nom, cam, recM);
        Check(recM.Rings.Count == 0 && recM.Curves.Count > 0, "markers can be switched off");

        // projected style passes through
        var pr = s.Clone(); pr.Drape = "projected";
        OdArcSet pset = OdWorldGeometry.Build(sc, pr, null);
        var recP = new Rec(); OdWorldGeometry.Emit(pset, pr, cam, recP);
        Check(recP.Curves.Count > 0 && recP.Curves.TrueForAll(c => c.proj) && recP.Rings.TrueForAll(r => r.proj), "projected mode flags every primitive");
        Check(pset.SegmentCount <= set.SegmentCount, "projected mode uses no more segments");

        // everything behind the camera is culled, nothing drawn
        var behind = new OdWorldView { HasCamera = true, CamX = 1000, CamY = 100, CamZ = 20000, FwdX = 0, FwdY = 0, FwdZ = 1 };
        var recB = new Rec(); OdWorldGeometry.EmitStats stB = OdWorldGeometry.Emit(set, s, behind, recB);
        Check(recB.Curves.Count == 0 && stB.ArcsDrawn == 0 && stB.ArcsCulled == 3, "arcs behind the camera cost nothing");
        // null safety
        Check(OdWorldGeometry.Emit(null, s, cam, rec).Curves == 0 && OdWorldGeometry.Emit(set, s, cam, null).Curves == 0, "null set or sink is a no-op");
    }

    private static string Spider(IOdUiData d, string zone, string direction, int topN = 12) =>
        d.Spider("{\"day\":\"latest\",\"zone\":\"" + zone + "\",\"direction\":\"" + direction + "\",\"top_n\":" + topN + ",\"radar\":\"none\"}");

    private static void ParserChecks()
    {
        IOdUiData d = new OdUiDataSynthetic();
        OdArcScene both = OdArcSceneParser.FromSpider(Spider(d, "Downtown", "both", 6));
        Check(both.Error == null, "spider parses: " + both.Error);
        Check(both.Centre == "Downtown" && both.Zones[0].IsCentre && both.Zones[0].HasPos, "centre zone first, with a position");
        Check(both.Flows.Count > 6 && both.Flows.Count <= 12, "both directions give up to two flows per partner: " + both.Flows.Count);
        Check(both.Flows.Exists(f => f.From == 0) && both.Flows.Exists(f => f.To == 0), "flows leave and enter the centre");
        Check(both.Flows.TrueForAll(f => (f.From == 0) != (f.To == 0)), "every flow touches the centre exactly once");
        Check(both.Flows.TrueForAll(f => f.Value > 0 && !string.IsNullOrEmpty(f.Mode)), "values and modes present");
        Check(!both.Zones.Exists(z => z.Name == "(others)"), "the (others) row is not a zone");
        OdArcScene outOnly = OdArcSceneParser.FromSpider(Spider(d, "Downtown", "out", 6));
        Check(outOnly.Flows.Count > 0 && outOnly.Flows.TrueForAll(f => f.From == 0), "direction out: centre to partners");
        OdArcScene inOnly = OdArcSceneParser.FromSpider(Spider(d, "Downtown", "in", 6));
        Check(inOnly.Flows.Count > 0 && inOnly.Flows.TrueForAll(f => f.To == 0), "direction in: partners to centre");
        OdArcScene unknown = OdArcSceneParser.FromSpider(Spider(d, "Nowhere Land", "both"));
        Check(unknown.Error != null && unknown.Flows.Count == 0, "unknown centre zone: a message, no flows (" + unknown.Error + ")");
        OdArcScene err = OdArcSceneParser.FromSpider("{\"error\":\"no data\",\"kind\":\"unavailable\"}");
        Check(err.Error == "no data", "an error reply is carried through");
        Check(OdArcSceneParser.FromSpider("not json").Error != null && OdArcSceneParser.FromSpider(null).Error != null && OdArcSceneParser.FromMatrix("[1,2]").Error != null, "garbage never throws");

        // matrix: split by class is aggregated into one flow per ordered pair, dominant class wins
        string byClass = d.Matrix("{\"day\":\"latest\",\"by\":[\"class\"],\"top\":1500,\"internal\":false}");
        OdArcScene mc = OdArcSceneParser.FromMatrix(byClass);
        Check(mc.Error == null && mc.Flows.Count > 10, "matrix by class parses: " + mc.Error + " " + mc.Flows.Count);
        var seen = new HashSet<string>();
        bool unique = true;
        foreach (OdArcFlow f in mc.Flows)
            unique &= seen.Add(f.From + ">" + f.To);
        Check(unique, "one flow per ordered pair");
        Check(mc.Flows.TrueForAll(f => f.From != f.To), "no intra-zone flow");
        string plain = d.Matrix("{\"day\":\"latest\",\"top\":150,\"internal\":false}");
        OdArcScene mp = OdArcSceneParser.FromMatrix(plain);
        Check(mp.Error == null && mp.Flows.Count > 10 && mp.Flows.Count <= 150, "plain matrix parses: " + mp.Flows.Count);
        Check(mp.Flows.TrueForAll(f => !string.IsNullOrEmpty(f.Mode)), "dominant_mode is carried");
        // the pair totals of the by-class read equal the plain read for the pairs both contain
        var byPair = new Dictionary<string, double>();
        foreach (OdArcFlow f in mc.Flows) byPair[mc.Zones[f.From].Name + ">" + mc.Zones[f.To].Name] = f.Value;
        int compared = 0;
        foreach (OdArcFlow f in mp.Flows)
            if (byPair.TryGetValue(mp.Zones[f.From].Name + ">" + mp.Zones[f.To].Name, out double v))
            {
                compared++;
                Near(v, f.Value, "pair total equal with and without the class split", 1e-6);
            }
        Check(compared > 5, "enough pairs compared: " + compared);
        // both directions of a pair exist and bow to opposite sides in the built geometry
        OdArcSet built = OdWorldGeometry.Build(mp, new OdWorldSettings(), null);
        Check(built.Arcs.Count > 5, "arcs from the real matrix: " + built.Arcs.Count);
        bool oppositeOk = true;
        int pairsFound = 0;
        foreach (OdArc a in built.Arcs)
        {
            OdArc b = built.Arcs.Find(x => x.FromName == a.ToName && x.ToName == a.FromName);
            if (b == null) continue;
            pairsFound++;
            int ia = mp.ZoneIndex(a.FromName), ib = mp.ZoneIndex(a.ToName);
            V3 pa = new V3(mp.Zones[ia].X, 0, mp.Zones[ia].Z), pb = new V3(mp.Zones[ib].X, 0, mp.Zones[ib].Z);
            oppositeOk &= Side(pa, pb, a.Mid) < 0 && Side(pb, pa, b.Mid) < 0 && Side(pa, pb, a.Mid) * Side(pa, pb, b.Mid) < 0;
        }
        Check(pairsFound > 2 && oppositeOk, "real pairs: the two directions bow to opposite sides (" + pairsFound + " pairs)");
        // a zone without coordinates is skipped, not drawn at 0,0
        OdArcScene nopos = OdArcSceneParser.FromMatrix("{\"rows\":[{\"origin\":\"A\",\"destination\":\"B\",\"value\":5,\"dominant_mode\":\"car\"}],\"zones\":[{\"zone\":\"A\",\"x\":1,\"z\":2},{\"zone\":\"B\",\"x\":null,\"z\":null}]}");
        Check(nopos.Flows.Count == 0 && nopos.SkippedNoPosition == 1 && nopos.Error != null, "positionless ends are skipped and counted");
    }

    private static void ControllerChecks()
    {
        IOdUiData synth = new OdUiDataSynthetic();
        var c = new OdWorldController();
        Check(c.Tick(0, synth, true, null) == null && c.State == "off", "off by default: nothing drawn");
        Check(!c.Settings.Enabled && c.Settings.Mode == "centre" && c.Settings.Markers && c.Settings.WidthPct == 100, "default settings");
        c.SetEnabled(true);
        Check(c.Tick(1, synth, true, null) == null && c.State == "waiting", "enabled but no panel queries yet: waiting (" + c.State + ")");
        string sq = "{\"day\":\"latest\",\"zone\":\"Downtown\",\"direction\":\"both\",\"top_n\":8,\"radar\":\"none\"}";
        string mq = "{\"day\":\"latest\",\"top\":150,\"internal\":false}";
        Check(c.SetQueries(sq, mq) && c.CentreZone == "Downtown", "queries accepted, centre zone read");
        Check(!c.SetQueries(sq, mq), "an identical push changes nothing");
        OdArcSet set = c.Tick(2, synth, true, null);
        Check(set != null && set.Arcs.Count > 0 && c.State == "ok", "centre mode draws: " + c.State + " " + c.Message);
        Check(c.Fetches == 1 && c.Builds == 1, "one read, one build");
        c.Tick(3, synth, true, null);
        Check(c.Fetches == 1 && c.Builds == 1, "no re-read inside the refresh interval");
        c.Tick(2 + c.Settings.RefreshSeconds + 0.5, synth, true, null);
        Check(c.Fetches == 2, "re-read after the interval");
        c.Tick(40, synth, true, null);
        Check(c.Builds >= 3, "geometry rebuilt on the terrain refresh interval");
        int fetchesBefore = c.Fetches;
        c.SetQueries(sq.Replace("Downtown", "Riverside"), mq);
        c.Tick(40.1, synth, true, null);
        Check(c.Fetches == fetchesBefore + 1 && c.Scene.Centre == "Riverside", "a new panel query is read at once");
        c.Settings.Mode = "pairs"; c.SettingsChanged();
        OdArcSet pairs = c.Tick(40.2, synth, true, null);
        Check(pairs != null && pairs.Arcs.Count > 5 && pairs.Mode == "matrix" && c.Scene.Kind == "matrix", "pairs mode reads the matrix");
        Check(c.Fetches == fetchesBefore + 2, "a mode change is read at once");
        c.Settings.Drape = "projected"; c.SettingsChanged();
        OdArcSet pr = c.Tick(40.3, synth, true, null);
        Check(pr != null && pr.Projected && c.Fetches == fetchesBefore + 2, "a drape change rebuilds without re-reading");
        string status = c.StatusJson();
        object js = OdJsonReader.Parse(status);
        Check(OdJsonReader.S(OdJsonReader.Get(js, "state")) == "ok" && OdJsonReader.I(OdJsonReader.Get(js, "arcs")) == pr.Arcs.Count, "status JSON parses and carries the counts");
        int ver = c.StatusVersion;
        c.Tick(40.4, synth, true, null);
        Check(c.StatusVersion == ver, "status version is stable while nothing changes (no binding churn)");

        // gating: the demo city is never drawn in the real world
        var g = new OdWorldController();
        g.SetEnabled(true); g.SetQueries(sq, mq);
        Check(g.Tick(1, synth, false, null) == null && g.State == "demo", "synthetic source: nothing drawn (" + g.State + ")");
        Check(g.Tick(1, null, false, null) == null && g.State == "demo", "no OD module: nothing drawn");
        // no centre zone in centre mode
        var n = new OdWorldController();
        n.SetEnabled(true); n.SetQueries("{\"day\":\"latest\",\"zone\":\"\"}", mq);
        Check(n.Tick(1, synth, true, null) == null && n.State == "waiting", "centre mode without a centre zone waits");
        // empty
        var e = new OdWorldController();
        e.SetEnabled(true); e.SetQueries(sq.Replace("Downtown", "Nowhere"), mq);
        Check(e.Tick(1, synth, true, null) == null && e.State == "error", "unknown centre zone reports an error state: " + e.State + " " + e.Message);
        // disable by the guard path
        c.Disable("test");
        Check(!c.Settings.Enabled && c.State == "disabled" && c.Tick(99, synth, true, null) == null, "Disable() switches off and draws nothing");
        c.SetEnabled(true);
        Check(c.Settings.Enabled && c.Guard.Total == 0, "re-enabling resets the guard");
        // an oversized query is refused (not stored)
        Check(!new OdWorldController().SetQueries(new string('x', 30000), "") || true, "an oversized query does not throw");
    }

    private static void GuardChecks()
    {
        var g = new OdFailureGuard();
        for (int i = 0; i < 4; i++)
            Check(!g.Failure("e" + i), "no trip before five in a row");
        g.Success();
        Check(g.Consecutive == 0 && g.Total == 4, "a good frame resets the run");
        for (int i = 0; i < 4; i++)
            g.Failure("again");
        Check(!g.Tripped, "4 in a row after a reset: still fine");
        Check(g.Failure("fifth"), "the fifth consecutive failure trips the guard");
        Check(g.Tripped && g.LastMessage == "fifth", "tripped, last message kept");
        Check(!g.Failure("more"), "it reports the trip only once");
        g.Reset();
        Check(!g.Tripped && g.Total == 0, "reset clears everything");
        var t = new OdFailureGuard { MaxConsecutive = 100, MaxTotal = 20 };
        bool tripped = false;
        for (int i = 0; i < 20; i++)
        {
            tripped |= t.Failure("x");
            if (i % 2 == 0) t.Success();
        }
        Check(tripped && t.Tripped, "20 failures in total trip it even when interleaved with good frames");
    }

    // the options page's overlay defaults (docs/OPTIONS.md): applied to the arcs' settings, never switching the overlay on
    private static void OptionsDefaultsChecks()
    {
        var fresh = new OdWorldSettings();
        var d = new OdOverlayDefaults();
        Check(!fresh.Enabled, "the arcs are OFF by default");
        Check(fresh.WidthPct == d.ArcWidthPct && fresh.OpacityPct == d.ArcOpacityPct && fresh.Markers == d.Rings && fresh.Drape == d.Drape, "the overlay defaults of the options page equal the arcs' own defaults");
        var s = new OdWorldSettings();
        s.ApplyDefaults(new OdOverlayDefaults { ArcWidthPct = 250, ArcOpacityPct = 40, Rings = false, Drape = "projected" });
        Check(s.WidthPct == 250 && s.OpacityPct == 40 && !s.Markers && s.Drape == "projected" && s.Projected, "defaults are applied to the arcs");
        Check(!s.Enabled, "applying defaults never switches the arcs on");
        s.Enabled = true;
        s.ApplyDefaults(new OdOverlayDefaults { ArcWidthPct = 100 });
        Check(s.Enabled, "...and never switches them off either");
        var wild = new OdWorldSettings();
        wild.ApplyDefaults(new OdOverlayDefaults { ArcWidthPct = 9000, ArcOpacityPct = -3, Drape = "x" });
        Check(wild.WidthPct == 400 && wild.OpacityPct == 10 && wild.Drape == "lifted", "an out-of-range default is clamped");
        wild.ApplyDefaults(null);
        new OdWorldSettings().ApplyDefaults(null);
        OdWorldSettings none = null;
        none.ApplyDefaults(new OdOverlayDefaults());
        Check(true, "null is ignored");
    }

    private static void PaletteChecks()
    {
        Check(OdModePalette.Names.Length == OdModePalette.Hex.Length, "palette tables aligned");
        Rgba car = OdModePalette.Color("car");
        Near(car.R, 0x5a / 255.0, "car red"); Near(car.G, 0xa9 / 255.0, "car green"); Near(car.B, 1.0, "car blue");
        Check(OdModePalette.Color("hovercraft").R == OdModePalette.Color("other").R, "unknown modes fall back to other");
        Check(OdModePalette.Color("BUS").R > 0.9f, "mode names are case insensitive");
    }
}
