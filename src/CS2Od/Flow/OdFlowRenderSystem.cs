using System;
using System.Diagnostics;
using Colossal.Mathematics;
using Game.Rendering;
using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;

namespace CS2Od.Flow
{
    /// <summary>
    /// Draws the tracked road flow as coloured ribbons on the roads, through the game's OverlayRenderSystem (the technique of the installed BetterTransitView:
    /// OverlayRenderSystem.GetBuffer(out JobHandle) -> a Burst job that calls Buffer.DrawCurve for each curve -> AddBufferWriter(handle)). The game's overlay buffer is emptied every
    /// frame (OverlayRenderSystem.OnUpdate copies and clears it), so this system re-submits its curves every frame; it therefore keeps them in one persistent NativeArray, rebuilt only
    /// when the tracker's view, the settings or the camera zoom step change (or every 150 frames, to follow edited roads), and per frame it only schedules one job.
    /// Runs in SystemUpdatePhase.Rendering, before OverlayRenderSystem. Never allocates per frame; a fault counter switches drawing off after 5 faults.
    /// </summary>
    public sealed partial class OdFlowRenderSystem : SystemBase
    {
        private struct FlowSeg
        {
            public Bezier4x3 Curve;
            public float Width;
            public float4 Color;
        }

        [BurstCompile]
        private struct DrawJob : IJob
        {
            public OverlayRenderSystem.Buffer Buffer;
            [ReadOnly] public NativeArray<FlowSeg> Segs;
            public int Count;
            public bool Projected;

            public void Execute()
            {
                var round = new float2(0f, 1f);
                for (int i = 0; i < Count; i++)
                {
                    FlowSeg s = Segs[i];
                    var c = new UnityEngine.Color(s.Color.x, s.Color.y, s.Color.z, s.Color.w);
                    if (Projected)
                        Buffer.DrawCurve(c, c, 0f, OverlayRenderSystem.StyleFlags.Projected, s.Curve, s.Width, round);
                    else
                        Buffer.DrawCurve(c, s.Curve, s.Width, round);
                }
            }
        }

        private const int Capacity = OdFlowSettings.MaxCurvesCap;
        private const int RebuildEveryFrames = 150;
        private const int FaultLimit = 5;
        private const int RebuildOpsPerFrame = 6000;

        private OverlayRenderSystem _overlay;
        private CameraUpdateSystem _camera;
        private NativeArray<FlowSeg> _segs;
        private int _count;
        private JobHandle _last;
        private int _builtVersion = -1, _builtConfig = -1, _builtZoom = -1, _builtFrame = -1000000;
        private int _faults;

        protected override void OnCreate()
        {
            base.OnCreate();
            _overlay = World.GetOrCreateSystemManaged<OverlayRenderSystem>();
            _camera = World.GetExistingSystemManaged<CameraUpdateSystem>();
            _segs = new NativeArray<FlowSeg>(Capacity, Allocator.Persistent);
            Enabled = true;
        }

        protected override void OnDestroy()
        {
            _last.Complete();
            if (_segs.IsCreated)
                _segs.Dispose();
            base.OnDestroy();
        }

        protected override void OnUpdate()
        {
            OdFlowSettings s = OdFlowHost.Settings;
            if (!s.Enabled || OdFlowHost.RenderDisabledReason != null)
            {
                if (_count != 0)
                {
                    _last.Complete();
                    _last = default;
                    _count = 0;
                    OdFlowHost.Drawn = 0;
                    _builtVersion = -1;
                }
                return;
            }
            try
            {
                Draw(s);
            }
            catch (Exception ex)
            {
                _faults++;
                OdFlowHost.RenderFaults = _faults;
                OdFlowHost.LastError = "render: " + ex.GetType().Name + ": " + ex.Message;
                if (_faults <= 2)
                    Mod.log.Error(ex, "CS2Od road flow: drawing failed");
                _count = 0;
                if (_faults >= FaultLimit)
                {
                    OdFlowHost.RenderDisabledReason = "switched off after " + _faults + " faults: " + ex.GetType().Name + ": " + ex.Message;
                    OdFlowHost.Sync();
                    Mod.log.Error("CS2Od road flow " + OdFlowHost.RenderDisabledReason);
                }
            }
        }

        private float ZoomLevel() => _camera != null ? _camera.zoom : 1600f;

        // ribbons get thicker as the camera moves away so they stay visible; 8 steps keep the rebuilds rare
        private static int ZoomStep(float zoom) => (int)(math.saturate((zoom - 1600f) / 8400f) * 8f);

        private void Draw(OdFlowSettings s)
        {
            _last.Complete();
            _last = default;
            OdFlowTracker tr = OdFlowHost.Collector.Tracker;
            // the window merge queued by the end of a recorder cycle, a slice (about 0.6 ms) per frame; the previous view stays up until the new one is swapped in
            if (tr.RebuildPending)
            {
                long m0 = Stopwatch.GetTimestamp();
                tr.Step(RebuildOpsPerFrame);
                double ms = (Stopwatch.GetTimestamp() - m0) * 1000.0 / Stopwatch.Frequency;
                if (ms > OdFlowHost.WorstMergeStepMs)
                    OdFlowHost.WorstMergeStepMs = ms;
            }
            int frame = UnityEngine.Time.frameCount;
            int zoomStep = ZoomStep(ZoomLevel());
            if (tr.Version != _builtVersion || OdFlowHost.ConfigVersion != _builtConfig || zoomStep != _builtZoom || frame - _builtFrame > RebuildEveryFrames)
            {
                long t0 = Stopwatch.GetTimestamp();
                Build(s, tr, zoomStep);
                _builtVersion = tr.Version;
                _builtConfig = OdFlowHost.ConfigVersion;
                _builtZoom = zoomStep;
                _builtFrame = frame;
                OdFlowHost.RenderBuildMs = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
                if (OdFlowHost.RenderBuildMs > OdFlowHost.WorstRenderBuildMs)
                    OdFlowHost.WorstRenderBuildMs = OdFlowHost.RenderBuildMs;
                OdFlowHost.Drawn = _count;
            }
            if (_count == 0)
                return;
            OverlayRenderSystem.Buffer buffer = _overlay.GetBuffer(out JobHandle dependencies);
            var job = new DrawJob { Buffer = buffer, Segs = _segs, Count = _count, Projected = s.Projected };
            _last = job.Schedule(dependencies);
            _overlay.AddBufferWriter(_last);
        }

        // the segments, weakest first so that the strongest are drawn last (on top)
        private void Build(OdFlowSettings s, OdFlowTracker tr, int zoomStep)
        {
            ComponentLookup<Game.Net.Curve> curves = GetComponentLookup<Game.Net.Curve>(true);
            EntityManager em = EntityManager;
            double max = OdFlowLegend.ScaleMax(tr, s);
            float zoomScale = 1f + 5f * (zoomStep / 8f);
            float lift = (float)s.YLift;
            int limit = math.min(tr.Count, s.MaxCurves);
            int k = 0;
            for (int r = 0; r < tr.Count && k < limit; r++)
            {
                double v = tr.ValueAt(r);
                if (v < s.MinValue || v <= 0)
                    continue;
                OdFlowKey.Unpack(tr.KeyAt(r), out int index, out int version, out int kind, out bool against, out bool laneKey);
                var e = new Entity { Index = index, Version = version };
                if (!em.Exists(e) || !curves.TryGetComponent(e, out Game.Net.Curve c))
                    continue;
                Bezier4x3 b = c.m_Bezier;
                float lateral = laneKey ? 0f : tr.LateralAt(r);
                if (lateral != 0f)
                    b = Offset(b, lateral);
                b.a.y += lift;
                b.b.y += lift;
                b.c.y += lift;
                b.d.y += lift;
                double t = OdFlowRamp.Normalize(v, max, s.ScaleMode);
                OdFlowRamp.Colour(t, out float cr, out float cg, out float cb);
                _segs[k++] = new FlowSeg
                {
                    Curve = b,
                    Width = OdFlowRamp.Width(t, s.WidthM) * zoomScale,
                    Color = new float4(cr, cg, cb, OdFlowRamp.Alpha(t, s.Opacity)),
                };
            }
            // reverse: ranks ran strongest first
            for (int i = 0, j = k - 1; i < j; i++, j--)
            {
                FlowSeg tmp = _segs[i];
                _segs[i] = _segs[j];
                _segs[j] = tmp;
            }
            _count = k;
        }

        /// <summary>The curve moved sideways by `lateral` metres to the right of its direction (BetterTransitView's shared-lane offset: right = cross(up, tangent), end handles use the end tangents).</summary>
        public static Bezier4x3 Offset(Bezier4x3 b, float lateral)
        {
            float3 up = new float3(0f, 1f, 0f);
            float3 t0 = MathUtils.Tangent(b, 0f);
            float3 t1 = MathUtils.Tangent(b, 1f);
            float3 r0 = math.normalizesafe(math.cross(up, new float3(t0.x, 0f, t0.z)), default(float3));
            float3 r1 = math.normalizesafe(math.cross(up, new float3(t1.x, 0f, t1.z)), default(float3));
            float3 rm = math.normalizesafe(r0 + r1, default(float3));
            b.a += r0 * lateral;
            b.b += rm * lateral;
            b.c += rm * lateral;
            b.d += r1 * lateral;
            return b;
        }
    }
}
