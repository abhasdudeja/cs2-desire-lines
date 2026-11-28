using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Threading;

namespace CS2Od
{
    /// <summary>Interning table: string to a small int id and back.</summary>
    public sealed class OdTable
    {
        public readonly List<string> Names = new List<string>();
        private readonly Dictionary<string, int> _ids = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly int _max;

        public OdTable(int max) { _max = max; }

        public int Count => Names.Count;

        /// <summary>Id of the name, adding it; -1 when the table is full and the name is new.</summary>
        public int Id(string name)
        {
            if (_ids.TryGetValue(name, out int id))
                return id;
            if (Names.Count >= _max)
                return -1;
            id = Names.Count;
            Names.Add(name);
            _ids[name] = id;
            return id;
        }

        public int Find(string name) => _ids.TryGetValue(name, out int id) ? id : -1;
    }

    public struct OdCell
    {
        public int N;
        public int Pax;
        public float Est;
    }

    /// <summary>The fields of one accumulation cell (the key of OdDay.Cells unpacked).</summary>
    public struct OdKey
    {
        public int Slice, Cls, Purpose, OType, DType, Origin, Dest, Line;

        // slice 4 bits | class 4 | purpose 6 | origin type 6 | destination type 6 | origin zone 12 | destination zone 12 | line 14  = 64 bits
        public ulong Pack()
        {
            return (ulong)(uint)Slice | ((ulong)(uint)Cls << 4) | ((ulong)(uint)Purpose << 8) | ((ulong)(uint)OType << 14) | ((ulong)(uint)DType << 20) |
                   ((ulong)(uint)Origin << 26) | ((ulong)(uint)Dest << 38) | ((ulong)(uint)Line << 50);
        }

        public static OdKey Unpack(ulong k)
        {
            return new OdKey
            {
                Slice = (int)(k & 0xF),
                Cls = (int)((k >> 4) & 0xF),
                Purpose = (int)((k >> 8) & 0x3F),
                OType = (int)((k >> 14) & 0x3F),
                DType = (int)((k >> 20) & 0x3F),
                Origin = (int)((k >> 26) & 0xFFF),
                Dest = (int)((k >> 38) & 0xFFF),
                Line = (int)((k >> 50) & 0x3FFF),
            };
        }
    }

    /// <summary>
    /// The set of trip identities of one game day (the dedupe set). A plain open-addressing table of 64-bit values, split into 64 shards by the top bits of the mixed hash: about 12 bytes per
    /// identity (measured: a HashSet&lt;long&gt; needs about 22) and, because each shard grows on its own, no single insert ever copies more than 1/64 of the set (a 6 M identity set grows by
    /// about 0.2 ms steps instead of one 50 ms stall inside a tick). Cleared at the day rollover by dropping the tables (a cleared HashSet keeps its capacity for ever).
    /// </summary>
    public sealed class OdIdSet
    {
        private const int ShardBits = 6;
        private const int Shards = 1 << ShardBits;
        private readonly ulong[][] _t = new ulong[Shards][];
        private readonly int[] _n = new int[Shards];
        private bool _hasZero;
        private int _count;

        public int Count => _count;

        /// <summary>Bytes held by the tables.</summary>
        public long Bytes
        {
            get
            {
                long b = 0;
                foreach (ulong[] t in _t)
                    if (t != null) b += (long)t.Length * 8;
                return b;
            }
        }

        /// <summary>Slots of the largest shard (the most one insert can ever copy when that shard grows).</summary>
        public int LargestShardSlots
        {
            get
            {
                int m = 0;
                foreach (ulong[] t in _t)
                    if (t != null && t.Length > m) m = t.Length;
                return m;
            }
        }

        internal static ulong Mix(ulong x)
        {
            x ^= x >> 33;
            x *= 0xff51afd7ed558ccdUL;
            x ^= x >> 33;
            x *= 0xc4ceb9fe1a85ec53UL;
            x ^= x >> 33;
            return x;
        }

        public bool Contains(long id)
        {
            ulong v = (ulong)id;
            if (v == 0)
                return _hasZero;
            ulong h = Mix(v);
            ulong[] t = _t[(int)(h >> (64 - ShardBits))];
            if (t == null)
                return false;
            int mask = t.Length - 1;
            for (int i = (int)(h & (ulong)mask); ; i = (i + 1) & mask)
            {
                ulong e = t[i];
                if (e == 0)
                    return false;
                if (e == v)
                    return true;
            }
        }

        /// <summary>Adds the identity; false when it was already there.</summary>
        public bool Add(long id)
        {
            ulong v = (ulong)id;
            if (v == 0)
            {
                if (_hasZero)
                    return false;
                _hasZero = true;
                _count++;
                return true;
            }
            ulong h = Mix(v);
            int s = (int)(h >> (64 - ShardBits));
            ulong[] t = _t[s] ?? (_t[s] = new ulong[16]);
            int mask = t.Length - 1;
            int i = (int)(h & (ulong)mask);
            while (true)
            {
                ulong e = t[i];
                if (e == 0)
                    break;
                if (e == v)
                    return false;
                i = (i + 1) & mask;
            }
            t[i] = v;
            _count++;
            if (++_n[s] * 10 > t.Length * 7)
                Grow(s);
            return true;
        }

        private void Grow(int s)
        {
            ulong[] old = _t[s];
            var t = new ulong[old.Length * 2];
            int mask = t.Length - 1;
            foreach (ulong v in old)
            {
                if (v == 0)
                    continue;
                int i = (int)(Mix(v) & (ulong)mask);
                while (t[i] != 0)
                    i = (i + 1) & mask;
                t[i] = v;
            }
            _t[s] = t;
        }

        /// <summary>Empties the set and gives the memory back.</summary>
        public void Clear()
        {
            for (int s = 0; s < Shards; s++)
            {
                _t[s] = null;
                _n[s] = 0;
            }
            _hasZero = false;
            _count = 0;
        }
    }

    /// <summary>
    /// The cells of one day: key -> counts. 32 plain dictionaries picked by a mix of the key, so that when the table grows only one shard rehashes (1/32 of the cells: a few hundred
    /// microseconds for a 500,000 cell day instead of one 10 ms stall inside a tick). Same surface as the Dictionary it replaces (Count, TryGetValue, indexer, enumeration).
    /// </summary>
    public sealed class OdCellTable : IEnumerable<KeyValuePair<ulong, OdCell>>
    {
        private const int ShardBits = 5;
        private const int Shards = 1 << ShardBits;
        private readonly Dictionary<ulong, OdCell>[] _d = new Dictionary<ulong, OdCell>[Shards];

        public OdCellTable(int capacity = 0)
        {
            int per = capacity > 0 ? capacity / Shards + 1 : 0;
            for (int i = 0; i < Shards; i++)
                _d[i] = per > 0 ? new Dictionary<ulong, OdCell>(per) : new Dictionary<ulong, OdCell>();
        }

        private Dictionary<ulong, OdCell> Shard(ulong key)
        {
            ulong x = key * 0x9E3779B97F4A7C15UL;
            return _d[(int)(x >> (64 - ShardBits))];
        }

        public int Count
        {
            get
            {
                int n = 0;
                foreach (Dictionary<ulong, OdCell> d in _d)
                    n += d.Count;
                return n;
            }
        }

        public bool TryGetValue(ulong key, out OdCell cell) => Shard(key).TryGetValue(key, out cell);

        public bool ContainsKey(ulong key) => Shard(key).ContainsKey(key);

        public OdCell this[ulong key]
        {
            get => Shard(key)[key];
            set => Shard(key)[key] = value;
        }

        /// <summary>Copies every key and cell into the two arrays (sized Count): the snapshot a flush takes on the game thread.</summary>
        public void CopyTo(ulong[] keys, OdCell[] vals)
        {
            int i = 0;
            foreach (Dictionary<ulong, OdCell> d in _d)
                foreach (KeyValuePair<ulong, OdCell> kv in d)
                {
                    keys[i] = kv.Key;
                    vals[i] = kv.Value;
                    i++;
                }
        }

        public IEnumerator<KeyValuePair<ulong, OdCell>> GetEnumerator()
        {
            foreach (Dictionary<ulong, OdCell> d in _d)
                foreach (KeyValuePair<ulong, OdCell> kv in d)
                    yield return kv;
        }

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    /// <summary>Counts of one game day: the cells, the string tables and the zone positions. Not thread safe (the game thread owns it; the writer thread gets a snapshot).</summary>
    public sealed class OdDay
    {
        public const int MaxZones = 4095, MaxPurposes = 63, MaxTypes = 63, MaxLines = 16383;
        public const int DefaultMaxCells = 400000;
        /// <summary>The most trip identities one day's dedupe set holds (about 120 MB). Past it a new trip is dropped (counted in Dropped) instead of growing the set without bound.</summary>
        public const int MaxSeen = 8000000;

        public int Day;
        /// <summary>The timeline (branch) of the city this day belongs to; 1 = the first (see OdCities.cs).</summary>
        public int Branch = 1;
        public bool Closed;
        public readonly OdTable Zones = new OdTable(MaxZones);
        public readonly OdTable Purposes = new OdTable(MaxPurposes);
        public readonly OdTable Types = new OdTable(MaxTypes);
        public readonly OdTable Lines = new OdTable(MaxLines);
        public readonly OdCellTable Cells;
        public OdIdSet Seen = new OdIdSet();                           // trip identities of this day, never persisted
        public Dictionary<long, PendingCount> PendingCounts = new Dictionary<long, PendingCount>();   // trips counted while route-pending: moved to their final cell when the route exists

        public struct PendingCount { public ulong Key; public double Weight; public int Pax; public int Cls; }
        public readonly List<int> ZoneKind = new List<int>();          // 0 district, 1 cell, 2 outside, 3 other
        public readonly List<double> ZoneSumX = new List<double>(), ZoneSumZ = new List<double>();
        public readonly List<int> ZoneObs = new List<int>();
        public readonly List<double> ZonePolyX = new List<double>(), ZonePolyZ = new List<double>();   // NaN without an outline
        public long Trips;
        public double Est;
        public long Dropped;
        public int Cycles;
        public long FirstFrame = -1, LastFrame = -1;
        public int IntervalMin;
        public int MaxCells = DefaultMaxCells;
        public string[] RecordedClasses = new string[0];
        public readonly long[] ClsSeen = new long[OdConst.AllClasses.Length];       // movers of the class seen over all cycles of the day (whole days of cycles)
        public readonly long[] ClsCounted = new long[OdConst.AllClasses.Length];    // unique trips counted
        public readonly double[] ClsEst = new double[OdConst.AllClasses.Length];    // expansion estimate of all trips of the class
        public readonly long[] ClsNoDuration = new long[OdConst.AllClasses.Length];
        public readonly int[] SliceCycles = new int[OdConst.Slices];
        public long LastUse;
        public bool Dirty;
        public bool FromDisk;

        /// <summary>cellCapacity pre-sizes the cell table (a day as big as the last one grows no table inside a tick).</summary>
        public OdDay(int day, int cellCapacity = 0)
        {
            Cells = new OdCellTable(cellCapacity);
            Day = day;
            Zones.Id(OdConst.Unknown);              // zone 0 is always "?" so a missing id is harmless
            ZoneKind.Add(3); ZoneSumX.Add(0); ZoneSumZ.Add(0); ZoneObs.Add(0); ZonePolyX.Add(double.NaN); ZonePolyZ.Add(double.NaN);
            Purposes.Id("unknown");
            Types.Id(OdConst.Unknown);
            Lines.Id(string.Empty);                  // line 0 is "no transit line"
        }

        public int CellCount => Cells.Count;

        /// <summary>The identities (dedupe set, pending counts) are only valid for the day in progress: drops them AND their memory (a cleared set would keep its capacity).</summary>
        public void ReleaseIdentity()
        {
            Seen = new OdIdSet();
            PendingCounts = new Dictionary<long, PendingCount>();
        }

        private int[] _purposeGroup, _typeAxis;

        /// <summary>Index into OdConst.PurposeGroups of every purpose id of this day.</summary>
        public int[] PurposeGroupIdx()
        {
            if (_purposeGroup == null || _purposeGroup.Length != Purposes.Count)
            {
                _purposeGroup = new int[Purposes.Count];
                for (int i = 0; i < _purposeGroup.Length; i++)
                    _purposeGroup[i] = Math.Max(0, Array.IndexOf(OdConst.PurposeGroups, OdConst.PurposeGroup(Purposes.Names[i])));
            }
            return _purposeGroup;
        }

        /// <summary>Index into OdConst.TypeAxes of every typology id of this day.</summary>
        public int[] TypeAxisIdx()
        {
            if (_typeAxis == null || _typeAxis.Length != Types.Count)
            {
                _typeAxis = new int[Types.Count];
                for (int i = 0; i < _typeAxis.Length; i++)
                    _typeAxis[i] = OdConst.TypeAxisOf(Types.Names[i]);
            }
            return _typeAxis;
        }

        public int ZoneId(string name, bool createIfNew)
        {
            if (string.IsNullOrEmpty(name))
                name = OdConst.Unknown;
            int id = Zones.Find(name);
            if (id >= 0 || !createIfNew)
                return id >= 0 ? id : 0;
            id = Zones.Id(name);
            if (id < 0)
                return 0;
            ZoneKind.Add(name == OdConst.Outside ? 2 : OdZoneMap.IsCell(name) ? 1 : 0);
            ZoneSumX.Add(0); ZoneSumZ.Add(0); ZoneObs.Add(0); ZonePolyX.Add(double.NaN); ZonePolyZ.Add(double.NaN);
            return id;
        }

        public void NotePosition(int zone, bool has, float x, float z)
        {
            if (!has || zone <= 0 || zone >= ZoneObs.Count)
                return;
            ZoneSumX[zone] += x;
            ZoneSumZ[zone] += z;
            ZoneObs[zone]++;
        }

        public void SetPolygonCentre(string name, double x, double z)
        {
            int id = ZoneId(name, true);
            if (id > 0)
            {
                ZonePolyX[id] = x;
                ZonePolyZ[id] = z;
            }
        }

        /// <summary>The zone centre: the district outline's centroid, else the mean of the observed trip ends, else NaN.</summary>
        public bool ZoneCentre(int id, out double x, out double z)
        {
            x = z = 0;
            if (id <= 0 || id >= ZoneObs.Count)
                return false;
            if (!double.IsNaN(ZonePolyX[id]))
            {
                x = ZonePolyX[id];
                z = ZonePolyZ[id];
                return true;
            }
            if (ZoneKind[id] == 1 && OdZoneMap.TryCellCentre(Zones.Names[id], out x, out z))
                return true;
            if (ZoneObs[id] > 0)
            {
                x = ZoneSumX[id] / ZoneObs[id];
                z = ZoneSumZ[id] / ZoneObs[id];
                return true;
            }
            return false;
        }

        /// <summary>Adds an already aggregated cell (used by the parity fixtures of the self test and by tools that load counts from elsewhere); no dedupe.</summary>
        public void AddCell(string origin, string dest, string cls, string purpose, string originType, string destType, string line, int slice, int n, int pax, double est)
        {
            int c = OdConst.ClassIndex(cls);
            var key = new OdKey
            {
                Slice = slice, Cls = c < 0 ? OdConst.AllClasses.Length - 1 : c, Purpose = Math.Max(0, Purposes.Id(purpose ?? "unknown")), OType = Math.Max(0, Types.Id(originType ?? OdConst.Unknown)),
                DType = Math.Max(0, Types.Id(destType ?? OdConst.Unknown)), Origin = ZoneId(origin, true), Dest = ZoneId(dest, true), Line = string.IsNullOrEmpty(line) ? 0 : Math.Max(0, Lines.Id(line)),
            };
            ulong packed = key.Pack();
            Cells.TryGetValue(packed, out OdCell cell);
            cell.N += n;
            cell.Pax += pax;
            cell.Est += (float)est;
            Cells[packed] = cell;
            Trips += n;
            Est += est;
            ClsCounted[key.Cls] += n;
            ClsEst[key.Cls] += est;
            Dirty = true;
        }

        /// <summary>Counts one trip (once per day per identity). Returns false for a duplicate or when the cell budget is exhausted.</summary>
        public bool Add(ref OdTrip t, int slice, double weight)
        {
            bool upgrade = false;
            if (!t.Pending && PendingCounts.TryGetValue(t.Id, out PendingCount pc))
            {
                // the trip was counted while its route was pending: take that count back and count it again with the route's data (line, typologies)
                PendingCounts.Remove(t.Id);
                if (Cells.TryGetValue(pc.Key, out OdCell oc))
                {
                    oc.N--; oc.Pax -= pc.Pax; oc.Est -= (float)pc.Weight;
                    Cells[pc.Key] = oc;
                }
                Trips--; Est -= pc.Weight; ClsCounted[pc.Cls]--; ClsEst[pc.Cls] -= pc.Weight;
                upgrade = true;
            }
            else if (Seen.Count >= MaxSeen)
            {
                if (!Seen.Contains(t.Id))
                    Dropped++;                  // the set is full: count what is lost, never grow without bound
                return false;
            }
            else if (!Seen.Add(t.Id))
                return false;
            int cls = OdConst.ClassIndex(t.Class);
            if (cls < 0)
                cls = OdConst.AllClasses.Length - 1;
            var key = new OdKey
            {
                Slice = slice,
                Cls = cls,
                Purpose = Math.Max(0, Purposes.Id(t.Purpose ?? "unknown")),
                OType = Math.Max(0, Types.Id(t.OriginType ?? OdConst.Unknown)),
                DType = Math.Max(0, Types.Id(t.DestType ?? OdConst.Unknown)),
                Origin = ZoneId(t.OriginZone, true),
                Dest = ZoneId(t.DestZone, true),
                Line = 0,
            };
            if (!string.IsNullOrEmpty(t.Line))
            {
                int lid = Lines.Id(t.Line);
                key.Line = lid < 0 ? 0 : lid;
            }
            ulong packed = key.Pack();
            if (!Cells.TryGetValue(packed, out OdCell c))
            {
                if (Cells.Count >= MaxCells)
                {
                    // coarsen: drop the typologies and the line so that the count still lands somewhere
                    key.OType = 0; key.DType = 0; key.Line = 0;
                    packed = key.Pack();
                    if (!Cells.TryGetValue(packed, out c) && Cells.Count >= MaxCells + MaxCells / 4)
                    {
                        Dropped++;
                        return false;
                    }
                }
            }
            c.N++;
            c.Pax += t.Pax;
            c.Est += (float)weight;
            Cells[packed] = c;
            NotePosition(key.Origin, t.HasOriginPos, t.OriginX, t.OriginZ);
            NotePosition(key.Dest, t.HasDestPos, t.DestX, t.DestZ);
            Trips++;
            Est += weight;
            ClsCounted[cls]++;
            ClsEst[cls] += weight;
            if (t.Pending)
                PendingCounts[t.Id] = new PendingCount { Key = packed, Weight = weight, Pax = t.Pax, Cls = cls };
            Dirty = true;
            return !upgrade;
        }
    }

    /// <summary>Summary of a day file (the header) without loading the cells.</summary>
    public sealed class OdDayInfo
    {
        public int Day;
        public int Branch = 1;
        public long Trips;
        public double Est;
        public int Cycles, Cells, Zones, IntervalMin;
        public bool Closed;
        public long FirstFrame, LastFrame, Bytes;
        public string[] Classes = new string[0];
        public long[] ClsCounted = new long[OdConst.AllClasses.Length];
        public double[] ClsEst = new double[OdConst.AllClasses.Length];
        public bool InMemory;

        public static OdDayInfo Of(OdDay d)
        {
            var i = new OdDayInfo
            {
                Day = d.Day, Branch = d.Branch, Trips = d.Trips, Est = d.Est, Cycles = d.Cycles, Cells = d.Cells.Count, Zones = d.Zones.Count - 1, IntervalMin = d.IntervalMin,
                Closed = d.Closed, FirstFrame = d.FirstFrame, LastFrame = d.LastFrame, Classes = d.RecordedClasses,
            };
            Array.Copy(d.ClsCounted, i.ClsCounted, i.ClsCounted.Length);
            Array.Copy(d.ClsEst, i.ClsEst, i.ClsEst.Length);
            return i;
        }
    }

    /// <summary>Summary of one timeline (branch) of the city, for od_days.</summary>
    public sealed class OdBranchInfo
    {
        public int Id, Parent, ForkDay, Days, FirstDay = -1, LastDay = -1;
        public string Created;
        public bool Active, Viewed;
        public long Trips, Bytes, FirstFrame = -1, LastFrame = -1;
    }

    /// <summary>
    /// The day files of ONE city (a folder): od_day_NNNNNN.jsonl.gz for branch 1, od_day_NNNNNN.bK.jsonl.gz for branch K >= 2. Line 1 is the header (tables, zone positions, class tallies),
    /// every other line is one cell [slice,class,origin,destination,purpose,originType,destType,line,n,pax,est]. Written atomically (temp file, then replace) on a worker thread; the index is
    /// rebuilt from the file headers at Bind / ScanIndex. The store is re-pointable (Bind) so the one OdService can follow the loaded city; with a null directory it lives in memory only.
    /// Reads see ONE timeline: the viewed branch (default: the branch being recorded into) plus its ancestors' days below their fork days, so two timelines never mix.
    /// </summary>
    public sealed class OdStore
    {
        public const string Prefix = "od_day_";
        public const string Suffix = ".jsonl.gz";
        /// <summary>A frame this far below the last recorded frame still counts as the same timeline (pause / rounding noise).</summary>
        public const long BranchToleranceFrames = 64;

        private string _dir;
        private readonly object _lock = new object();
        private readonly Dictionary<long, OdDay> _mem = new Dictionary<long, OdDay>();
        private readonly Dictionary<long, OdDayInfo> _info = new Dictionary<long, OdDayInfo>();
        private readonly HashSet<long> _forgotten = new HashSet<long>();     // pruned or cleared days: a write that was still queued must not bring the file back
        private long _use;
        private int _writesInFlight;

        /// <summary>city.json of the bound folder (identity, seen times, branches). Memory only without a directory.</summary>
        public OdCityMeta Meta = new OdCityMeta();
        /// <summary>The branch reads show; 0 (default) = the branch being recorded into.</summary>
        public int ViewBranch;
        /// <summary>The clock for city.json stamps (UTC).</summary>
        public Func<DateTime> Now = () => DateTime.UtcNow;

        public string Directory => _dir;
        public string LastIoError { get; private set; }
        public long LastWriteMs { get; private set; }
        public long LastWriteBytes { get; private set; }
        public int Writes { get; private set; }
        public int MemoryDays = OdConst.DefaultMemoryDays;
        /// <summary>Cell table size for a day created from now on (the recorder sets it from the last day's cells, so a big city does not rehash inside a tick).</summary>
        public int CellCapacityHint;
        /// <summary>Game-thread time of the last snapshot copy (the part of a flush that runs inside a tick), ms.</summary>
        public double LastSnapshotMs { get; private set; }

        public OdStore(string dir)
        {
            _dir = dir;
        }

        public bool HasDisk => !string.IsNullOrEmpty(_dir);

        private static long K(int branch, int day) => ((long)branch << 32) | (uint)day;
        private static int BranchOf(long k) => (int)(k >> 32);
        private static int DayOf(long k) => unchecked((int)(k & 0xFFFFFFFFL));

        public static string FileName(int day) => FileName(1, day);

        public static string FileName(int branch, int day) =>
            Prefix + day.ToString("D6", CultureInfo.InvariantCulture) + (branch > 1 ? ".b" + branch.ToString(CultureInfo.InvariantCulture) : string.Empty) + Suffix;

        /// <summary>od_day_000010.jsonl.gz (branch 1) or od_day_000010.b2.jsonl.gz (branch 2).</summary>
        public static bool TryParseFileName(string name, out int branch, out int day)
        {
            branch = 1;
            day = 0;
            if (name == null || !name.StartsWith(Prefix, StringComparison.Ordinal) || !name.EndsWith(Suffix, StringComparison.Ordinal) || name.Length <= Prefix.Length + Suffix.Length)
                return false;
            string mid = name.Substring(Prefix.Length, name.Length - Prefix.Length - Suffix.Length);
            int dot = mid.IndexOf('.');
            if (dot >= 0)
            {
                string bs = mid.Substring(dot + 1);
                if (bs.Length < 2 || bs[0] != 'b' || !int.TryParse(bs.Substring(1), NumberStyles.None, CultureInfo.InvariantCulture, out branch) || branch < 2)
                    return false;
                mid = mid.Substring(0, dot);
            }
            return int.TryParse(mid, NumberStyles.Integer, CultureInfo.InvariantCulture, out day);
        }

        private string PathOf(string dir, int branch, int day) => System.IO.Path.Combine(dir, FileName(branch, day));

        private string Stamp() => OdCities.Stamp(Now());

        // ---------------------------------------------------------------- binding to a city folder ----

        /// <summary>Re-points the store at another city's folder (null = nowhere: memory only, empty). Memory copies are dropped: flush the day in progress first. A write still running for the old folder finishes there.</summary>
        public void Bind(string dir)
        {
            lock (_lock)
            {
                _dir = dir;
                _mem.Clear();
                _info.Clear();
                _forgotten.Clear();
                Meta = new OdCityMeta();
                ViewBranch = 0;
                LastIoError = null;
            }
            if (HasDisk)
            {
                try { System.IO.Directory.CreateDirectory(dir); } catch (Exception ex) { LastIoError = "create " + dir + ": " + ex.Message; }
                ScanIndex();
            }
        }

        public void SaveMeta()
        {
            if (!HasDisk)
                return;
            string err = Meta.Write(_dir);
            if (err != null)
                LastIoError = err;
        }

        /// <summary>Waits until the queued writes have finished (at most ms). True when none is in flight.</summary>
        public bool WaitForWrites(int ms)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (WriteInFlight && sw.ElapsedMilliseconds < ms)
                Thread.Sleep(5);
            return !WriteInFlight;
        }

        // ---------------------------------------------------------------- index ----

        /// <summary>Reads city.json and the header of every day file (cheap) and removes leftover temp files.</summary>
        public void ScanIndex()
        {
            if (!HasDisk || !System.IO.Directory.Exists(_dir))
                return;
            try
            {
                OdCityMeta m = OdCityMeta.Read(_dir);
                if (m != null)
                    Meta = m;
                foreach (string tmp in System.IO.Directory.GetFiles(_dir, Prefix + "*.tmp"))
                {
                    try { File.Delete(tmp); } catch (IOException) { }
                }
                foreach (string f in System.IO.Directory.GetFiles(_dir, Prefix + "*" + Suffix))
                {
                    string name = System.IO.Path.GetFileName(f);
                    if (!TryParseFileName(name, out int branch, out int day))
                        continue;
                    try
                    {
                        OdDayInfo info = ReadHeader(f, day, branch);
                        if (info != null)
                            lock (_lock)
                                _info[K(branch, day)] = info;
                    }
                    catch (Exception ex)
                    {
                        LastIoError = "header of " + name + ": " + ex.Message;
                    }
                }
                ReconcileBranches();
            }
            catch (Exception ex)
            {
                LastIoError = "scan " + _dir + ": " + ex.Message;
            }
        }

        // branches found as files but missing from city.json (a lost or old city.json) get an entry: parent = the next lower branch, fork = its first day
        private void ReconcileBranches()
        {
            bool changed = false;
            lock (_lock)
            {
                IList<OdBranch> all = OdCities.SynthesizeBranches(Meta.Branches, EntriesLocked());
                foreach (OdBranch b in all)
                    if (Meta.Find(b.Id) == null)
                    {
                        Meta.Branches.Add(b);
                        changed = true;
                    }
                if (Meta.ActiveBranch <= 0 || Meta.Find(Meta.ActiveBranch) == null)
                {
                    int best = 0;
                    foreach (long k in _info.Keys)
                        best = Math.Max(best, BranchOf(k));
                    if (best > 0)
                    {
                        Meta.ActiveBranch = best;
                        changed = true;
                    }
                }
            }
            if (changed)
                SaveMeta();
        }

        private List<OdFileEntry> EntriesLocked()
        {
            var list = new List<OdFileEntry>();
            var seen = new HashSet<long>();
            foreach (KeyValuePair<long, OdDayInfo> kv in _info)
            {
                seen.Add(kv.Key);
                list.Add(new OdFileEntry { City = Meta.Key, Branch = BranchOf(kv.Key), Day = DayOf(kv.Key), Bytes = kv.Value.Bytes });
            }
            foreach (long k in _mem.Keys)
                if (!seen.Contains(k))
                    list.Add(new OdFileEntry { City = Meta.Key, Branch = BranchOf(k), Day = DayOf(k), Bytes = 0 });
            return list;
        }

        // ---------------------------------------------------------------- branches ----

        /// <summary>The branch new data is written to (the active one; 1 for a city without data).</summary>
        public int WriteBranch => Meta.ActiveBranch > 0 ? Meta.ActiveBranch : 1;

        /// <summary>The branch the reads show.</summary>
        public int EffectiveViewBranch
        {
            get
            {
                lock (_lock)
                    return ViewBranch > 0 && Meta.Find(ViewBranch) != null ? ViewBranch : WriteBranch;
            }
        }

        private void EnsureBranchMeta(int branch, int day)
        {
            bool added = false;
            lock (_lock)
            {
                if (Meta.Find(branch) == null)
                {
                    int parent = 0;
                    foreach (OdBranch b in Meta.Branches)
                        if (b.Id < branch && b.Id > parent) parent = b.Id;
                    Meta.Branches.Add(new OdBranch { Id = branch, Parent = parent, ForkDay = day, Created = Stamp() });
                    added = true;
                }
                if (Meta.ActiveBranch <= 0)
                {
                    Meta.ActiveBranch = branch;
                    added = true;
                }
            }
            if (added)
                SaveMeta();
        }

        private long LastFrameOfLocked(int branch)
        {
            long last = -1;
            foreach (KeyValuePair<long, OdDayInfo> kv in _info)
                if (BranchOf(kv.Key) == branch && kv.Value.LastFrame > last)
                    last = kv.Value.LastFrame;
            foreach (KeyValuePair<long, OdDay> kv in _mem)
                if (BranchOf(kv.Key) == branch && kv.Value.LastFrame > last)
                    last = kv.Value.LastFrame;
            return last;
        }

        /// <summary>
        /// Decides which timeline a recorder that is about to record at (frame, day) writes to, and makes it the active one. The frame goes forward inside one timeline, so the
        /// timeline to continue is the one whose last recorded frame is the greatest that is not ahead of the current frame. When every timeline already reached a later frame, an
        /// older save was loaded (time went back): a NEW branch is started (parent = the previous active branch, fork day = day) instead of mixing into the old files.
        /// </summary>
        public int ChooseWriteBranch(long frame, int day, out bool created)
        {
            created = false;
            lock (_lock)
            {
                var ids = new SortedSet<int>();
                foreach (long k in _info.Keys) ids.Add(BranchOf(k));
                foreach (long k in _mem.Keys) ids.Add(BranchOf(k));
                int chosen;
                if (ids.Count == 0)
                {
                    // nothing recorded yet: the first timeline
                    Meta.Branches.Clear();
                    Meta.Branches.Add(new OdBranch { Id = 1, Parent = 0, ForkDay = day, Created = Stamp() });
                    chosen = 1;
                }
                else
                {
                    int best = -1;
                    long bestLast = long.MinValue;
                    foreach (int id in ids)
                    {
                        long last = LastFrameOfLocked(id);
                        if (last <= frame + BranchToleranceFrames && (best < 0 || last > bestLast || (last == bestLast && id > best)))
                        {
                            best = id;
                            bestLast = last;
                        }
                    }
                    if (best > 0)
                    {
                        chosen = best;
                        if (Meta.Find(best) == null)
                            Meta.Branches.Add(new OdBranch { Id = best, Parent = 0, ForkDay = day, Created = Stamp() });
                    }
                    else
                    {
                        int max = 0;
                        foreach (int id in ids) max = Math.Max(max, id);
                        foreach (OdBranch b in Meta.Branches) max = Math.Max(max, b.Id);
                        chosen = max + 1;
                        int parent = ids.Contains(Meta.ActiveBranch) ? Meta.ActiveBranch : ids.Max;
                        Meta.Branches.Add(new OdBranch { Id = chosen, Parent = parent, ForkDay = day, Created = Stamp() });
                        created = true;
                    }
                }
                if (Meta.ActiveBranch != chosen || created)
                {
                    Meta.ActiveBranch = chosen;
                    SaveMeta();
                }
                return chosen;
            }
        }

        /// <summary>The timelines of the city.</summary>
        public List<OdBranchInfo> Branches()
        {
            var list = new List<OdBranchInfo>();
            lock (_lock)
            {
                int view = ViewBranch > 0 && Meta.Find(ViewBranch) != null ? ViewBranch : WriteBranch;
                var ids = new SortedSet<int>();
                foreach (OdBranch b in Meta.Branches) ids.Add(b.Id);
                foreach (long k in _info.Keys) ids.Add(BranchOf(k));
                foreach (long k in _mem.Keys) ids.Add(BranchOf(k));
                foreach (int id in ids)
                {
                    OdBranch m = Meta.Find(id);
                    var bi = new OdBranchInfo { Id = id, Parent = m != null ? m.Parent : 0, ForkDay = m != null ? m.ForkDay : 0, Created = m != null ? m.Created : null, Active = id == WriteBranch, Viewed = id == view };
                    var keys = new HashSet<long>();
                    foreach (long k in _info.Keys) if (BranchOf(k) == id) keys.Add(k);
                    foreach (long k in _mem.Keys) if (BranchOf(k) == id) keys.Add(k);
                    foreach (long k in keys)
                    {
                        int d = DayOf(k);
                        bi.Days++;
                        if (bi.FirstDay < 0 || d < bi.FirstDay) bi.FirstDay = d;
                        if (d > bi.LastDay) bi.LastDay = d;
                        OdDayInfo i = _info.TryGetValue(k, out OdDayInfo di) ? di : null;
                        OdDay od = _mem.TryGetValue(k, out OdDay md) ? md : null;
                        bi.Trips += od != null ? od.Trips : i.Trips;
                        if (i != null) bi.Bytes += i.Bytes;
                        long ff = od != null ? od.FirstFrame : i.FirstFrame, lf = od != null ? od.LastFrame : i.LastFrame;
                        if (ff >= 0 && (bi.FirstFrame < 0 || ff < bi.FirstFrame)) bi.FirstFrame = ff;
                        if (lf > bi.LastFrame) bi.LastFrame = lf;
                    }
                    list.Add(bi);
                }
            }
            return list;
        }

        // ---------------------------------------------------------------- the days of the viewed timeline ----

        private IEnumerable<KeyValuePair<int, int>> FilePairsLocked()
        {
            foreach (long k in _info.Keys)
                yield return new KeyValuePair<int, int>(BranchOf(k), DayOf(k));
            foreach (long k in _mem.Keys)
                if (!_info.ContainsKey(k))
                    yield return new KeyValuePair<int, int>(BranchOf(k), DayOf(k));
        }

        private Dictionary<int, int> ViewOwnersLocked()
        {
            int view = ViewBranch > 0 && Meta.Find(ViewBranch) != null ? ViewBranch : WriteBranch;
            return OdBranchChain.ViewDays(Meta.Branches, view, FilePairsLocked());
        }

        /// <summary>The recorded days of the viewed timeline, one entry per day number, ascending.</summary>
        public List<OdDayInfo> Days()
        {
            var list = new List<OdDayInfo>();
            lock (_lock)
            {
                Dictionary<int, int> owners = ViewOwnersLocked();
                var days = new List<int>(owners.Keys);
                days.Sort();
                foreach (int d in days)
                {
                    long k = K(owners[d], d);
                    OdDayInfo i;
                    if (_mem.TryGetValue(k, out OdDay od))
                    {
                        i = OdDayInfo.Of(od);
                        i.InMemory = true;
                        if (_info.TryGetValue(k, out OdDayInfo disk))
                            i.Bytes = disk.Bytes;
                    }
                    else
                    {
                        i = _info[k];
                    }
                    list.Add(i);
                }
            }
            return list;
        }

        public int LatestDay()
        {
            int best = int.MinValue;
            lock (_lock)
                foreach (int d in ViewOwnersLocked().Keys)
                    if (d > best) best = d;
            return best;
        }

        /// <summary>True when the viewed timeline has the day.</summary>
        public bool Has(int day)
        {
            lock (_lock)
                return ResolveBranchLocked(day) > 0;
        }

        /// <summary>True when this branch itself has a file or a memory copy of the day.</summary>
        public bool Has(int branch, int day)
        {
            lock (_lock)
                return _mem.ContainsKey(K(branch, day)) || _info.ContainsKey(K(branch, day));
        }

        private int ResolveBranchLocked(int day)
        {
            int view = ViewBranch > 0 && Meta.Find(ViewBranch) != null ? ViewBranch : WriteBranch;
            foreach (OdBranchChain.Link l in OdBranchChain.Build(Meta.Branches, view))
                if (day < l.Limit && (_mem.ContainsKey(K(l.Branch, day)) || _info.ContainsKey(K(l.Branch, day))))
                    return l.Branch;
            return 0;
        }

        // ---------------------------------------------------------------- days in memory ----

        /// <summary>The day of the viewed timeline: from memory, else from its file; null when there is none. With create it is the WRITE branch's day (created when missing): what the recorder uses.</summary>
        public OdDay Get(int day, bool create)
        {
            if (create)
                return GetWrite(day);
            int b;
            lock (_lock)
                b = ResolveBranchLocked(day);
            return b == 0 ? null : Load(b, day, false);
        }

        /// <summary>The day in the branch being recorded into, created when it does not exist.</summary>
        public OdDay GetWrite(int day) => Load(WriteBranch, day, true);

        private OdDay Load(int branch, int day, bool create)
        {
            long key = K(branch, day);
            lock (_lock)
            {
                if (_mem.TryGetValue(key, out OdDay d))
                {
                    d.LastUse = ++_use;
                    return d;
                }
            }
            OdDay loaded = null;
            string dir = _dir;
            if (HasDisk && File.Exists(PathOf(dir, branch, day)))
            {
                try
                {
                    loaded = ReadDay(PathOf(dir, branch, day), day, branch);
                }
                catch (Exception ex)
                {
                    LastIoError = "load " + FileName(branch, day) + ": " + ex.Message;
                }
            }
            if (loaded == null && create)
            {
                loaded = new OdDay(day, CellCapacityHint) { Branch = branch };
                lock (_lock)
                    _forgotten.Remove(key);
                EnsureBranchMeta(branch, day);
            }
            if (loaded == null)
                return null;
            lock (_lock)
            {
                if (_mem.TryGetValue(key, out OdDay again))
                    return again;
                loaded.LastUse = ++_use;
                _mem[key] = loaded;
            }
            return loaded;
        }

        /// <summary>Drops closed days from memory beyond MemoryDays (keeping the one in use). They stay on disk.</summary>
        public void Evict(OdDay keep)
        {
            lock (_lock)
            {
                if (_mem.Count <= MemoryDays)
                    return;
                var order = new List<OdDay>(_mem.Values);
                order.Sort((a, b) => b.LastUse.CompareTo(a.LastUse));
                for (int i = MemoryDays; i < order.Count; i++)
                {
                    OdDay d = order[i];
                    long k = K(d.Branch, d.Day);
                    if (ReferenceEquals(d, keep) || d.Dirty || !HasDisk || !_info.ContainsKey(k))
                        continue;
                    _mem.Remove(k);
                }
            }
        }

        /// <summary>Deletes the day of the viewed timeline (its file and memory copy).</summary>
        public void ForgetDay(int day)
        {
            int b;
            lock (_lock)
                b = ResolveBranchLocked(day);
            if (b > 0)
                ForgetDay(b, day);
        }

        public void ForgetDay(int branch, int day)
        {
            long key = K(branch, day);
            string dir;
            lock (_lock)
            {
                _mem.Remove(key);
                _info.Remove(key);
                _forgotten.Add(key);
                dir = _dir;
            }
            if (HasDisk)
            {
                // taking the write lock waits for a write of this day that is already running; one that starts later sees _forgotten and does nothing
                lock (_writeLock)
                {
                    try { File.Delete(PathOf(dir, branch, day)); } catch (IOException ex) { LastIoError = "delete " + FileName(branch, day) + ": " + ex.Message; }
                }
            }
        }

        /// <summary>Deletes every day of every timeline of this city and forgets the branches.</summary>
        public void ForgetAll()
        {
            var keys = new List<long>();
            lock (_lock)
            {
                keys.AddRange(_mem.Keys);
                foreach (long k in _info.Keys)
                    if (!keys.Contains(k)) keys.Add(k);
            }
            foreach (long k in keys)
                ForgetDay(BranchOf(k), DayOf(k));
            lock (_lock)
            {
                Meta.Branches.Clear();
                Meta.ActiveBranch = 0;
                ViewBranch = 0;
            }
            SaveMeta();
        }

        // ---------------------------------------------------------------- retention ----

        /// <summary>keep_days of this city: deletes the day files (and memory copies) older than the newest keepDays days of the active timeline. Returns the number removed.</summary>
        public int Prune(int keepDays)
        {
            List<OdFileEntry> files;
            List<OdBranch> branches;
            int active;
            lock (_lock)
            {
                files = EntriesLocked();
                branches = new List<OdBranch>(Meta.Branches);
                active = WriteBranch;
            }
            List<OdFileEntry> plan = OdRetention.PlanKeepDays(files, branches, active, keepDays);
            foreach (OdFileEntry f in plan)
                ForgetDay(f.Branch, f.Day);
            return plan.Count;
        }

        // ---------------------------------------------------------------- writing ----

        private sealed class Snapshot
        {
            public string Dir;
            public string City;
            public int Day, Branch;
            public bool Closed;
            public string HeaderJson;
            public ulong[] Keys;
            public OdCell[] Vals;
        }

        private Snapshot TakeSnapshot(OdDay d)
        {
            int n = d.Cells.Count;
            var s = new Snapshot { Dir = _dir, City = Meta.Key, Day = d.Day, Branch = d.Branch, Closed = d.Closed, Keys = new ulong[n], Vals = new OdCell[n] };
            d.Cells.CopyTo(s.Keys, s.Vals);
            s.HeaderJson = HeaderJson(d, s.City);
            return s;
        }

        private static string HeaderJson(OdDay d, string city)
        {
            var w = new OdJsonWriter();
            w.Obj();
            w.P("v", OdConst.FormatVersion).P("city", city ?? string.Empty).P("branch", d.Branch).P("day", d.Day).P("closed", d.Closed).P("trips", d.Trips).P("est", d.Est, 2).P("cycles", d.Cycles)
                .P("cells", d.Cells.Count).P("dropped", d.Dropped).P("first_frame", d.FirstFrame).P("last_frame", d.LastFrame).P("interval_min", d.IntervalMin)
                .P("slice_hours", OdConst.SliceHours);
            w.Key("classes").Arr();
            foreach (string c in d.RecordedClasses) w.Str(c);
            w.EndArr();
            w.Key("zones").Arr();
            for (int i = 0; i < d.Zones.Count; i++)
            {
                w.Obj().P("n", d.Zones.Names[i]).P("k", d.ZoneKind[i]).P("c", d.ZoneObs[i]);
                w.Key("mx").Num(d.ZoneObs[i] > 0 ? d.ZoneSumX[i] / d.ZoneObs[i] : double.NaN, 1);
                w.Key("mz").Num(d.ZoneObs[i] > 0 ? d.ZoneSumZ[i] / d.ZoneObs[i] : double.NaN, 1);
                w.Key("px").Num(d.ZonePolyX[i], 1);
                w.Key("pz").Num(d.ZonePolyZ[i], 1);
                w.EndObj();
            }
            w.EndArr();
            w.Key("purposes").Arr();
            foreach (string s in d.Purposes.Names) w.Str(s);
            w.EndArr();
            w.Key("types").Arr();
            foreach (string s in d.Types.Names) w.Str(s);
            w.EndArr();
            w.Key("lines").Arr();
            foreach (string s in d.Lines.Names) w.Str(s);
            w.EndArr();
            w.Key("cls_seen").Arr();
            foreach (long v in d.ClsSeen) w.Int(v);
            w.EndArr();
            w.Key("cls_counted").Arr();
            foreach (long v in d.ClsCounted) w.Int(v);
            w.EndArr();
            w.Key("cls_est").Arr();
            foreach (double v in d.ClsEst) w.Num(v, 2);
            w.EndArr();
            w.Key("cls_no_duration").Arr();
            foreach (long v in d.ClsNoDuration) w.Int(v);
            w.EndArr();
            w.Key("slice_cycles").Arr();
            foreach (int v in d.SliceCycles) w.Int(v);
            w.EndArr();
            w.EndObj();
            return w.ToString();
        }

        /// <summary>Writes the day. async = on a worker thread (the cells are copied first); otherwise before returning.</summary>
        public void Save(OdDay d, bool async)
        {
            if (!HasDisk)
                return;
            var snapSw = System.Diagnostics.Stopwatch.StartNew();
            Snapshot s = TakeSnapshot(d);
            LastSnapshotMs = snapSw.Elapsed.TotalMilliseconds;
            d.Dirty = false;
            if (!async)
            {
                WriteSnapshot(s);
                return;
            }
            Interlocked.Increment(ref _writesInFlight);
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try { WriteSnapshot(s); }
                finally { Interlocked.Decrement(ref _writesInFlight); }
            });
        }

        public bool WriteInFlight => Volatile.Read(ref _writesInFlight) > 0;

        private readonly object _writeLock = new object();

        private void WriteSnapshot(Snapshot s)
        {
            lock (_writeLock)
            {
                long key = K(s.Branch, s.Day);
                lock (_lock)
                    if (s.Dir == _dir && _forgotten.Contains(key))
                        return;
                var sw = System.Diagnostics.Stopwatch.StartNew();
                string tmp = null;
                try
                {
                    System.IO.Directory.CreateDirectory(s.Dir);
                    string path = PathOf(s.Dir, s.Branch, s.Day);
                    tmp = path + ".tmp";
                    var sb = new StringBuilder(256);
                    using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
                    using (var gz = new GZipStream(fs, CompressionLevel.Optimal))
                    using (var sw2 = new StreamWriter(gz, new UTF8Encoding(false), 1 << 16))
                    {
                        sw2.Write(s.HeaderJson);
                        sw2.Write('\n');
                        for (int i = 0; i < s.Keys.Length; i++)
                        {
                            OdKey k = OdKey.Unpack(s.Keys[i]);
                            OdCell c = s.Vals[i];
                            sb.Length = 0;
                            sb.Append('[').Append(k.Slice).Append(',').Append(k.Cls).Append(',').Append(k.Origin).Append(',').Append(k.Dest).Append(',')
                                .Append(k.Purpose).Append(',').Append(k.OType).Append(',').Append(k.DType).Append(',').Append(k.Line).Append(',')
                                .Append(c.N).Append(',').Append(c.Pax).Append(',').Append(OdJsonWriter.FormatNumber(c.Est, 2)).Append("]\n");
                            sw2.Write(sb.ToString());
                        }
                    }
                    if (File.Exists(path))
                        File.Replace(tmp, path, null);
                    else
                        File.Move(tmp, path);
                    tmp = null;
                    long bytes = new FileInfo(path).Length;
                    LastWriteBytes = bytes;
                    LastWriteMs = sw.ElapsedMilliseconds;
                    Writes++;
                    LastIoError = null;
                    OdDayInfo info = ParseHeaderJson(s.HeaderJson, s.Day, s.Branch);
                    if (info != null)
                    {
                        info.Bytes = bytes;
                        lock (_lock)
                            if (s.Dir == _dir)
                                _info[key] = info;
                    }
                }
                catch (Exception ex)
                {
                    LastIoError = "write " + FileName(s.Branch, s.Day) + ": " + ex.GetType().Name + ": " + ex.Message;
                    if (tmp != null)
                    {
                        try { File.Delete(tmp); } catch (IOException) { }
                    }
                }
            }
        }

        // ---------------------------------------------------------------- reading ----

        private static OdDayInfo ParseHeaderJson(string json, int day, int branch)
        {
            object h = OdJsonReader.Parse(json);
            var info = new OdDayInfo
            {
                Day = OdJsonReader.I(OdJsonReader.Get(h, "day"), day),
                Branch = branch,
                Trips = OdJsonReader.L(OdJsonReader.Get(h, "trips")),
                Est = OdJsonReader.D(OdJsonReader.Get(h, "est")),
                Cycles = OdJsonReader.I(OdJsonReader.Get(h, "cycles")),
                Cells = OdJsonReader.I(OdJsonReader.Get(h, "cells")),
                IntervalMin = OdJsonReader.I(OdJsonReader.Get(h, "interval_min")),
                Closed = OdJsonReader.B(OdJsonReader.Get(h, "closed")),
                FirstFrame = OdJsonReader.L(OdJsonReader.Get(h, "first_frame"), -1),
                LastFrame = OdJsonReader.L(OdJsonReader.Get(h, "last_frame"), -1),
            };
            if (OdJsonReader.Get(h, "zones") is List<object> zl)
                info.Zones = Math.Max(0, zl.Count - 1);
            if (OdJsonReader.Get(h, "classes") is List<object> cl)
            {
                info.Classes = new string[cl.Count];
                for (int i = 0; i < cl.Count; i++)
                    info.Classes[i] = OdJsonReader.S(cl[i]) ?? string.Empty;
            }
            FillArr(OdJsonReader.Get(h, "cls_counted"), info.ClsCounted);
            FillArr(OdJsonReader.Get(h, "cls_est"), info.ClsEst);
            return info;
        }

        private static void FillArr(object o, long[] to)
        {
            if (o is List<object> l)
                for (int i = 0; i < to.Length && i < l.Count; i++)
                    to[i] = OdJsonReader.L(l[i]);
        }

        private static void FillArr(object o, double[] to)
        {
            if (o is List<object> l)
                for (int i = 0; i < to.Length && i < l.Count; i++)
                    to[i] = OdJsonReader.D(l[i]);
        }

        private static OdDayInfo ReadHeader(string path, int day, int branch)
        {
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var gz = new GZipStream(fs, CompressionMode.Decompress))
            using (var sr = new StreamReader(gz, Encoding.UTF8, false, 1 << 16))
            {
                string line = sr.ReadLine();
                if (line == null)
                    return null;
                OdDayInfo info = ParseHeaderJson(line, day, branch);
                info.Bytes = new FileInfo(path).Length;
                return info;
            }
        }

        private static OdDay ReadDay(string path, int day, int branch)
        {
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var gz = new GZipStream(fs, CompressionMode.Decompress))
            using (var sr = new StreamReader(gz, Encoding.UTF8, false, 1 << 16))
            {
                string line = sr.ReadLine();
                if (line == null)
                    throw new InvalidDataException("empty day file");
                object h = OdJsonReader.Parse(line);
                var d = new OdDay(OdJsonReader.I(OdJsonReader.Get(h, "day"), day)) { FromDisk = true, Branch = branch };
                d.Closed = OdJsonReader.B(OdJsonReader.Get(h, "closed"));
                d.Trips = OdJsonReader.L(OdJsonReader.Get(h, "trips"));
                d.Est = OdJsonReader.D(OdJsonReader.Get(h, "est"));
                d.Cycles = OdJsonReader.I(OdJsonReader.Get(h, "cycles"));
                d.Dropped = OdJsonReader.L(OdJsonReader.Get(h, "dropped"));
                d.FirstFrame = OdJsonReader.L(OdJsonReader.Get(h, "first_frame"), -1);
                d.LastFrame = OdJsonReader.L(OdJsonReader.Get(h, "last_frame"), -1);
                d.IntervalMin = OdJsonReader.I(OdJsonReader.Get(h, "interval_min"));
                if (OdJsonReader.Get(h, "classes") is List<object> cl)
                {
                    d.RecordedClasses = new string[cl.Count];
                    for (int i = 0; i < cl.Count; i++)
                        d.RecordedClasses[i] = OdJsonReader.S(cl[i]) ?? string.Empty;
                }
                FillArr(OdJsonReader.Get(h, "cls_seen"), d.ClsSeen);
                FillArr(OdJsonReader.Get(h, "cls_counted"), d.ClsCounted);
                FillArr(OdJsonReader.Get(h, "cls_est"), d.ClsEst);
                FillArr(OdJsonReader.Get(h, "cls_no_duration"), d.ClsNoDuration);
                if (OdJsonReader.Get(h, "slice_cycles") is List<object> sc)
                    for (int i = 0; i < d.SliceCycles.Length && i < sc.Count; i++)
                        d.SliceCycles[i] = OdJsonReader.I(sc[i]);

                // tables: the saved ids are reproduced exactly (zone 0 / purpose 0 / type 0 / line 0 already exist from the constructor)
                if (OdJsonReader.Get(h, "zones") is List<object> zl)
                {
                    for (int i = 1; i < zl.Count; i++)
                    {
                        object z = zl[i];
                        int id = d.ZoneId(OdJsonReader.S(OdJsonReader.Get(z, "n")), true);
                        if (id != i)
                            throw new InvalidDataException("zone table out of order at " + i);
                        d.ZoneKind[id] = OdJsonReader.I(OdJsonReader.Get(z, "k"));
                        int c = OdJsonReader.I(OdJsonReader.Get(z, "c"));
                        d.ZoneObs[id] = c;
                        d.ZoneSumX[id] = c > 0 ? OdJsonReader.D(OdJsonReader.Get(z, "mx")) * c : 0;
                        d.ZoneSumZ[id] = c > 0 ? OdJsonReader.D(OdJsonReader.Get(z, "mz")) * c : 0;
                        object px = OdJsonReader.Get(z, "px"), pz = OdJsonReader.Get(z, "pz");
                        if (px is double pxv && pz is double pzv)
                        {
                            d.ZonePolyX[id] = pxv;
                            d.ZonePolyZ[id] = pzv;
                        }
                    }
                }
                LoadTable(OdJsonReader.Get(h, "purposes"), d.Purposes);
                LoadTable(OdJsonReader.Get(h, "types"), d.Types);
                LoadTable(OdJsonReader.Get(h, "lines"), d.Lines);

                var ints = new int[10];
                while ((line = sr.ReadLine()) != null)
                {
                    if (line.Length < 3)
                        continue;
                    float est = ParseRow(line, ints);
                    var key = new OdKey
                    {
                        Slice = ints[0], Cls = ints[1], Origin = ints[2], Dest = ints[3], Purpose = ints[4], OType = ints[5], DType = ints[6], Line = ints[7],
                    };
                    d.Cells[key.Pack()] = new OdCell { N = ints[8], Pax = ints[9], Est = est };
                }
                d.Dirty = false;
                return d;
            }
        }

        private static void LoadTable(object list, OdTable t)
        {
            if (!(list is List<object> l))
                return;
            for (int i = 1; i < l.Count; i++)
            {
                int id = t.Id(OdJsonReader.S(l[i]) ?? string.Empty);
                if (id != i)
                    throw new InvalidDataException("string table out of order at " + i);
            }
        }

        // "[a,b,c,...,est]" : 10 integers and a decimal, no spaces
        private static float ParseRow(string s, int[] ints)
        {
            int i = 1, n = 0;
            while (n < 10 && i < s.Length)
            {
                int v = 0;
                bool neg = false;
                if (s[i] == '-') { neg = true; i++; }
                while (i < s.Length && s[i] >= '0' && s[i] <= '9')
                    v = v * 10 + (s[i++] - '0');
                ints[n++] = neg ? -v : v;
                i++;      // the comma
            }
            int end = s.LastIndexOf(']');
            if (n < 10 || end < i)
                throw new InvalidDataException("bad row " + s);
            return float.Parse(s.Substring(i, end - i), NumberStyles.Float, CultureInfo.InvariantCulture);
        }
    }
}
