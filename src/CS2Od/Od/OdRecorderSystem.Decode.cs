using System;
using System.Collections.Generic;
using System.Text;
using Colossal.Entities;
using Game.Prefabs;
using Unity.Entities;

namespace CS2Od
{
    /// <summary>
    /// Decoding of one mover into an OdTrip: class, purpose, origin, destination, transit lines, duration, passengers. This is the same derivation as the
    /// "paths" read of the research tool this module was extracted from (class, purpose, head, end and truck-start rules), re-implemented here so that this
    /// module stands alone. VERIFIED facts it relies on (decompiled game, live checks; see docs/OD_STORE.md): a mover with a route has PathOwner and a PathElement
    /// buffer; PathInformation.m_Origin / m_Destination, Target.m_Target and the first / last path element give the trip ends; a transit leg of a pedestrian's
    /// path is a Game.Routes.Segment element whose Owner is the line. Read-only: EntityManager reads only.
    /// </summary>
    public sealed partial class OdRecorderSystem
    {
        private sealed class End
        {
            public bool Resolved;
            public bool HasPos, Outside;
            public float X, Z;
            public string Typology = OdConst.Unknown;
            public string Zone;
        }

        // pedestrian-trip classes versus vehicles that keep one entity for many runs (a bus is the same entity for days: it is counted once per cycle and hop)
        private static bool PerCycleClass(int cls)
        {
            switch (OdConst.AllClasses[cls])
            {
                case "bus": case "tram": case "train": case "subway": case "ferry": case "ship": case "aircraft": case "service":
                    return true;
                default:
                    return false;
            }
        }

        private const int PcPed = 0, PcCar = 1, PcTaxi = 2, PcTruck = 3, PcBus = 4, PcTram = 5, PcTrain = 6, PcSubway = 7, PcFerry = 8, PcShip = 9, PcAir = 10,
            PcBike = 11, PcService = 12, PcOther = 13;
        private const int MaxPathElements = 1200;
        private const int MaxLines = 3;

        private readonly Dictionary<Entity, End> _ends = new Dictionary<Entity, End>();
        private readonly Dictionary<Entity, string> _lineNames = new Dictionary<Entity, string>();
        private readonly Dictionary<Entity, string> _districtNames = new Dictionary<Entity, string>();
        private readonly Dictionary<Entity, string> _prefabNames = new Dictionary<Entity, string>();
        private readonly Dictionary<Entity, string> _prefabTypology = new Dictionary<Entity, string>();
        private readonly string[] _purposeNames = new string[256];
        private Game.UI.NameSystem _names;
        private PrefabSystem _prefabs;
        private ComponentLookup<Game.Routes.Segment> _lkSegment;
        private ComponentLookup<Game.Common.Owner> _lkOwner;
        private bool[] _wantedClass;
        private string _wantedKey;

        private void ClearCaches()
        {
            _ends.Clear();
            _lineNames.Clear();
            _districtNames.Clear();
            _prefabNames.Clear();
            _prefabTypology.Clear();
            _names = null;
            _prefabs = null;
        }

        private void ClearCycleCaches()
        {
            _ends.Clear();
            _lineNames.Clear();
            _districtNames.Clear();
            if (_prefabNames.Count > 20000) _prefabNames.Clear();
            if (_prefabTypology.Count > 20000) _prefabTypology.Clear();
            string key = string.Join(",", _core.Settings.Classes);
            if (key != _wantedKey)
            {
                _wantedKey = key;
                _wantedClass = new bool[OdConst.AllClasses.Length];
                foreach (string c in _core.Settings.Classes)
                {
                    int i = OdConst.ClassIndex(c);
                    if (i >= 0)
                        _wantedClass[i] = true;
                }
            }
        }

        private void PrepareLookups()
        {
            CompleteDependency();
            _lkSegment = GetComponentLookup<Game.Routes.Segment>(true);
            _lkOwner = GetComponentLookup<Game.Common.Owner>(true);
            if (_names == null)
                _names = World.GetExistingSystemManaged<Game.UI.NameSystem>();
            if (_prefabs == null)
                _prefabs = World.GetExistingSystemManaged<PrefabSystem>();
        }

        // ---------------------------------------------------------------- names ----

        private static string CleanName(string s)
        {
            if (string.IsNullOrWhiteSpace(s))
                return null;
            s = s.Trim();
            if (s.StartsWith("Assets.", StringComparison.Ordinal) || s.StartsWith("Common.", StringComparison.Ordinal) || s.StartsWith("SelectedInfoPanel.", StringComparison.Ordinal))
                return null;
            return s;
        }

        // the name the player sees (custom name, else the locale entry), else the debug label, else null
        private string NameOf(Entity e)
        {
            if (e == Entity.Null || _names == null && (_names = World.GetExistingSystemManaged<Game.UI.NameSystem>()) == null)
                return null;
            string real = null;
            try { real = CleanName(_names.GetRenderedLabelName(e)); } catch (Exception) { }
            if (real != null)
                return real;
            try { return _names.TryGetCustomName(e, out string custom) && !string.IsNullOrEmpty(custom) ? custom : _names.GetDebugName(e); } catch (Exception) { return null; }
        }

        private string DistrictNameOf(Entity e)
        {
            if (_districtNames.TryGetValue(e, out string n))
                return n;
            n = NameOf(e);
            _districtNames[e] = n;
            return n;
        }

        private string LineNameOf(Entity route)
        {
            if (_lineNames.TryGetValue(route, out string n))
                return n;
            n = NameOf(route);
            _lineNames[route] = n;
            return n;
        }

        private string PrefabNameOf(Entity prefab)
        {
            if (prefab == Entity.Null)
                return null;
            if (_prefabNames.TryGetValue(prefab, out string n))
                return n;
            n = _prefabs != null && _prefabs.TryGetPrefab<PrefabBase>(prefab, out PrefabBase pb) && pb != null ? pb.name : null;
            _prefabNames[prefab] = n;
            return n;
        }

        // ---------------------------------------------------------------- class and purpose ----

        private int ClassOf(Entity e, EntityManager em)
        {
            if (em.HasComponent<Game.Creatures.Human>(e)) return PcPed;
            if (em.HasComponent<Game.Vehicles.Train>(e)) return RefineTrain(e, em);
            if (em.HasComponent<Game.Vehicles.Aircraft>(e)) return PcAir;
            if (em.HasComponent<Game.Vehicles.Watercraft>(e))
                return em.HasComponent<Game.Vehicles.PublicTransport>(e) ? PcFerry : PcShip;
            if (em.HasComponent<Game.Vehicles.Car>(e))
            {
                if (em.HasComponent<Game.Vehicles.Bicycle>(e)) return PcBike;
                if (em.HasComponent<Game.Vehicles.PersonalCar>(e)) return PcCar;
                if (em.HasComponent<Game.Vehicles.Taxi>(e)) return PcTaxi;
                if (em.HasComponent<Game.Vehicles.PublicTransport>(e)) return PcBus;
                if (em.HasComponent<Game.Vehicles.DeliveryTruck>(e) || em.HasComponent<Game.Vehicles.CargoTransport>(e)) return PcTruck;
                if (em.HasComponent<Game.Vehicles.PoliceCar>(e) || em.HasComponent<Game.Vehicles.FireEngine>(e) || em.HasComponent<Game.Vehicles.Ambulance>(e) ||
                    em.HasComponent<Game.Vehicles.Hearse>(e) || em.HasComponent<Game.Vehicles.GarbageTruck>(e) || em.HasComponent<Game.Vehicles.PostVan>(e) ||
                    em.HasComponent<Game.Vehicles.MaintenanceVehicle>(e) || em.HasComponent<Game.Vehicles.WorkVehicle>(e) ||
                    em.HasComponent<Game.Vehicles.PrisonerTransport>(e) || em.HasComponent<Game.Vehicles.RoadMaintenanceVehicle>(e) ||
                    em.HasComponent<Game.Vehicles.ParkMaintenanceVehicle>(e))
                    return PcService;
            }
            return PcOther;
        }

        private int RefineTrain(Entity e, EntityManager em)
        {
            if (em.TryGetComponent(e, out PrefabRef pr) && em.TryGetComponent(pr.m_Prefab, out TrainData td))
            {
                if ((td.m_TrackType & Game.Net.TrackTypes.Tram) != 0) return PcTram;
                if ((td.m_TrackType & Game.Net.TrackTypes.Subway) != 0) return PcSubway;
            }
            return PcTrain;
        }

        private static string Snake(string s)
        {
            if (string.IsNullOrEmpty(s))
                return s;
            var sb = new StringBuilder(s.Length + 4);
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (char.IsUpper(c) && i > 0)
                    sb.Append('_');
                sb.Append(char.ToLowerInvariant(c));
            }
            return sb.ToString();
        }

        private string PurposeName(Game.Citizens.Purpose p)
        {
            byte b = (byte)p;
            return _purposeNames[b] ?? (_purposeNames[b] = Snake(p.ToString()));
        }

        // the purpose of a mover, as /state/paths names it
        private string PurposeOf(Entity e, int cls, EntityManager em)
        {
            string purpose = null;
            switch (cls)
            {
                case PcPed:
                    if (em.TryGetComponent(e, out Game.Creatures.Resident res) && em.TryGetComponent(res.m_Citizen, out Game.Citizens.TravelPurpose tp))
                        purpose = PurposeName(tp.m_Purpose);
                    return purpose ?? "unknown";
                case PcCar:
                case PcBike:
                    if (em.TryGetComponent(e, out Game.Vehicles.PersonalCar pc))
                    {
                        if (pc.m_Keeper != Entity.Null && em.TryGetComponent(pc.m_Keeper, out Game.Citizens.TravelPurpose ktp))
                            purpose = PurposeName(ktp.m_Purpose);
                        else if ((pc.m_State & Game.Vehicles.PersonalCarFlags.HomeTarget) != 0)
                            purpose = "going_home";
                    }
                    return purpose ?? "personal_car";
                case PcTaxi:
                    if (em.TryGetComponent(e, out Game.Vehicles.Taxi tx))
                        return (tx.m_State & Game.Vehicles.TaxiFlags.Transporting) != 0 ? "taxi_fare" : "taxi_dispatch";
                    return "taxi";
                case PcTruck:
                    if (em.TryGetComponent(e, out Game.Vehicles.DeliveryTruck dt))
                        return (dt.m_State & Game.Vehicles.DeliveryTruckFlags.Returning) != 0 ? "returning_empty"
                            : (dt.m_State & Game.Vehicles.DeliveryTruckFlags.StorageTransfer) != 0 ? "storage_transfer"
                            : (dt.m_State & Game.Vehicles.DeliveryTruckFlags.Buying) != 0 ? "buying"
                            : (dt.m_State & Game.Vehicles.DeliveryTruckFlags.UpkeepDelivery) != 0 ? "upkeep_delivery" : "delivering";
                    if (em.TryGetComponent(e, out Game.Vehicles.CargoTransport ct))
                        return (ct.m_State & Game.Vehicles.CargoTransportFlags.Returning) != 0 ? "returning_empty" : "cargo_import_export";
                    return "truck";
                case PcBus:
                case PcTram:
                case PcTrain:
                case PcSubway:
                case PcFerry:
                case PcAir:
                case PcShip:
                    if (em.HasComponent<Game.Vehicles.PublicTransport>(e))
                        return "transit_service";
                    if (em.TryGetComponent(e, out Game.Vehicles.CargoTransport cg))
                        return (cg.m_State & Game.Vehicles.CargoTransportFlags.Returning) != 0 ? "returning_empty" : "cargo_import_export";
                    return "transit_service";
                case PcService:
                    return "service_call";
                default:
                    return "other";
            }
        }

        // ---------------------------------------------------------------- positions and ends ----

        private bool PosOf(Entity e, EntityManager em, out float x, out float z)
        {
            x = z = 0f;
            if (e == Entity.Null)
                return false;
            if (em.TryGetComponent(e, out Game.Objects.Transform t)) { x = t.m_Position.x; z = t.m_Position.z; return true; }
            if (em.TryGetComponent(e, out Game.Routes.Position rp)) { x = rp.m_Position.x; z = rp.m_Position.z; return true; }
            if (em.TryGetComponent(e, out Game.Net.Node n)) { x = n.m_Position.x; z = n.m_Position.z; return true; }
            if (em.TryGetComponent(e, out Game.Net.Curve c)) { x = (c.m_Bezier.a.x + c.m_Bezier.d.x) * 0.5f; z = (c.m_Bezier.a.z + c.m_Bezier.d.z) * 0.5f; return true; }
            return false;
        }

        private Entity StopOf(Entity waypointOrStop, EntityManager em)
        {
            return em.TryGetComponent(waypointOrStop, out Game.Routes.Connected c) && c.m_Connected != Entity.Null ? c.m_Connected : waypointOrStop;
        }

        private bool IsStationStop(Entity stop, EntityManager em)
        {
            Entity cur = stop;
            for (int hop = 0; hop < 4 && cur != Entity.Null; hop++)
            {
                if (em.HasComponent<Game.Buildings.TransportStation>(cur))
                    return true;
                if (!em.TryGetComponent(cur, out Game.Common.Owner ow))
                    break;
                cur = ow.m_Owner;
            }
            return false;
        }

        // typology of a building from its prefab (cached per prefab)
        private string BuildingTypology(Entity building, EntityManager em)
        {
            if (!em.TryGetComponent(building, out PrefabRef pr))
                return "other";
            Entity prefab = pr.m_Prefab;
            if (_prefabTypology.TryGetValue(prefab, out string t))
                return t;
            string pname = PrefabNameOf(prefab);
            if (em.TryGetComponent(prefab, out SpawnableBuildingData sb) && sb.m_ZonePrefab != Entity.Null)
            {
                string area = null;
                bool office = false;
                if (em.TryGetComponent(sb.m_ZonePrefab, out ZoneData zd))
                {
                    area = zd.m_AreaType.ToString();
                    office = zd.IsOffice();
                }
                t = OdTypology.FromNames(PrefabNameOf(sb.m_ZonePrefab), area, office, pname);
            }
            else if (em.HasComponent<ServiceObjectData>(prefab))
            {
                t = "service";
            }
            else
            {
                t = OdTypology.FromNames(null, null, false, pname);
            }
            _prefabTypology[prefab] = t;
            return t;
        }

        // Resolves a trip end (a building, an outside connection, a stop, a lane, an edge, a node ...) through PropertyRenter and the Owner chain (at most 6 hops)
        // to something with a position and a typology. Cached per cycle.
        private End ResolveEnd(Entity start, EntityManager em)
        {
            if (start == Entity.Null)
                return null;
            if (_ends.TryGetValue(start, out End hit))
                return hit;
            var end = new End();
            _ends[start] = end;
            Entity cur = start;
            for (int hop = 0; hop < 6 && cur != Entity.Null; hop++)
            {
                // PropertyRenter at every hop: a delivery truck's Owner is its company, which has a PropertyRenter but no Building
                if (em.TryGetComponent(cur, out Game.Buildings.PropertyRenter renter) && renter.m_Property != Entity.Null && renter.m_Property != cur)
                    cur = renter.m_Property;
                if (em.HasComponent<Game.Objects.OutsideConnection>(cur))
                {
                    end.Resolved = true;
                    end.Outside = true;
                    end.Typology = "outside";
                    end.HasPos = PosOf(cur, em, out end.X, out end.Z);
                    break;
                }
                if (em.HasComponent<Game.Routes.TransportStop>(cur) || em.HasComponent<Game.Routes.Waypoint>(cur) || em.HasComponent<Game.Routes.TaxiStand>(cur))
                {
                    Entity stop = StopOf(cur, em);
                    end.Resolved = true;
                    end.Typology = IsStationStop(stop, em) ? "transit_station" : "transit_stop";
                    end.HasPos = PosOf(cur, em, out end.X, out end.Z) || PosOf(stop, em, out end.X, out end.Z);
                    break;
                }
                if (em.HasComponent<Game.Buildings.Building>(cur))
                {
                    end.Resolved = true;
                    end.Typology = em.HasComponent<Game.Buildings.TransportStation>(cur) ? "transit_station" : BuildingTypology(cur, em);
                    end.HasPos = PosOf(cur, em, out end.X, out end.Z);
                    break;
                }
                if (em.HasComponent<Game.Net.Edge>(cur) || em.HasComponent<Game.Net.Node>(cur))
                {
                    end.Resolved = true;
                    end.Typology = "other";
                    end.HasPos = PosOf(cur, em, out end.X, out end.Z);
                    end.Outside = em.HasComponent<Game.Net.OutsideConnection>(cur);
                    if (end.Outside)
                        end.Typology = "outside";
                    break;
                }
                if (!em.TryGetComponent(cur, out Game.Common.Owner ow) || ow.m_Owner == Entity.Null)
                    break;
                cur = ow.m_Owner;
            }
            return end;
        }

        // True when the chain from `start` reaches a place ResolveEnd names.
        private bool ChainFindsPlace(Entity start, EntityManager em)
        {
            Entity cur = start;
            for (int hop = 0; hop < 6 && cur != Entity.Null && em.Exists(cur); hop++)
            {
                if (em.TryGetComponent(cur, out Game.Buildings.PropertyRenter renter) && renter.m_Property != Entity.Null && renter.m_Property != cur)
                    cur = renter.m_Property;
                if (em.HasComponent<Game.Objects.OutsideConnection>(cur) || em.HasComponent<Game.Buildings.Building>(cur) || em.HasComponent<Game.Net.Edge>(cur) ||
                    em.HasComponent<Game.Net.Node>(cur) || em.HasComponent<Game.Routes.TransportStop>(cur) || em.HasComponent<Game.Routes.Waypoint>(cur))
                    return true;
                if (!em.TryGetComponent(cur, out Game.Common.Owner ow) || ow.m_Owner == Entity.Null)
                    return false;
                cur = ow.m_Owner;
            }
            return false;
        }

        // The start of a delivery truck's trip (the truck-start rule): a PathInformation origin that is not the truck itself, else the owner company's
        // property (a loaded truck), else the road it is on (a returning truck).
        private Entity TruckStart(Entity truck, Entity piOrigin, Entity firstLane, EntityManager em)
        {
            if (piOrigin != Entity.Null && piOrigin != truck && em.Exists(piOrigin) && ChainFindsPlace(piOrigin, em))
                return piOrigin;
            bool returning = em.TryGetComponent(truck, out Game.Vehicles.DeliveryTruck dt) && (dt.m_State & Game.Vehicles.DeliveryTruckFlags.Returning) != 0;
            if (!returning && em.TryGetComponent(truck, out Game.Common.Owner o) && o.m_Owner != Entity.Null && em.Exists(o.m_Owner) && ChainFindsPlace(o.m_Owner, em))
                return o.m_Owner;
            if (firstLane != Entity.Null && em.Exists(firstLane) && ChainFindsPlace(firstLane, em))
                return firstLane;
            return Entity.Null;
        }

        // ---------------------------------------------------------------- one mover ----

        private static long Mix(long h, long v)
        {
            unchecked
            {
                h ^= v + unchecked((long)0x9E3779B97F4A7C15UL) + (h << 6) + (h >> 2);
                return h * 0x100000001B3L;
            }
        }

        private void DecodeAndCount(Entity e)
        {
            EntityManager em = EntityManager;
            if (!em.Exists(e))
            {
                _core.NoteSkipped(0, -1);
                return;
            }
            int cls = ClassOf(e, em);
            if (cls < 0 || !_wantedClass[cls])
            {
                _core.NoteSkipped(1, cls);
                return;
            }
            // a carriage or trailer: the head carries the route; a pedestrian aboard a vehicle is a rider (its trip is the vehicle's, or was counted when it walked)
            if (em.TryGetComponent(e, out Game.Vehicles.Controller ctrl) && ctrl.m_Controller != Entity.Null && ctrl.m_Controller != e)
            {
                _core.NoteSkipped(2, cls);
                return;
            }
            if (cls == PcPed && em.HasComponent<Game.Creatures.CurrentVehicle>(e))
            {
                _core.NoteSkipped(3, cls);
                return;
            }
            // a mover whose PathElement buffer is empty has no computed route yet (people waiting at a stop, a walker whose request is still queued). /state/paths keeps them
            // (route_pending), and they are exactly the riders the bus planning needs, so they are counted from PathInformation / Target and their own position.
            if (!em.TryGetBuffer(e, true, out DynamicBuffer<Game.Pathfind.PathElement> path))
            {
                _core.NoteSkipped(4, cls);       // no PathElement buffer at all
                return;
            }
            bool pending = path.Length == 0;

            Entity origin = Entity.Null, dest = Entity.Null, infoOrigin = Entity.Null;
            double durationFrames = 0;
            if (em.TryGetComponent(e, out Game.Pathfind.PathInformation info))
            {
                origin = infoOrigin = info.m_Origin;
                dest = info.m_Destination;
                durationFrames = info.m_Duration * 60.0;
            }
            if (em.TryGetComponent(e, out Game.Common.Target target) && target.m_Target != Entity.Null)
                dest = target.m_Target;                   // the live target wins over the (older) request result
            Entity firstLane = pending ? Entity.Null : path[0].m_Target;
            if (origin == Entity.Null)
                origin = firstLane;
            if (dest == Entity.Null && !pending)
                dest = path[path.Length - 1].m_Target;
            if (pending && dest == Entity.Null)
            {
                _core.NoteSkipped(4, cls);       // pending without a destination yet: counting it now would double count it once the route (and the destination) exists
                return;
            }
            if (cls == PcTruck && em.HasComponent<Game.Vehicles.DeliveryTruck>(e))
            {
                Entity start = TruckStart(e, infoOrigin, firstLane, em);
                if (start != Entity.Null)
                    origin = start;
            }

            End o = ResolveEnd(origin, em), d = ResolveEnd(dest, em);
            if (pending && (o == null || !o.HasPos) && PosOf(e, em, out float px, out float pz))
                o = new End { Resolved = true, HasPos = true, X = px, Z = pz };      // a pending walker stands where its trip starts
            string purpose = PurposeOf(e, cls, em);
            _core.NoteMover(cls);

            var trip = new OdTrip
            {
                Class = OdConst.AllClasses[cls],
                Purpose = purpose,
                OriginZone = ZoneOfEnd(o),
                DestZone = ZoneOfEnd(d),
                OriginType = o != null && o.Resolved ? o.Typology : OdConst.Unknown,
                DestType = d != null && d.Resolved ? d.Typology : OdConst.Unknown,
                HasOriginPos = o != null && o.HasPos,
                HasDestPos = d != null && d.HasPos,
                OriginX = o != null ? o.X : 0f,
                OriginZ = o != null ? o.Z : 0f,
                DestX = d != null ? d.X : 0f,
                DestZ = d != null ? d.Z : 0f,
                DurationFrames = durationFrames,
                Pending = pending,
            };

            // lines: the transit legs of a pedestrian's path (a Segment element's owner is its line); a transit vehicle's own line
            if (cls == PcPed)
                trip.Line = pending ? string.Empty : LinesOnPath(path);
            else if (cls == PcBus || cls == PcTram || cls == PcTrain || cls == PcSubway || cls == PcFerry)
                trip.Line = em.TryGetComponent(e, out Game.Routes.CurrentRoute cr) && cr.m_Route != Entity.Null ? (LineNameOf(cr.m_Route) ?? string.Empty) : string.Empty;
            if (cls != PcPed && em.TryGetBuffer(e, true, out DynamicBuffer<Game.Vehicles.Passenger> pax))
                trip.Pax = pax.Length;

            // identity: the mover, its purpose and its destination (an origin that the pathfinder rewrites on a re-route does not make a new trip)
            long id = Mix(Mix(Mix(0, e.Index), e.Version), (int)purpose.GetHashCode());
            id = Mix(Mix(id, (long)Math.Round(trip.DestX)), (long)Math.Round(trip.DestZ));
            if (PerCycleClass(cls))
            {
                id = Mix(id, _cycleNo);
                trip.DurationFrames = _core.Settings.IntervalFrames * 10.0;     // a vehicle on a run is seen by every cycle: no expansion
            }
            trip.Id = id;
            _core.Observe(ref trip);
            // the road-flow overlay's hook (docs/OD_FLOW.md). Off = this one null check. Pending movers have no path to walk.
            if (PathObserver != null && !pending)
                ObserverOffer(in trip, cls, e, path);
        }

        private string ZoneOfEnd(End end)
        {
            if (end == null || !end.Resolved)
                return OdConst.Unknown;
            if (end.Outside)
                return OdConst.Outside;
            if (!end.HasPos)
                return OdConst.Unknown;
            if (end.Zone == null)
                end.Zone = _zones.Locate(end.X, end.Z);
            return end.Zone;
        }

        private string LinesOnPath(DynamicBuffer<Game.Pathfind.PathElement> path)
        {
            string a = null, b = null, c = null;
            int n = Math.Min(path.Length, MaxPathElements);
            Entity last = Entity.Null;
            for (int i = 0; i < n; i++)
            {
                Entity t = path[i].m_Target;
                if (t == Entity.Null || !_lkSegment.HasComponent(t))
                    continue;
                if (!_lkOwner.TryGetComponent(t, out Game.Common.Owner ow) || ow.m_Owner == Entity.Null || ow.m_Owner == last)
                    continue;
                last = ow.m_Owner;
                string name = LineNameOf(last);
                if (string.IsNullOrEmpty(name) || name == a || name == b || name == c)
                    continue;
                if (a == null) a = name;
                else if (b == null) b = name;
                else if (c == null) { c = name; break; }
            }
            if (a == null)
                return string.Empty;
            return b == null ? a : c == null ? a + "+" + b : a + "+" + b + "+" + c;
        }
    }
}
