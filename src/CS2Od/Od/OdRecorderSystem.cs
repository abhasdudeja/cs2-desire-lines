using System;
using System.Collections.Generic;
using System.Diagnostics;
using Colossal.Logging;
using Game;
using Game.SceneFlow;
using Game.Simulation;
using Unity.Collections;
using Unity.Entities;

namespace CS2Od
{
    /// <summary>
    /// The game side of the OD recorder: a system that, while enabled, enumerates ALL movers of the wanted classes every interval_game_minutes of game time and
    /// hands them, decoded, to OdRecorderCore. One cycle visits the 16 UpdateFrame groups of the movers one after the other: a group's entities are listed once
    /// (the list is a plain array copy), then decoded a few at a time under a wall-clock budget per tick (default 2.5 ms, at most 3 ms), so no tick is ever
    /// spent on more than a slice of one group. Strictly read-only: no component write, no command buffer. Decoding is in OdRecorderSystem.Decode.cs.
    /// Registration (the host's job): one UpdateAt call; and OdHost.DataRoot before the first update. See docs/OD_STORE.md.
    /// </summary>
    public sealed partial class OdRecorderSystem : SystemBase
    {
        private static readonly ILog Log = LogManager.GetLogger("CS2Od").SetShowsErrorsInUI(false);

        private const int Groups = 16;
        private const int FaultLimit = 8;

        private OdService _svc;
        private OdRecorderCore _core;
        private EntityQuery _moverQuery, _districtQuery, _timeDataQuery;
        private TimeSystem _time;

        private bool _sawLoading;
        private long _lastFrame = -1;
        private int _faults;
        private readonly Stopwatch _tick = new Stopwatch();

        // the cycle in progress
        private int _group;                     // next UpdateFrame group to list
        private Entity[] _ents = new Entity[0]; // the entities of the group being decoded
        private int _entCount, _entPos;
        private double _cycleMs, _cycleMaxTick;
        private int _cycleTicks, _cycleGroups;
        private int _cycleNo;                   // cycles since the day started (identity of per-cycle classes)
        private int _cycleDayNo = -1;
        private OdZoneMap _zones;

        // the identity of the loaded city (docs/OD_STORE.md section 3): read again every IdentityEveryTicks ticks (a rename) and right after a load
        private const int IdentityEveryTicks = 64;
        private const int FallbackAfterTicks = 120;
        private int _identityTicks, _noSessionTicks;
        private string _lastNoticeLogged;

        protected override void OnCreate()
        {
            base.OnCreate();
            try
            {
                _svc = OdService.Create(OdHost.DataRoot);
                _core = _svc.Core;
                OdService.Instance = _svc;
            }
            catch (Exception ex)
            {
                Log.Error(ex, "OD recorder: starting the store failed; the OD reads will answer unavailable");
                return;
            }
            _moverQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new ComponentType[]
                {
                    ComponentType.ReadOnly<Game.Pathfind.PathOwner>(),
                    ComponentType.ReadOnly<Game.Pathfind.PathElement>(),
                    ComponentType.ReadOnly<Game.Objects.Transform>(),
                    ComponentType.ReadOnly<UpdateFrame>(),
                },
                Any = new ComponentType[]
                {
                    ComponentType.ReadOnly<Game.Vehicles.Car>(),
                    ComponentType.ReadOnly<Game.Vehicles.Train>(),
                    ComponentType.ReadOnly<Game.Vehicles.Watercraft>(),
                    ComponentType.ReadOnly<Game.Vehicles.Aircraft>(),
                    ComponentType.ReadOnly<Game.Creatures.Human>(),
                },
                None = new ComponentType[]
                {
                    ComponentType.ReadOnly<Game.Vehicles.ParkedCar>(),
                    ComponentType.ReadOnly<Game.Vehicles.ParkedTrain>(),
                    ComponentType.ReadOnly<Game.Common.Deleted>(),
                    ComponentType.ReadOnly<Game.Tools.Temp>(),
                    ComponentType.ReadOnly<Game.Objects.TripSource>(),
                    ComponentType.ReadOnly<Game.Creatures.GroupMember>(),
                },
            });
            _districtQuery = GetEntityQuery(
                ComponentType.ReadOnly<Game.Areas.Area>(),
                ComponentType.ReadOnly<Game.Areas.District>(),
                ComponentType.Exclude<Game.Tools.Temp>(),
                ComponentType.Exclude<Game.Common.Deleted>());
            _timeDataQuery = GetEntityQuery(ComponentType.ReadOnly<Game.Common.TimeData>());
            _time = World.GetExistingSystemManaged<TimeSystem>();
            Log.Info("OD recorder system created; data root " + (OdHost.DataRoot ?? "(none: memory only)") + "; recorder " + (_core.Settings.Enabled ? "ENABLED" : "off"));
        }

        protected override void OnDestroy()
        {
            try
            {
                if (_core != null)
                    _core.Flush(true);
            }
            catch (Exception ex)
            {
                Log.Error(ex, "OD recorder: the final flush failed");
            }
            if (OdService.Instance == _svc)
                OdService.Instance = null;
            base.OnDestroy();
        }

        protected override void OnUpdate()
        {
            if (_svc == null)
                return;
            try
            {
                Tick();
            }
            catch (Exception ex)
            {
                _faults++;
                _core.LastError = ex.GetType().Name + ": " + ex.Message;
                if (_faults <= 5)
                    Log.Error(ex, "OD recorder tick failed");
                AbortCycle();
                if (_faults >= FaultLimit)
                {
                    // switch the recorder off (and remember it): od_recorder_set enabled=1 starts it again
                    _core.Settings.Enabled = false;
                    _core.SaveSettings();
                    _core.IdleReason = "switched off after " + _faults + " faults: " + _core.LastError;
                    _faults = 0;
                    Log.Error("OD recorder switched off after repeated faults: " + _core.LastError);
                }
            }
        }

        /// <summary>
        /// The loaded city: the game's session id of the playthrough (Telemetry.GetCurrentSession, which the game opens at every load from the guid stored in the save's SaveInfo.sessionGuid,
        /// and makes new for a new game), with the city name and map name for display. Only when no session id shows up for FallbackAfterTicks ticks does a key from name + map take over.
        /// Null = no identity yet.
        /// </summary>
        private OdCityIdentity ReadIdentity()
        {
            string name = null, map = null, version = null;
            try { name = World.GetExistingSystemManaged<Game.City.CityConfigurationSystem>()?.cityName; } catch (Exception) { }
            try { map = World.GetExistingSystemManaged<Game.UI.MapMetadataSystem>()?.mapName; } catch (Exception) { }
            try { version = Game.Version.current.fullVersion; } catch (Exception) { }
            Guid session = Guid.Empty;
            try { session = Game.PSI.Telemetry.GetCurrentSession(); } catch (Exception) { }
            OdCityIdentity id = OdCityIdentity.FromSession(session, name, map, version);
            if (id != null)
            {
                _noSessionTicks = 0;
                return id;
            }
            if (++_noSessionTicks < FallbackAfterTicks)
                return null;
            return OdCityIdentity.FromNameAndMap(name, map, version);
        }

        private void AbortCycle()
        {
            // tell the road-flow overlay's observer (docs/OD_FLOW.md) that the cycle in progress is dropped
            if (_core.Cycle != null)
                ObserverCycleEnd(false);
            _core.Cycle = null;
            _entCount = _entPos = 0;
            _group = 0;
            _moverQuery.ResetFilter();
        }

        private void Tick()
        {
            GameManager gm = GameManager.instance;
            if (gm != null && gm.isGameLoading)
                _sawLoading = true;
            bool active = gm != null && !gm.isGameLoading && gm.gameMode == GameMode.Game;
            _svc.CityActive = active;
            if (!active)
            {
                if (_core.Cycle != null)
                    AbortCycle();
                return;
            }
            SimulationSystem sim = World.GetExistingSystemManaged<SimulationSystem>();
            if (sim == null || _timeDataQuery.IsEmptyIgnoreFilter)
                return;
            long frame = sim.frameIndex;
            bool reloaded = false;
            if (_sawLoading || (_lastFrame >= 0 && frame + 1 < _lastFrame))
            {
                // a save was loaded or restored: every entity id is void, and the day may be an older one
                reloaded = true;
                _sawLoading = false;
                AbortCycle();
                ObserverReset();
                ClearCaches();
                _core.OnReload();
                _cycleDayNo = -1;
            }
            _lastFrame = frame;
            Game.Common.TimeData td = _timeDataQuery.GetSingleton<Game.Common.TimeData>();
            int day = TimeSystem.GetDay((uint)frame, td);
            double hour = _time != null ? _time.normalizedTime * 24.0 : 0.0;
            _svc.Frame = frame;
            _svc.Day = day;
            _svc.Hour = hour;

            // which city is this? A different one re-opens the store on its own folder; no identity yet = nothing is recorded and nothing is shown
            if (_core.NeedsCity && (reloaded || _core.CityKey == null || ++_identityTicks >= IdentityEveryTicks))
            {
                _identityTicks = 0;
                OdCityIdentity id = ReadIdentity();
                if (_core.BindCity(id))
                    Log.Info("OD recorder: city " + id.Name + " (" + id.Source + " key " + id.Key + ") bound; data folder " + _core.Store.Directory);
            }

            if (!_core.Settings.Enabled)
            {
                if (_core.Cycle != null)
                    AbortCycle();
                _faults = 0;
                return;
            }
            if (_core.Cycle == null)
            {
                if (!_core.CycleDue(frame))
                    return;
                StartCycle(frame, hour, day);
                return;             // starting a cycle (district outlines, names) is a small step of its own; the first slice runs next tick
            }
            RunSlice();
        }

        private void StartCycle(long frame, double hour, int day)
        {
            _tick.Restart();
            BuildZones();
            _core.BeginCycle(frame, hour, day, _zones);
            if (_core.BranchNotice != null && _core.BranchNotice != _lastNoticeLogged)
            {
                _lastNoticeLogged = _core.BranchNotice;
                Log.Info("OD recorder: " + _core.BranchNotice);
            }
            if (_cycleDayNo != day)
            {
                _cycleDayNo = day;
                _cycleNo = 0;
            }
            _cycleNo++;
            ClearCycleCaches();
            ObserverCycleBegin();
            _group = 0;
            _entCount = _entPos = 0;
            _cycleMs = _tick.Elapsed.TotalMilliseconds;
            _cycleMaxTick = _cycleMs;
            _cycleTicks = 0;
            _cycleGroups = 0;
        }

        // one tick of a cycle: decode under the budget, list the next group when the current one is done
        private void RunSlice()
        {
            _tick.Restart();
            double budget = _core.Settings.BudgetMs;
            PrepareLookups();
            ObserverTick();
            bool done = false;
            int sinceCheck = 0;
            while (true)
            {
                if (_entPos >= _entCount)
                {
                    if (_group >= Groups)
                    {
                        done = true;
                        break;
                    }
                    if (_cycleGroups > 0 && _tick.Elapsed.TotalMilliseconds > budget)
                        break;
                    ListGroup(_group++);
                    _cycleGroups++;
                    continue;
                }
                Entity e = _ents[_entPos++];
                try
                {
                    DecodeAndCount(e);
                }
                catch (Exception ex)
                {
                    _core.NoteError();
                    if (_core.LastError == null)
                        _core.LastError = "mover: " + ex.GetType().Name + ": " + ex.Message;
                }
                if (++sinceCheck >= 4)
                {
                    sinceCheck = 0;
                    if (_tick.Elapsed.TotalMilliseconds > budget)
                        break;
                }
            }
            double ms = _tick.Elapsed.TotalMilliseconds;
            _cycleMs += ms;
            _cycleTicks++;
            if (ms > _cycleMaxTick)
                _cycleMaxTick = ms;
            if (done)
            {
                _core.EndCycle(_cycleMs, _cycleMaxTick, _cycleTicks, _cycleGroups);
                ObserverCycleEnd(true);
                _entCount = _entPos = 0;
            }
        }

        // the entities of one UpdateFrame group, copied out of the query (the array is a plain managed copy, so nothing native lives across ticks)
        private void ListGroup(int g)
        {
            _moverQuery.SetSharedComponentFilter(new UpdateFrame((uint)g));
            try
            {
                NativeArray<Entity> arr = _moverQuery.ToEntityArray(Allocator.Temp);
                try
                {
                    if (_ents.Length < arr.Length)
                        _ents = new Entity[Math.Max(arr.Length, _ents.Length * 2)];
                    for (int i = 0; i < arr.Length; i++)
                        _ents[i] = arr[i];
                    _entCount = arr.Length;
                    _entPos = 0;
                }
                finally
                {
                    arr.Dispose();
                }
            }
            finally
            {
                _moverQuery.ResetFilter();
            }
        }

        // the district outlines, by name (ids change on every load; names do not)
        private void BuildZones()
        {
            var map = new OdZoneMap();
            NativeArray<Entity> ds = _districtQuery.ToEntityArray(Allocator.Temp);
            try
            {
                var xs = new List<float>();
                var zs = new List<float>();
                foreach (Entity d in ds)
                {
                    if (!EntityManager.HasBuffer<Game.Areas.Node>(d))
                        continue;
                    string name = NameOf(d);
                    if (string.IsNullOrEmpty(name))
                        continue;
                    DynamicBuffer<Game.Areas.Node> nodes = EntityManager.GetBuffer<Game.Areas.Node>(d, true);
                    xs.Clear();
                    zs.Clear();
                    for (int i = 0; i < nodes.Length; i++)
                    {
                        xs.Add(nodes[i].m_Position.x);
                        zs.Add(nodes[i].m_Position.z);
                    }
                    map.Add(name, xs, zs);
                }
            }
            finally
            {
                ds.Dispose();
            }
            _zones = map;
        }
    }
}
