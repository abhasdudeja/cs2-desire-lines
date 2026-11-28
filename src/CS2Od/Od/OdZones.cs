using System;
using System.Collections.Generic;
using System.Globalization;

namespace CS2Od
{
    /// <summary>
    /// Zones of the OD analysis: district outlines (point in polygon) with a 500 m grid cell label as the fallback for places outside every district.
    /// Zones are keyed by NAME, never by entity id (ids renumber on every save load). Pure geometry, no game types.
    /// </summary>
    public sealed class OdZoneMap
    {
        public const double CellSize = 500.0;

        internal sealed class Poly
        {
            public float[] X, Z;
            public float MinX, MaxX, MinZ, MaxZ;
            public double Area;
        }

        public sealed class Zone
        {
            public string Name;
            internal readonly List<Poly> Polys = new List<Poly>();
            public double Cx, Cz, Area;
        }

        private readonly List<Zone> _zones = new List<Zone>();
        private readonly Dictionary<string, Zone> _byName = new Dictionary<string, Zone>(StringComparer.Ordinal);

        public int Count => _zones.Count;
        public IReadOnlyList<Zone> Zones => _zones;

        /// <summary>Adds one outline of a district (a district with several parts is added once per part under the same name).</summary>
        public void Add(string name, IList<float> xs, IList<float> zs)
        {
            if (string.IsNullOrEmpty(name) || xs == null || zs == null || xs.Count < 3 || xs.Count != zs.Count)
                return;
            var p = new Poly { X = new float[xs.Count], Z = new float[xs.Count] };
            p.MinX = p.MinZ = float.MaxValue;
            p.MaxX = p.MaxZ = float.MinValue;
            for (int i = 0; i < xs.Count; i++)
            {
                p.X[i] = xs[i];
                p.Z[i] = zs[i];
                if (p.X[i] < p.MinX) p.MinX = p.X[i];
                if (p.X[i] > p.MaxX) p.MaxX = p.X[i];
                if (p.Z[i] < p.MinZ) p.MinZ = p.Z[i];
                if (p.Z[i] > p.MaxZ) p.MaxZ = p.Z[i];
            }
            if (!_byName.TryGetValue(name, out Zone z))
            {
                z = new Zone { Name = name };
                _byName[name] = z;
                _zones.Add(z);
            }
            p.Area = Math.Abs(SignedArea(p.X, p.Z));
            z.Polys.Add(p);
            Recentre(z);
        }

        public Zone Find(string name) => name != null && _byName.TryGetValue(name, out Zone z) ? z : null;

        /// <summary>Name of the zone that contains the point: the smallest district outline that contains it, else the 500 m cell label.</summary>
        public string Locate(float x, float z)
        {
            Zone best = null;
            double bestArea = double.MaxValue;
            for (int k = 0; k < _zones.Count; k++)
            {
                Zone zn = _zones[k];
                for (int j = 0; j < zn.Polys.Count; j++)
                {
                    Poly p = zn.Polys[j];
                    if (x < p.MinX || x > p.MaxX || z < p.MinZ || z > p.MaxZ)
                        continue;
                    if (!Inside(p, x, z))
                        continue;
                    if (p.Area < bestArea)
                    {
                        bestArea = p.Area;
                        best = zn;
                    }
                }
            }
            return best != null ? best.Name : CellLabel(x, z);
        }

        public static string CellLabel(double x, double z)
        {
            return "cell_" + ((long)Math.Round(x / CellSize)).ToString(CultureInfo.InvariantCulture) + "_" + ((long)Math.Round(z / CellSize)).ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>True and the cell centre when the label is a cell label.</summary>
        public static bool TryCellCentre(string label, out double x, out double z)
        {
            x = z = 0;
            if (label == null || !label.StartsWith("cell_", StringComparison.Ordinal))
                return false;
            string[] parts = label.Substring(5).Split('_');
            if (parts.Length != 2 || !long.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out long ix) ||
                !long.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out long iz))
                return false;
            x = ix * CellSize;
            z = iz * CellSize;
            return true;
        }

        public static bool IsCell(string label) => label != null && label.StartsWith("cell_", StringComparison.Ordinal);

        private static bool Inside(Poly p, float x, float z)
        {
            bool inside = false;
            int n = p.X.Length;
            for (int i = 0, j = n - 1; i < n; j = i++)
            {
                float zi = p.Z[i], zj = p.Z[j];
                if ((zi > z) != (zj > z))
                {
                    double xi = p.X[i] + (double)(z - zi) * (p.X[j] - p.X[i]) / (zj - zi);
                    if (x < xi)
                        inside = !inside;
                }
            }
            return inside;
        }

        private static double SignedArea(float[] xs, float[] zs)
        {
            double s = 0.0;
            for (int i = 0, j = xs.Length - 1; i < xs.Length; j = i++)
                s += (double)xs[j] * zs[i] - (double)xs[i] * zs[j];
            return s * 0.5;
        }

        private static void Recentre(Zone z)
        {
            double a = 0, cx = 0, cz = 0;
            foreach (Poly p in z.Polys)
            {
                double pa = 0, pcx = 0, pcz = 0;
                int n = p.X.Length;
                for (int i = 0, j = n - 1; i < n; j = i++)
                {
                    double cr = (double)p.X[j] * p.Z[i] - (double)p.X[i] * p.Z[j];
                    pa += cr;
                    pcx += (p.X[j] + (double)p.X[i]) * cr;
                    pcz += (p.Z[j] + (double)p.Z[i]) * cr;
                }
                pa *= 0.5;
                double w = Math.Abs(pa);
                if (Math.Abs(pa) > 1e-6)
                {
                    pcx /= 6.0 * pa;
                    pcz /= 6.0 * pa;
                }
                else
                {
                    pcx = 0;
                    pcz = 0;
                    for (int i = 0; i < n; i++)
                    {
                        pcx += p.X[i];
                        pcz += p.Z[i];
                    }
                    pcx /= n;
                    pcz /= n;
                    w = 1.0;
                }
                a += w;
                cx += pcx * w;
                cz += pcz * w;
            }
            z.Area = a;
            z.Cx = a > 0 ? cx / a : 0;
            z.Cz = a > 0 ? cz / a : 0;
        }
    }
}
