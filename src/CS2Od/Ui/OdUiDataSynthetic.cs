using System;
using System.Collections.Generic;
using CS2Od;

namespace CS2Od.Ui
{
    /// <summary>
    /// A deterministic demo city for the OD panel: ten districts and an "outside" connection, four game days (20..23), trips from a small gravity model
    /// with purposes, building typologies, modes and transit lines. It is a REAL CS2Od.OdService over an in-memory OdStore (no disk), so every filter, "by"
    /// dimension, spider, radar and compare behaves exactly like the real module; only the counts are invented. Day 21 is a "weekend" (less work, more shopping),
    /// day 22 has a "bridge closure" between Harbor East and Downtown, day 23 is the day in progress. Game-free.
    /// </summary>
    public sealed class OdUiDataSynthetic : OdUiDataService
    {
        private static OdService _shared;

        public OdUiDataSynthetic() : base("synthetic", Shared) { }

        /// <summary>The demo service, built on first use (a few hundred ms) and shared by every instance.</summary>
        public static OdService Shared()
        {
            if (_shared == null)
                _shared = Build();
            return _shared;
        }

        // ------------------------------------------------------------------------------------------ the demo city

        private sealed class Zone
        {
            public string Name;
            public double X, Z;
            public double Pop;                                   // residents weight
            public string[] Types;                               // typologies present
            public double[] TypeW;                               // building weight per typology
        }

        private static Zone Z(string name, double x, double z, double pop, params object[] typeWeights)
        {
            var zn = new Zone { Name = name, X = x, Z = z, Pop = pop };
            int n = typeWeights.Length / 2;
            zn.Types = new string[n];
            zn.TypeW = new double[n];
            for (int i = 0; i < n; i++)
            {
                zn.Types[i] = (string)typeWeights[2 * i];
                zn.TypeW[i] = Convert.ToDouble(typeWeights[2 * i + 1]);
            }
            return zn;
        }

        private static readonly Zone[] Zones =
        {
            Z("Downtown", 0, 0, 6, "res_high", 3, "res_mixed", 2, "commercial", 5, "office", 6, "service", 2, "transit_station", 1),
            Z("Maple Junction", -1250, 650, 7, "res_medium", 4, "res_row", 2, "commercial", 2, "service", 1, "transit_stop", 1),
            Z("Garland Corner", 1450, -950, 2, "industrial", 6, "res_low", 1, "commercial", 1, "office", 1),
            Z("Harbor East", 2250, 1150, 4, "res_high", 3, "commercial", 2, "industrial", 3, "transit_station", 1),
            Z("Westside", -2350, -300, 8, "res_low", 6, "res_row", 2, "commercial", 1, "service", 1),
            Z("Northgate", 250, 2250, 5, "res_medium", 3, "res_low", 3, "commercial", 2, "office", 1, "service", 1),
            Z("Southfield", -300, -2150, 3, "industrial", 4, "res_low", 2, "commercial", 1),
            Z("Oak Hills", -1550, 1950, 5, "res_low", 5, "res_medium", 1, "service", 2),
            Z("Riverside", 1800, 300, 5, "res_mixed", 3, "res_row", 2, "commercial", 3, "office", 2, "transit_stop", 1),
            Z("Airport Strip", 3050, -1850, 1, "office", 2, "industrial", 2, "commercial", 1, "transit_station", 2),
            Z("outside", 4300, 100, 0, "outside", 3),
        };

        private static readonly string[] Lines = { "Bus 12", "Bus 27", "Bus 31", "Bus 5", "Bus 12+Bus 27" };

        private sealed class Purpose
        {
            public string Name;
            public string[] FromTypes, ToTypes;      // "res" = every res_*, others are typologies
            public double[] Slices;                  // 12 weights
            public double Weight;                    // share of all trips
            public bool Truck;
        }

        private static double[] S(params double[] w)
        {
            double[] a = new double[12];
            for (int i = 0; i < w.Length && i < 12; i++)
                a[i] = w[i];
            return a;
        }

        private static readonly Purpose[] Purposes =
        {
            new Purpose { Name = "going_to_work", FromTypes = new[] { "res" }, ToTypes = new[] { "office", "commercial", "industrial", "service", "outside" }, Weight = 30, Slices = S(0.2, 0.6, 3, 9, 6, 1.5, 0.5, 0.4, 0.3, 0.2, 0.3, 0.2) },
            new Purpose { Name = "going_home", FromTypes = new[] { "office", "commercial", "industrial", "service", "outside", "transit_stop", "transit_station" }, ToTypes = new[] { "res" }, Weight = 30, Slices = S(0.2, 0.2, 0.2, 0.5, 1, 1.5, 3, 5, 7, 6, 3, 1) },
            new Purpose { Name = "shopping", FromTypes = new[] { "res" }, ToTypes = new[] { "commercial" }, Weight = 12, Slices = S(0, 0, 0.1, 0.6, 1.5, 3, 4, 5, 5, 3, 1, 0.2) },
            new Purpose { Name = "going_to_school", FromTypes = new[] { "res" }, ToTypes = new[] { "service" }, Weight = 6, Slices = S(0, 0, 0.5, 8, 2, 0.3, 0.2, 0, 0, 0, 0, 0) },
            new Purpose { Name = "leisure", FromTypes = new[] { "res", "commercial" }, ToTypes = new[] { "commercial", "service", "transit_stop" }, Weight = 8, Slices = S(0.2, 0, 0, 0.2, 0.8, 1.5, 2.5, 3.5, 4.5, 4, 3, 1.5) },
            new Purpose { Name = "delivering", FromTypes = new[] { "industrial", "outside" }, ToTypes = new[] { "commercial", "industrial", "office" }, Weight = 9, Truck = true, Slices = S(0.2, 0.5, 2, 4, 5, 5, 5, 4, 3, 1.5, 0.5, 0.3) },
            new Purpose { Name = "taxi_fare", FromTypes = new[] { "res", "commercial", "transit_station" }, ToTypes = new[] { "res", "commercial", "office", "transit_station" }, Weight = 2, Slices = S(0.5, 0.3, 0.5, 1.5, 1.5, 1.5, 1.5, 1.5, 2, 2, 2, 1.5) },
        };

        private static bool Matches(string[] wanted, string type)
        {
            foreach (string w in wanted)
            {
                if (w == type || (w == "res" && type.StartsWith("res_", StringComparison.Ordinal)))
                    return true;
            }
            return false;
        }

        // tiny deterministic generator (xorshift) so every machine builds the same city
        private sealed class Rng
        {
            private ulong _s;
            public Rng(ulong seed) { _s = seed * 2685821657736338717UL + 88172645463325252UL; }
            public double Next()
            {
                _s ^= _s << 13; _s ^= _s >> 7; _s ^= _s << 17;
                return (_s >> 11) / (double)(1UL << 53);
            }
        }

        private sealed class DayPlan
        {
            public int Day;
            public bool Closed;
            public double Scale = 1;
            public double Work = 1, Shop = 1, Leisure = 1;
            public bool BridgeClosure;
            public double TargetTrips;
        }

        private static readonly DayPlan[] Plans =
        {
            new DayPlan { Day = 20, Closed = true, TargetTrips = 41000 },
            new DayPlan { Day = 21, Closed = true, TargetTrips = 33500, Work = 0.45, Shop = 1.4, Leisure = 1.7 },
            new DayPlan { Day = 22, Closed = true, TargetTrips = 41500, BridgeClosure = true, Shop = 1.1 },
            new DayPlan { Day = 23, Closed = false, TargetTrips = 42000, Scale = 1.0 },
        };

        private static OdService Build()
        {
            var store = new OdStore(null);
            store.Meta.Key = "demo";
            store.Meta.Name = "Demo city";
            store.Meta.Source = "demo";
            var core = new OdRecorderCore(store);
            var svc = new OdService(store, core) { CityActive = true, Frame = 5000000, Day = 23, Hour = 15.5 };
            foreach (DayPlan plan in Plans)
                FillDay(store, plan);
            core.Current = store.Get(Plans[Plans.Length - 1].Day, false);   // "today": the status read then reports its trips, cells and per-class coverage
            // the demo shows an active recorder; the switch in the panel flips this in-memory setting only (no disk in this store)
            OdSettings s = core.Settings.Clone();
            s.Enabled = true;
            core.Apply(s);
            core.IdleReason = "synthetic demo data (nothing is being recorded)";
            return svc;
        }

        private struct Item
        {
            public int O, D, P, OT, DT;
            public double W;
        }

        private static double Dist(Zone a, Zone b)
        {
            double dx = a.X - b.X, dz = a.Z - b.Z;
            return Math.Sqrt(dx * dx + dz * dz);
        }

        private static void FillDay(OdStore store, DayPlan plan)
        {
            OdDay d = store.Get(plan.Day, true);
            var rng = new Rng((ulong)(plan.Day * 7919 + 17));
            for (int i = 0; i < Zones.Length; i++)
            {
                if (Zones[i].Name == "outside")
                    d.NotePosition(d.ZoneId("outside", true), true, (float)Zones[i].X, (float)Zones[i].Z);
                else
                    d.SetPolygonCentre(Zones[i].Name, Zones[i].X, Zones[i].Z);
            }
            // pass 1: weights of every (origin zone, destination zone, purpose, origin type, destination type)
            var items = new List<Item>();
            double total = 0;
            for (int o = 0; o < Zones.Length; o++)
                for (int de = 0; de < Zones.Length; de++)
                {
                    Zone zo = Zones[o], zd = Zones[de];
                    double dist = Dist(zo, zd);
                    for (int p = 0; p < Purposes.Length; p++)
                    {
                        Purpose pu = Purposes[p];
                        double pm = 1;
                        if (pu.Name == "going_to_work" || pu.Name == "going_home") pm = plan.Work;
                        else if (pu.Name == "shopping") pm = plan.Shop;
                        else if (pu.Name == "leisure") pm = plan.Leisure;
                        for (int a = 0; a < zo.Types.Length; a++)
                        {
                            if (!Matches(pu.FromTypes, zo.Types[a]))
                                continue;
                            for (int b = 0; b < zd.Types.Length; b++)
                            {
                                if (!Matches(pu.ToTypes, zd.Types[b]))
                                    continue;
                                // trips between districts fall with distance; a zone keeps a lot of its own traffic
                                double w = zo.TypeW[a] * zd.TypeW[b] * (zo.Name == "outside" ? 1.5 : zo.Pop + 1.5) * (zd.Name == "outside" ? 2.0 : 1.0)
                                    / Math.Pow(dist + 900, 1.15) * pu.Weight * pm;
                                if (o == de) w *= 1.6;
                                if (plan.BridgeClosure && ((zo.Name == "Harbor East" && zd.Name == "Downtown") || (zo.Name == "Downtown" && zd.Name == "Harbor East")))
                                    w *= 0.45;
                                w *= 0.8 + 0.4 * rng.Next();
                                items.Add(new Item { O = o, D = de, P = p, OT = a, DT = b, W = w });
                                total += w;
                            }
                        }
                    }
                }
            double scale = plan.TargetTrips * plan.Scale / total;
            // pass 2: counts, split over slices and modes
            foreach (Item it in items)
            {
                Zone zo = Zones[it.O], zd = Zones[it.D];
                Purpose pu = Purposes[it.P];
                string ot = zo.Types[it.OT], dt = zd.Types[it.DT];
                double dist = Dist(zo, zd);
                double mass = it.W * scale;
                // mode shares
                double ped, car, bus, taxi, truck = 0;
                if (pu.Truck) { ped = car = bus = taxi = 0; truck = 1; }
                else if (pu.Name == "taxi_fare") { ped = bus = car = 0; taxi = 1; }
                else if (dist < 900) { ped = 0.62; car = 0.28; bus = 0.07; taxi = 0.03; }
                else if (dist < 3200) { ped = 0.06; car = 0.62; bus = 0.28; taxi = 0.04; }
                else { ped = 0; car = 0.66; bus = 0.3; taxi = 0.04; }
                if (zo.Name == "outside" || zd.Name == "outside") { ped = 0; if (!pu.Truck) { car = 0.85; bus = 0.15; taxi = 0; } }
                if (plan.BridgeClosure && zo.Name == "Westside" && zd.Name == "Downtown") { bus *= 1.35; car *= 0.9; }
                string[] cls = { "pedestrian", "car", "bus", "taxi", "truck" };
                double[] share = { ped, car, bus, taxi, truck };
                for (int c = 0; c < cls.Length; c++)
                {
                    if (share[c] <= 0)
                        continue;
                    string line = "";
                    if (cls[c] == "bus")
                        line = Lines[(it.O * 7 + it.D * 3 + it.P) % Lines.Length];
                    for (int sl = 0; sl < 12; sl++)
                    {
                        if (pu.Slices[sl] <= 0 || (!plan.Closed && sl > 7))
                            continue;                     // the day in progress has only recorded up to about 16:00
                        double x = mass * share[c] * pu.Slices[sl] / SliceSum(pu) * (!plan.Closed && sl == 7 ? 0.5 : 1.0);
                        int n = (int)Math.Floor(x);
                        if (rng.Next() < x - n)
                            n++;
                        if (n <= 0)
                            continue;
                        double est = n * (cls[c] == "pedestrian" ? 1.18 : 1.04 + 0.05 * rng.Next());
                        int pax = cls[c] == "bus" ? n * (6 + (int)(rng.Next() * 10)) : 0;
                        d.AddCell(zo.Name, zd.Name, cls[c], pu.Name, ot, dt, line, sl, n, pax, est);
                    }
                }
            }
            d.Closed = plan.Closed;
            d.Cycles = plan.Closed ? 72 : 46;
            d.FirstFrame = (long)plan.Day * 262144L;
            d.LastFrame = d.FirstFrame + (plan.Closed ? 262143L : 160000L);
            d.IntervalMin = 20;
            d.RecordedClasses = new[] { "pedestrian", "car", "bus", "taxi", "truck" };
            for (int i = 0; i < d.ClsCounted.Length; i++)
                d.ClsSeen[i] = (long)(d.ClsCounted[i] * 1.0);
            for (int i = 0; i < OdConst.Slices; i++)
                d.SliceCycles[i] = plan.Closed ? 6 : (i < 7 ? 6 : (i == 7 ? 4 : 0));
            d.Dirty = false;
        }

        private static double SliceSum(Purpose p)
        {
            double s = 0;
            foreach (double v in p.Slices)
                s += v;
            return s;
        }
    }
}
