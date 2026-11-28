using System;
using System.Collections.Generic;
using System.Diagnostics;
using Colossal.Mathematics;
using CS2Od;
using Unity.Entities;
using Unity.Mathematics;

namespace CS2Od.Flow
{
    /// <summary>
    /// The game side of the road-flow overlay: an IOdPathObserver the OD recorder calls from its decode loop. For each offered trip that matches the active filter and has
    /// not been counted in the window, it walks the trip's PathElement buffer (at most MaxPathElements elements), resolves each lane to its road piece and adds the piece
    /// to the tracker once per trip. Read-only (ComponentLookup / BufferLookup reads only).
    ///
    /// Lane to road piece (VERIFIED in the decompiled game, see docs/OD_FLOW.md): PathElement.m_Target is a lane entity; its Owner is the road Edge (an edge lane, with an EdgeLane
    /// component whose m_EdgeDelta runs y &gt;= x for lanes along the edge and is swapped for lanes against it: LaneSystem.Invert) or a Node (an intersection's own lane). The
    /// direction of travel along the lane is PathElement.m_TargetDelta (y &gt;= x forward). The lane kind comes from CarLane / PedestrianLane / TrackLane; parking and connection
    /// lanes are not roads and are skipped. Results per lane are cached for the cycle.
    /// </summary>
    public sealed class OdFlowCollector : IOdPathObserver
    {
        private struct LaneInfo
        {
            public bool Valid;
            public byte Kind;           // OdFlowKey.Kind*
            public bool OnEdge;         // true: an edge lane (key = the edge), false: a node lane (key = the lane)
            public sbyte EdgeSign;      // +1 the lane runs along the edge, -1 against it
            public float Lateral;       // metres to the right of the edge's start-to-end direction at the lane's middle
            public int Index, Version;  // the entity the key names (the edge, or the lane for a node lane)
        }

        public readonly OdFlowTracker Tracker = new OdFlowTracker();

        private OdFlowSettings _s = new OdFlowSettings();
        private OdFlowTripFilter _filter;
        private int _slice = -1;
        private bool _wantTrips;
        private double _intervalFrames = 1.0;

        private ComponentLookup<Game.Common.Owner> _lkOwner;
        private ComponentLookup<Game.Net.Edge> _lkEdge;
        private ComponentLookup<Game.Net.Node> _lkNode;
        private ComponentLookup<Game.Net.EdgeLane> _lkEdgeLane;
        private ComponentLookup<Game.Net.Curve> _lkCurve;
        private ComponentLookup<Game.Net.CarLane> _lkCar;
        private ComponentLookup<Game.Net.PedestrianLane> _lkPed;
        private ComponentLookup<Game.Net.TrackLane> _lkTrack;
        private ComponentLookup<Game.Routes.Segment> _lkSegment;
        private BufferLookup<Game.Pathfind.PathElement> _lkPath;
        private bool _haveLookups;

        private readonly Dictionary<Entity, LaneInfo> _lanes = new Dictionary<Entity, LaneInfo>(4096);

        // ---- statistics (cycle and lifetime) ----
        public int CycleOffered, CycleMatched, CycleElements, CycleTruncated, CycleUnresolved;
        public long Cycles, CyclesAborted;
        public double CycleHookMs, LastCycleHookMs, WorstCycleHookMs;
        public int LastCycleOffered, LastCycleMatched, LastCycleElements, LastCycleTruncated;
        public string LastError;
        private long _hookTicks;

        public OdFlowSettings Settings => _s;
        public OdFlowTripFilter Filter => _filter;
        public bool Armed => _wantTrips;

        /// <summary>New settings (already validated). Window / decay / caps go to the tracker.</summary>
        public void Configure(OdFlowSettings s)
        {
            _s = s;
            Tracker.Configure(s.Window, s.Decay, s.MaxEdges);
        }

        /// <summary>A new filter: the window restarts (what was counted for another filter says nothing about this one).</summary>
        public void SetFilter(OdFlowTripFilter f)
        {
            _filter = f;
            Tracker.Reset();
            _lanes.Clear();
        }

        public void ClearWindow()
        {
            Tracker.Reset();
        }

        // ------------------------------------------------------------------------------------------------------------ IOdPathObserver

        public void Tick(SystemBase system)
        {
            _lkOwner = system.GetComponentLookup<Game.Common.Owner>(true);
            _lkEdge = system.GetComponentLookup<Game.Net.Edge>(true);
            _lkNode = system.GetComponentLookup<Game.Net.Node>(true);
            _lkEdgeLane = system.GetComponentLookup<Game.Net.EdgeLane>(true);
            _lkCurve = system.GetComponentLookup<Game.Net.Curve>(true);
            _lkCar = system.GetComponentLookup<Game.Net.CarLane>(true);
            _lkPed = system.GetComponentLookup<Game.Net.PedestrianLane>(true);
            _lkTrack = system.GetComponentLookup<Game.Net.TrackLane>(true);
            _lkSegment = system.GetComponentLookup<Game.Routes.Segment>(true);
            _lkPath = system.GetBufferLookup<Game.Pathfind.PathElement>(true);
            _haveLookups = true;
        }

        public void CycleBegin(int slice, int day, double intervalFrames)
        {
            _slice = slice;
            _intervalFrames = Math.Max(1.0, intervalFrames);
            _lanes.Clear();
            CycleOffered = CycleMatched = CycleElements = CycleTruncated = CycleUnresolved = 0;
            _hookTicks = 0;
            _wantTrips = _filter != null && Tracker.BeginCycle(slice, _filter.SliceOk(slice));
        }

        public void Offer(in OdTrip trip, int cls, Entity mover, DynamicBuffer<Game.Pathfind.PathElement> path)
        {
            if (!_wantTrips || !_haveLookups)
                return;
            long t0 = Stopwatch.GetTimestamp();
            CycleOffered++;
            try
            {
                if (path.Length == 0 || !_filter.Match(in trip, _slice))
                    return;
                double w = Weight(in trip);
                if (w <= 0 || !Tracker.BeginTrip(trip.Id))
                    return;
                CycleMatched++;
                Walk(cls, path, w);
            }
            finally
            {
                _hookTicks += Stopwatch.GetTimestamp() - t0;
            }
        }

        public void CycleEnd(bool completed)
        {
            if (_wantTrips || Tracker.Open)
            {
                if (completed)
                {
                    Tracker.EndCycle(true);              // the merge is done by the render system, a slice per frame (OdFlowRenderSystem)
                    Cycles++;
                }
                else
                {
                    Tracker.AbortCycle();                // drops the open accumulator without ageing the window
                    CyclesAborted++;
                }
            }
            _wantTrips = false;
            CycleHookMs = _hookTicks * 1000.0 / Stopwatch.Frequency;
            if (completed && Tracker.Version > 0)
            {
                LastCycleHookMs = CycleHookMs;
                if (CycleHookMs > WorstCycleHookMs)
                    WorstCycleHookMs = CycleHookMs;
                LastCycleOffered = CycleOffered;
                LastCycleMatched = CycleMatched;
                LastCycleElements = CycleElements;
                LastCycleTruncated = CycleTruncated;
            }
            _lanes.Clear();
        }

        public void Reset()
        {
            Tracker.Reset();
            _lanes.Clear();
            _wantTrips = false;
            _haveLookups = false;
        }

        // ------------------------------------------------------------------------------------------------------------ the walk

        private double Weight(in OdTrip t)
        {
            switch (_filter.Measure)
            {
                case "pax":
                    return t.Pax;
                case "est":
                    if (t.DurationFrames > 0)
                    {
                        double p = Math.Max(t.DurationFrames, OdRecorderCore.MinDurationFrames) / _intervalFrames;
                        if (p < 1.0)
                            return Math.Min(OdRecorderCore.MaxWeight, 1.0 / p);
                    }
                    return 1.0;
                default:
                    return 1.0;
            }
        }

        // classes that drive on car lanes; pedestrians walk; trams / trains / subways ride track lanes; a bicycle uses either kind
        private static int ClassGroup(int cls)
        {
            switch (cls)
            {
                case 0: return 2;                       // pedestrian
                case 5: case 6: case 7: return 3;       // tram, train, subway
                case 8: case 9: case 10: return 0;      // ferry, ship, aircraft: no road
                case 11: return 4;                      // bicycle
                default: return 1;                      // car, taxi, truck, bus, service, other
            }
        }

        private static bool KindOk(int group, int kind, bool viaSegment)
        {
            if (viaSegment)
                return kind == OdFlowKey.KindCar || kind == OdFlowKey.KindTrack;      // the road / track a rider's line runs on
            switch (group)
            {
                case 1: return kind == OdFlowKey.KindCar;
                case 2: return kind == OdFlowKey.KindPed;
                case 3: return kind == OdFlowKey.KindTrack;
                case 4: return kind == OdFlowKey.KindCar || kind == OdFlowKey.KindPed;
                default: return false;
            }
        }

        private void Walk(int cls, DynamicBuffer<Game.Pathfind.PathElement> path, double w)
        {
            int group = ClassGroup(cls);
            if (group == 0)
                return;
            int cap = _s.MaxPathElements;
            int used = 0;
            int n = path.Length;
            for (int i = 0; i < n; i++)
            {
                if (used >= cap)
                {
                    CycleTruncated++;
                    break;
                }
                Game.Pathfind.PathElement pe = path[i];
                if ((pe.m_Flags & Game.Pathfind.PathElementFlags.Action) != 0)
                    continue;
                Entity target = pe.m_Target;
                if (target == Entity.Null)
                    continue;
                if (_s.Riders && cls == 0 && _lkSegment.HasComponent(target))
                {
                    // a transit leg of a rider's path: the lanes the line's segment runs on
                    if (_lkPath.TryGetBuffer(target, out DynamicBuffer<Game.Pathfind.PathElement> seg))
                    {
                        int m = seg.Length;
                        for (int j = 0; j < m && used < cap; j++, used++)
                        {
                            Game.Pathfind.PathElement se = seg[j];
                            if (se.m_Target != Entity.Null)
                                AddLane(se.m_Target, se.m_TargetDelta, group, true, w);
                        }
                    }
                    continue;
                }
                used++;
                AddLane(target, pe.m_TargetDelta, group, false, w);
            }
            CycleElements += used;
        }

        private void AddLane(Entity lane, float2 delta, int group, bool viaSegment, double w)
        {
            if (!_lanes.TryGetValue(lane, out LaneInfo info))
            {
                info = Resolve(lane);
                _lanes[lane] = info;
            }
            if (!info.Valid)
            {
                CycleUnresolved++;
                return;
            }
            if (!KindOk(group, info.Kind, viaSegment))
                return;
            long key;
            if (info.OnEdge)
            {
                bool forward = delta.y >= delta.x;
                bool against = (info.EdgeSign > 0) != forward;
                key = OdFlowKey.Pack(info.Index, info.Version, info.Kind, against, false);
            }
            else
            {
                key = OdFlowKey.Pack(info.Index, info.Version, info.Kind, false, true);
            }
            Tracker.Add(key, w, info.Lateral);
        }

        private LaneInfo Resolve(Entity lane)
        {
            var info = new LaneInfo();
            if (!_lkOwner.TryGetComponent(lane, out Game.Common.Owner ow) || ow.m_Owner == Entity.Null)
                return info;
            int kind = _lkCar.HasComponent(lane) ? OdFlowKey.KindCar : _lkPed.HasComponent(lane) ? OdFlowKey.KindPed : _lkTrack.HasComponent(lane) ? OdFlowKey.KindTrack : 0;
            if (kind == 0)
                return info;
            Entity owner = ow.m_Owner;
            if (_lkEdge.HasComponent(owner))
            {
                info.Kind = (byte)kind;
                info.OnEdge = true;
                info.EdgeSign = 1;
                info.Index = owner.Index;
                info.Version = owner.Version;
                if (_lkEdgeLane.TryGetComponent(lane, out Game.Net.EdgeLane el))
                {
                    info.EdgeSign = el.m_EdgeDelta.y >= el.m_EdgeDelta.x ? (sbyte)1 : (sbyte)-1;
                    if (_lkCurve.TryGetComponent(lane, out Game.Net.Curve lc) && _lkCurve.TryGetComponent(owner, out Game.Net.Curve ec))
                        info.Lateral = LateralOf(lc.m_Bezier, ec.m_Bezier, 0.5f * (el.m_EdgeDelta.x + el.m_EdgeDelta.y));
                }
                info.Valid = true;
                return info;
            }
            if (_s.Junctions && _lkNode.HasComponent(owner))
            {
                info.Kind = (byte)kind;
                info.OnEdge = false;
                info.Index = lane.Index;
                info.Version = lane.Version;
                info.Valid = true;
            }
            return info;
        }

        /// <summary>Sideways distance (metres, positive to the right of the edge's start-to-end direction) of the lane's middle from the edge's centre line at the lane's mid edge position.</summary>
        public static float LateralOf(Bezier4x3 lane, Bezier4x3 edge, float edgeT)
        {
            edgeT = math.clamp(edgeT, 0f, 1f);
            float3 ep = MathUtils.Position(edge, edgeT);
            float3 tan = MathUtils.Tangent(edge, edgeT);
            float2 t2 = new float2(tan.x, tan.z);
            float len = math.length(t2);
            if (len < 1e-4f)
                return 0f;
            t2 /= len;
            float2 right = new float2(t2.y, -t2.x);        // cross(up, tangent) on the ground plane: to the right of the direction of travel (BetterTransitView does the same)
            float3 lp = MathUtils.Position(lane, 0.5f);
            return math.dot(new float2(lp.x - ep.x, lp.z - ep.z), right);
        }
    }
}
