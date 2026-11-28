using System;
using Colossal.Mathematics;
using CS2Od.Ui;
using Game;
using Game.Rendering;
using Game.Simulation;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;

namespace CS2Od.World
{
    /// <summary>
    /// Draws the OD panel's current view as desire lines in the 3D world (docs/OD_WORLD.md). A rendering-phase system (SystemUpdatePhase.Rendering, before the game's OverlayRenderSystem):
    /// every frame, while the owner has the arcs switched on, it asks OdWorldController for the geometry (the OD reads and the terrain sampling are cached there), then writes the
    /// curves into OverlayRenderSystem's buffer on the main thread (GetBuffer, complete the writers' handle, DrawCurve / DrawLine / DrawCircle). The overlay buffer is cleared by the
    /// game every frame, so it is written every frame. Read-only towards the game state. Every frame body is in try / catch with OdFailureGuard: after 5 failures in a row (or 20
    /// overall) the feature switches itself off and says why in the World tab. With the switch off the system does nothing at all.
    /// </summary>
    public sealed partial class OdWorldArcSystem : GameSystemBase
    {
        private OverlayRenderSystem _overlay;
        private TerrainSystem _terrain;
        private CameraUpdateSystem _cameraSystem;
        private TerrainHeightData _terrainData;
        private Func<float, float, float> _heightFunc;
        private Camera _cachedCamera;

        // The curves are RECORDED when the scene, the settings or the camera change and REPLAYED every frame by a Burst job (the game empties the overlay buffer every frame):
        // the first live check (2026-11-28) measured 89 % of the baseline simulation speed with 136 arcs emitted from the main thread every frame, against 98 % for the road flow overlay.
        private const int RecCapacity = 4096;
        private NativeArray<ArcRec> _recs;
        private int _count;
        private JobHandle _last;
        private OdArcSet _builtSet;
        private string _builtSig;
        private OdWorldView _builtView;
        private bool _hasBuilt;
        private readonly RecSink _sink = new RecSink();

        private struct ArcRec
        {
            public byte Kind;          // 0 curve, 1 projected curve, 2 line, 3 ring
            public Bezier4x3 Bz;
            public float3 A, B;        // line ends (kind 2), ring centre in A (kind 3)
            public float4 C0, C1;      // colour (outline for a ring) and fill colour of a ring
            public float Width;        // curve / line width, ring outline width
            public float Diameter;
            public float2 Round;
            public byte Projected;
        }

        [BurstCompile]
        private struct DrawJob : IJob
        {
            public OverlayRenderSystem.Buffer Buffer;
            [ReadOnly] public NativeArray<ArcRec> Recs;
            public int Count;

            public void Execute()
            {
                for (int i = 0; i < Count; i++)
                {
                    ArcRec r = Recs[i];
                    var c0 = new Color(r.C0.x, r.C0.y, r.C0.z, r.C0.w);
                    switch (r.Kind)
                    {
                        case 0:
                            Buffer.DrawCurve(c0, r.Bz, r.Width, r.Round);
                            break;
                        case 1:
                            Buffer.DrawCurve(c0, c0, 0f, OverlayRenderSystem.StyleFlags.Projected, r.Bz, r.Width, r.Round);
                            break;
                        case 2:
                            Buffer.DrawLine(c0, new Line3.Segment(r.A, r.B), r.Width);
                            break;
                        default:
                            var c1 = new Color(r.C1.x, r.C1.y, r.C1.z, r.C1.w);
                            Buffer.DrawCircle(c0, c1, r.Width, r.Projected != 0 ? OverlayRenderSystem.StyleFlags.Projected : (OverlayRenderSystem.StyleFlags)0, new float2(0f, 1f), r.A, r.Diameter);
                            break;
                    }
                }
            }
        }

        /// <summary>IOdOverlaySink that records into the persistent array (managed side, only when something changed).</summary>
        private sealed class RecSink : IOdOverlaySink
        {
            public NativeArray<ArcRec> Recs;
            public int Count;

            private static float3 F(V3 v) => new float3(v.X, v.Y, v.Z);
            private static float4 C(Rgba c) => new float4(c.R, c.G, c.B, c.A);

            public void Curve(Bez curve, Rgba color, float width, float roundStart, float roundEnd, bool projected)
            {
                if (Count >= Recs.Length) return;
                Recs[Count++] = new ArcRec { Kind = (byte)(projected ? 1 : 0), Bz = new Bezier4x3(F(curve.A), F(curve.B), F(curve.C), F(curve.D)), C0 = C(color), Width = width, Round = new float2(roundStart, roundEnd) };
            }

            public void Line(V3 a, V3 b, Rgba color, float width)
            {
                if (Count >= Recs.Length) return;
                Recs[Count++] = new ArcRec { Kind = 2, A = F(a), B = F(b), C0 = C(color), Width = width };
            }

            public void Ring(V3 pos, float diameter, Rgba outline, Rgba fill, float outlineWidth, bool projected)
            {
                if (Count >= Recs.Length) return;
                Recs[Count++] = new ArcRec { Kind = 3, A = F(pos), C0 = C(outline), C1 = C(fill), Width = outlineWidth, Diameter = diameter, Projected = (byte)(projected ? 1 : 0) };
            }
        }

        protected override void OnDestroy()
        {
            _last.Complete();
            if (_recs.IsCreated)
                _recs.Dispose();
            base.OnDestroy();
        }

        private static string Signature(OdWorldSettings s) =>
            s.Mode + "|" + s.WidthPct + "|" + s.OpacityPct + "|" + s.Markers + "|" + s.Drape + "|" + s.Projected + "|" + s.MaxCurves + "|" + s.RingMinM + "|" + s.RingMaxM;

        private static bool CameraMoved(OdWorldView a, OdWorldView b)
        {
            if (a.HasCamera != b.HasCamera) return true;
            return Math.Abs(a.CamX - b.CamX) > 0.25f || Math.Abs(a.CamY - b.CamY) > 0.25f || Math.Abs(a.CamZ - b.CamZ) > 0.25f
                || Math.Abs(a.FwdX - b.FwdX) > 0.0005f || Math.Abs(a.FwdY - b.FwdY) > 0.0005f || Math.Abs(a.FwdZ - b.FwdZ) > 0.0005f;
        }

        protected override void OnCreate()
        {
            base.OnCreate();
            try
            {
                _overlay = World.GetOrCreateSystemManaged<OverlayRenderSystem>();
                _terrain = World.GetOrCreateSystemManaged<TerrainSystem>();
                _cameraSystem = World.GetExistingSystemManaged<CameraUpdateSystem>();
                _heightFunc = (x, z) => Game.Simulation.TerrainUtils.SampleHeight(ref _terrainData, new float3(x, 0f, z));
                Mod.log.Info("CS2Od world arcs: rendering system created (off until switched on in the OD panel, World tab)");
            }
            catch (Exception ex)
            {
                Mod.log.Warn("CS2Od world arcs: could not get the overlay / terrain systems, the arcs stay off: " + ex.Message);
                OdWorldHolder.Controller.Disable("could not start: " + ex.Message);
            }
        }

        protected override void OnUpdate()
        {
            OdWorldController ctl = OdWorldHolder.Controller;
            if (!ctl.Settings.Enabled || _overlay == null)
                return;
            Game.SceneFlow.GameManager gm = Game.SceneFlow.GameManager.instance;
            if (gm == null || gm.isGameLoading || gm.gameMode != GameMode.Game)
                return;
            try
            {
                IOdUiData data = OdWorldDataSource.Current();
                _terrainData = _terrain.GetHeightData(false);
                Func<float, float, float> height = _terrainData.isCreated ? _heightFunc : null;
                OdArcSet set = ctl.Tick(UnityEngine.Time.realtimeSinceStartupAsDouble, data, false, height);
                if (set != null && set.Arcs.Count > 0)
                {
                    if (!_recs.IsCreated)
                        _recs = new NativeArray<ArcRec>(RecCapacity, Allocator.Persistent);
                    OdWorldView view = CameraView();
                    string sig = Signature(ctl.Settings);
                    if (!_hasBuilt || !ReferenceEquals(set, _builtSet) || sig != _builtSig || CameraMoved(view, _builtView))
                    {
                        _last.Complete();                      // the previous job still reads the array
                        _sink.Recs = _recs;
                        _sink.Count = 0;
                        OdWorldGeometry.Emit(set, ctl.Settings, view, _sink);
                        _count = _sink.Count;
                        _builtSet = set;
                        _builtSig = sig;
                        _builtView = view;
                        _hasBuilt = true;
                    }
                    if (_count > 0)
                    {
                        OverlayRenderSystem.Buffer buffer = _overlay.GetBuffer(out JobHandle dependencies);
                        var job = new DrawJob { Buffer = buffer, Recs = _recs, Count = _count };
                        _last = job.Schedule(dependencies);
                        _overlay.AddBufferWriter(_last);
                    }
                }
                else
                {
                    _count = 0;
                    _hasBuilt = false;
                }
                ctl.Guard.Success();
            }
            catch (Exception ex)
            {
                if (ctl.Guard.Failure(ex.GetType().Name + ": " + ex.Message))
                {
                    Mod.log.Warn("CS2Od world arcs: switched off after repeated failures (last: " + ex + ")");
                    ctl.Disable("switched off after repeated errors: " + ex.Message);
                }
            }
        }

        private OdWorldView CameraView()
        {
            var v = new OdWorldView();
            Camera cam = _cameraSystem != null ? _cameraSystem.activeCamera : null;
            if (cam == null)
            {
                if (_cachedCamera == null)
                    _cachedCamera = Camera.main;
                cam = _cachedCamera;
            }
            if (cam != null)
            {
                Transform t = cam.transform;
                Vector3 p = t.position, f = t.forward;
                v.HasCamera = true;
                v.CamX = p.x;
                v.CamY = p.y;
                v.CamZ = p.z;
                v.FwdX = f.x;
                v.FwdY = f.y;
                v.FwdZ = f.z;
            }
            return v;
        }
    }

    /// <summary>Which OD data the arcs read: the real module only (the demo city's coordinates are not the player's map).</summary>
    public static class OdWorldDataSource
    {
        private static IOdUiData _real;

        public static IOdUiData Current()
        {
            if (!OdUiDataReal.Available || OdUiSystem.DemoForced)
                return null;
            return _real ?? (_real = new OdUiDataReal());
        }
    }
}
