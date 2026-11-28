using System;
using System.Collections.Generic;
using CS2Od;

namespace CS2Od.World
{
    /// <summary>
    /// Turns the replies of the OD reads (od_spider / od_matrix bodies, exactly what the panel gets: docs/OD_UI.md section 3) into an OdArcScene of zone nodes and directed flows.
    /// Game-free; never throws (a malformed or failed reply becomes scene.Error).
    /// </summary>
    public static class OdArcSceneParser
    {
        private const string Others = "(others)";

        /// <summary>od_spider body: centre zone to its top partners. direction out = centre to partner, in = partner to centre, both = two flows per partner.</summary>
        public static OdArcScene FromSpider(string json)
        {
            var scene = new OdArcScene { Kind = "spider" };
            try
            {
                object root = OdJsonReader.Parse(json ?? "");
                string err = ErrorOf(root);
                if (err != null)
                {
                    scene.Error = err;
                    return scene;
                }
                if (OdJsonReader.Get(root, "found") is bool found && !found)
                {
                    scene.Error = "centre zone not found: " + (OdJsonReader.S(OdJsonReader.Get(root, "zone")) ?? "?");
                    return scene;
                }
                object centre = OdJsonReader.Get(root, "centre");
                if (centre == null)
                {
                    scene.Error = "the spider reply has no centre zone";
                    return scene;
                }
                scene.Direction = OdJsonReader.S(OdJsonReader.Get(root, "direction")) ?? "both";
                scene.Measure = OdJsonReader.S(OdJsonReader.Get(OdJsonReader.Get(root, "request"), "measure")) ?? "trips";
                var cz = new OdArcZone { Name = OdJsonReader.S(OdJsonReader.Get(centre, "zone")) ?? "?", IsCentre = true };
                ReadPos(centre, cz);
                scene.Centre = cz.Name;
                double tOut = OdJsonReader.D(OdJsonReader.Get(centre, "total_out"));
                double tIn = OdJsonReader.D(OdJsonReader.Get(centre, "total_in"));
                cz.Total = scene.Direction == "out" ? tOut : scene.Direction == "in" ? tIn : tOut + tIn;
                scene.Zones.Add(cz);
                if (!cz.HasPos)
                {
                    scene.Error = "the centre zone has no map position (zones without coordinates cannot be drawn)";
                    return scene;
                }
                bool wantOut = scene.Direction != "in", wantIn = scene.Direction != "out";
                if (wantOut)
                    ReadPartners(OdJsonReader.Get(root, "out"), scene, true);
                if (wantIn)
                    ReadPartners(OdJsonReader.Get(root, "in"), scene, false);
                if (scene.Flows.Count == 0)
                    scene.Error = scene.SkippedNoPosition > 0 ? "no partner zone has a map position" : "the centre zone has no trips under these filters";
            }
            catch (Exception ex)
            {
                scene.Error = "could not read the spider reply: " + ex.Message;
            }
            return scene;
        }

        private static void ReadPartners(object list, OdArcScene scene, bool outward)
        {
            if (!(list is List<object> items))
                return;
            foreach (object p in items)
            {
                string name = OdJsonReader.S(OdJsonReader.Get(p, "zone"));
                if (name == null || name == Others)
                    continue;
                double v = OdJsonReader.D(OdJsonReader.Get(p, "value"), OdJsonReader.D(OdJsonReader.Get(p, "trips")));
                if (v <= 0)
                    continue;
                int zi = scene.ZoneIndex(name);
                if (zi < 0)
                {
                    var z = new OdArcZone { Name = name };
                    ReadPos(p, z);
                    scene.Zones.Add(z);
                    zi = scene.Zones.Count - 1;
                }
                OdArcZone zone = scene.Zones[zi];
                zone.Total += v;
                if (!zone.HasPos)
                {
                    scene.SkippedNoPosition++;
                    continue;
                }
                string mode = OdJsonReader.S(OdJsonReader.Get(p, "dominant_mode")) ?? DominantOf(OdJsonReader.Get(p, "modes"));
                scene.Flows.Add(outward ? new OdArcFlow { From = 0, To = zi, Value = v, Mode = mode } : new OdArcFlow { From = zi, To = 0, Value = v, Mode = mode });
            }
        }

        /// <summary>
        /// od_matrix body (rows = zone pairs, optionally split by class: the split rows of one pair are summed and the largest class is the pair's mode; zones carry x/z and out / in totals).
        /// Intra-zone rows are skipped. A pair appears once per direction.
        /// </summary>
        public static OdArcScene FromMatrix(string json)
        {
            var scene = new OdArcScene { Kind = "matrix", Direction = "pairs" };
            try
            {
                object root = OdJsonReader.Parse(json ?? "");
                string err = ErrorOf(root);
                if (err != null)
                {
                    scene.Error = err;
                    return scene;
                }
                scene.Measure = OdJsonReader.S(OdJsonReader.Get(OdJsonReader.Get(root, "request"), "measure")) ?? "trips";
                scene.Truncated = OdJsonReader.B(OdJsonReader.Get(root, "truncated"));
                var index = new Dictionary<string, int>(StringComparer.Ordinal);
                if (OdJsonReader.Get(root, "zones") is List<object> zs)
                    foreach (object z in zs)
                    {
                        string name = OdJsonReader.S(OdJsonReader.Get(z, "zone"));
                        if (name == null || index.ContainsKey(name))
                            continue;
                        var zone = new OdArcZone { Name = name };
                        ReadPos(z, zone);
                        zone.Total = OdJsonReader.D(OdJsonReader.Get(z, "out")) + OdJsonReader.D(OdJsonReader.Get(z, "in"));
                        index[name] = scene.Zones.Count;
                        scene.Zones.Add(zone);
                    }
                var pair = new Dictionary<string, int>(StringComparer.Ordinal);
                var perMode = new List<Dictionary<string, double>>();
                if (OdJsonReader.Get(root, "rows") is List<object> rows)
                    foreach (object r in rows)
                    {
                        string o = OdJsonReader.S(OdJsonReader.Get(r, "origin")), d = OdJsonReader.S(OdJsonReader.Get(r, "destination"));
                        if (o == null || d == null)
                            continue;
                        if (o == d)
                        {
                            scene.SkippedInternal++;
                            continue;
                        }
                        double v = OdJsonReader.D(OdJsonReader.Get(r, "value"), OdJsonReader.D(OdJsonReader.Get(r, "trips")));
                        if (v <= 0)
                            continue;
                        if (!index.TryGetValue(o, out int oi) || !index.TryGetValue(d, out int di) || !scene.Zones[oi].HasPos || !scene.Zones[di].HasPos)
                        {
                            scene.SkippedNoPosition++;
                            continue;
                        }
                        string mode = OdJsonReader.S(OdJsonReader.Get(r, "dominant_mode")) ?? OdJsonReader.S(OdJsonReader.Get(r, "class")) ?? "other";
                        string key = oi + ">" + di;
                        if (!pair.TryGetValue(key, out int fi))
                        {
                            fi = scene.Flows.Count;
                            pair[key] = fi;
                            scene.Flows.Add(new OdArcFlow { From = oi, To = di });
                            perMode.Add(new Dictionary<string, double>(StringComparer.Ordinal));
                        }
                        scene.Flows[fi].Value += v;
                        perMode[fi][mode] = (perMode[fi].TryGetValue(mode, out double mv) ? mv : 0) + v;
                    }
                for (int i = 0; i < scene.Flows.Count; i++)
                {
                    string best = "other";
                    double bv = -1;
                    foreach (KeyValuePair<string, double> kv in perMode[i])
                        if (kv.Value > bv || (kv.Value == bv && string.CompareOrdinal(kv.Key, best) < 0))
                        {
                            bv = kv.Value;
                            best = kv.Key;
                        }
                    scene.Flows[i].Mode = best;
                }
                if (scene.Flows.Count == 0)
                    scene.Error = scene.SkippedNoPosition > 0 ? "no zone pair has map positions" : "no zone pairs under these filters";
            }
            catch (Exception ex)
            {
                scene.Error = "could not read the matrix reply: " + ex.Message;
            }
            return scene;
        }

        private static string ErrorOf(object root)
        {
            if (!(root is Dictionary<string, object>))
                return "the OD reply is not an object";
            string err = OdJsonReader.S(OdJsonReader.Get(root, "error"));
            return err;
        }

        private static void ReadPos(object o, OdArcZone z)
        {
            object x = OdJsonReader.Get(o, "x"), zz = OdJsonReader.Get(o, "z");
            if (x is double dx && zz is double dz && !double.IsNaN(dx) && !double.IsNaN(dz))
            {
                z.X = (float)dx;
                z.Z = (float)dz;
                z.HasPos = true;
            }
        }

        private static string DominantOf(object modes)
        {
            if (!(modes is Dictionary<string, object> d))
                return "other";
            string best = "other";
            double bv = 0;
            foreach (KeyValuePair<string, object> kv in d)
            {
                double v = OdJsonReader.D(kv.Value);
                if (v > bv || (v == bv && v > 0 && string.CompareOrdinal(kv.Key, best) < 0))
                {
                    bv = v;
                    best = kv.Key;
                }
            }
            return best;
        }
    }
}
