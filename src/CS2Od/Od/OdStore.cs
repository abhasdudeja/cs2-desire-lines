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

    /// <summary>Counts of one game day: the cells, the string tables and the zone positions. Not thread safe (the game thread owns it; the writer thread gets a snapshot).</summary>
    public sealed class OdDay
    {
        public const int MaxZones = 4095, MaxPurposes = 63, MaxTypes = 63, MaxLines = 16383;
        public const int DefaultMaxCells = 400000;

        public int Day;
        public bool Closed;
        public readonly OdTable Zones = new OdTable(MaxZones);
        public readonly OdTable Purposes = new OdTable(MaxPurposes);
        public readonly OdTable Types = new OdTable(MaxTypes);
        public readonly OdTable Lines = new OdTable(MaxLines);
        public readonly Dictionary<ulong, OdCell> Cells = new Dictionary<ulong, OdCell>();
        public readonly HashSet<long> Seen = new HashSet<long>();      // trip identities of this day, never persisted
        public readonly Dictionary<long, PendingCount> PendingCounts = new Dictionary<long, PendingCount>();   // trips counted while route-pending: moved to their final cell when the route exists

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

        public OdDay(int day)
        {
            Day = day;
            Zones.Id(OdConst.Unknown);              // zone 0 is always "?" so a missing id is harmless
            ZoneKind.Add(3); ZoneSumX.Add(0); ZoneSumZ.Add(0); ZoneObs.Add(0); ZonePolyX.Add(double.NaN); ZonePolyZ.Add(double.NaN);
            Purposes.Id("unknown");
            Types.Id(OdConst.Unknown);
            Lines.Id(string.Empty);                  // line 0 is "no transit line"
        }

        public int CellCount => Cells.Count;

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
                Day = d.Day, Trips = d.Trips, Est = d.Est, Cycles = d.Cycles, Cells = d.Cells.Count, Zones = d.Zones.Count - 1, IntervalMin = d.IntervalMin,
                Closed = d.Closed, FirstFrame = d.FirstFrame, LastFrame = d.LastFrame, Classes = d.RecordedClasses,
            };
            Array.Copy(d.ClsCounted, i.ClsCounted, i.ClsCounted.Length);
            Array.Copy(d.ClsEst, i.ClsEst, i.ClsEst.Length);
            return i;
        }
    }

    /// <summary>
    /// One file per game day under the data directory: od_day_NNNNNN.jsonl.gz. Line 1 is the header (tables, zone positions, class tallies), every other line is one cell
    /// [slice,class,origin,destination,purpose,originType,destType,line,n,pax,est]. Written atomically (temp file, then replace) on a worker thread; the newest
    /// KeepDays days are kept; the index is rebuilt from the file headers at start.
    /// </summary>
    public sealed class OdStore
    {
        public const string Prefix = "od_day_";
        public const string Suffix = ".jsonl.gz";

        private readonly string _dir;
        private readonly object _lock = new object();
        private readonly Dictionary<int, OdDay> _mem = new Dictionary<int, OdDay>();
        private readonly Dictionary<int, OdDayInfo> _info = new Dictionary<int, OdDayInfo>();
        private readonly HashSet<int> _forgotten = new HashSet<int>();     // pruned or cleared days: a write that was still queued must not bring the file back
        private long _use;
        private int _writesInFlight;

        public string Directory => _dir;
        public string LastIoError { get; private set; }
        public long LastWriteMs { get; private set; }
        public long LastWriteBytes { get; private set; }
        public int Writes { get; private set; }
        public int MemoryDays = OdConst.DefaultMemoryDays;

        public OdStore(string dir)
        {
            _dir = dir;
        }

        public bool HasDisk => !string.IsNullOrEmpty(_dir);

        public static string FileName(int day) => Prefix + day.ToString("D6", CultureInfo.InvariantCulture) + Suffix;
        private string PathOf(int day) => System.IO.Path.Combine(_dir, FileName(day));

        // ---------------------------------------------------------------- index ----

        /// <summary>Reads the header of every day file (cheap) and removes leftover temp files.</summary>
        public void ScanIndex()
        {
            if (!HasDisk || !System.IO.Directory.Exists(_dir))
                return;
            try
            {
                foreach (string tmp in System.IO.Directory.GetFiles(_dir, Prefix + "*.tmp"))
                {
                    try { File.Delete(tmp); } catch (IOException) { }
                }
                foreach (string f in System.IO.Directory.GetFiles(_dir, Prefix + "*" + Suffix))
                {
                    string name = System.IO.Path.GetFileName(f);
                    string num = name.Substring(Prefix.Length, name.Length - Prefix.Length - Suffix.Length);
                    if (!int.TryParse(num, NumberStyles.Integer, CultureInfo.InvariantCulture, out int day))
                        continue;
                    try
                    {
                        OdDayInfo info = ReadHeader(f, day);
                        if (info != null)
                            lock (_lock)
                                _info[day] = info;
                    }
                    catch (Exception ex)
                    {
                        LastIoError = "header of " + name + ": " + ex.Message;
                    }
                }
            }
            catch (Exception ex)
            {
                LastIoError = "scan " + _dir + ": " + ex.Message;
            }
        }

        public List<OdDayInfo> Days()
        {
            var list = new List<OdDayInfo>();
            lock (_lock)
            {
                var days = new SortedSet<int>(_info.Keys);
                foreach (int d in _mem.Keys)
                    days.Add(d);
                foreach (int d in days)
                {
                    OdDayInfo i;
                    if (_mem.TryGetValue(d, out OdDay od))
                    {
                        i = OdDayInfo.Of(od);
                        i.InMemory = true;
                        if (_info.TryGetValue(d, out OdDayInfo disk))
                            i.Bytes = disk.Bytes;
                    }
                    else
                    {
                        i = _info[d];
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
            {
                foreach (int d in _info.Keys)
                    if (d > best) best = d;
                foreach (int d in _mem.Keys)
                    if (d > best) best = d;
            }
            return best;
        }

        public bool Has(int day)
        {
            lock (_lock)
                return _mem.ContainsKey(day) || _info.ContainsKey(day);
        }

        // ---------------------------------------------------------------- days in memory ----

        /// <summary>The day: from memory, else from its file; null when there is none and create is false.</summary>
        public OdDay Get(int day, bool create)
        {
            lock (_lock)
            {
                if (_mem.TryGetValue(day, out OdDay d))
                {
                    d.LastUse = ++_use;
                    return d;
                }
            }
            OdDay loaded = null;
            if (HasDisk && File.Exists(PathOf(day)))
            {
                try
                {
                    loaded = ReadDay(PathOf(day), day);
                }
                catch (Exception ex)
                {
                    LastIoError = "load " + FileName(day) + ": " + ex.Message;
                }
            }
            if (loaded == null && create)
            {
                loaded = new OdDay(day);
                lock (_lock)
                    _forgotten.Remove(day);
            }
            if (loaded == null)
                return null;
            lock (_lock)
            {
                if (_mem.TryGetValue(day, out OdDay again))
                    return again;
                loaded.LastUse = ++_use;
                _mem[day] = loaded;
            }
            return loaded;
        }

        /// <summary>Drops closed days from memory beyond MemoryDays (keeping the one in use). They stay on disk.</summary>
        public void Evict(int keepDay)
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
                    if (d.Day == keepDay || d.Dirty || !HasDisk || !_info.ContainsKey(d.Day))
                        continue;
                    _mem.Remove(d.Day);
                }
            }
        }

        public void ForgetDay(int day)
        {
            lock (_lock)
            {
                _mem.Remove(day);
                _info.Remove(day);
                _forgotten.Add(day);
            }
            if (HasDisk)
            {
                // taking the write lock waits for a write of this day that is already running; one that starts later sees _forgotten and does nothing
                lock (_writeLock)
                {
                    try { File.Delete(PathOf(day)); } catch (IOException ex) { LastIoError = "delete " + FileName(day) + ": " + ex.Message; }
                }
            }
        }

        public void ForgetAll()
        {
            List<int> days;
            lock (_lock)
            {
                days = new List<int>(_mem.Keys);
                foreach (int d in _info.Keys)
                    if (!days.Contains(d)) days.Add(d);
            }
            foreach (int d in days)
                ForgetDay(d);
        }

        // ---------------------------------------------------------------- retention ----

        /// <summary>Deletes day files (and memory copies) older than the newest keepDays days.</summary>
        public int Prune(int keepDays)
        {
            int latest = LatestDay();
            if (latest == int.MinValue)
                return 0;
            int cutoff = latest - keepDays + 1;
            var old = new List<int>();
            lock (_lock)
            {
                foreach (int d in _info.Keys)
                    if (d < cutoff) old.Add(d);
                foreach (int d in _mem.Keys)
                    if (d < cutoff && !old.Contains(d)) old.Add(d);
            }
            foreach (int d in old)
                ForgetDay(d);
            return old.Count;
        }

        // ---------------------------------------------------------------- writing ----

        private sealed class Snapshot
        {
            public int Day;
            public bool Closed;
            public string HeaderJson;
            public ulong[] Keys;
            public OdCell[] Vals;
        }

        private Snapshot TakeSnapshot(OdDay d)
        {
            var s = new Snapshot { Day = d.Day, Closed = d.Closed, Keys = new ulong[d.Cells.Count], Vals = new OdCell[d.Cells.Count] };
            int i = 0;
            foreach (KeyValuePair<ulong, OdCell> kv in d.Cells)
            {
                s.Keys[i] = kv.Key;
                s.Vals[i] = kv.Value;
                i++;
            }
            s.HeaderJson = HeaderJson(d);
            return s;
        }

        private static string HeaderJson(OdDay d)
        {
            var w = new OdJsonWriter();
            w.Obj();
            w.P("v", OdConst.FormatVersion).P("day", d.Day).P("closed", d.Closed).P("trips", d.Trips).P("est", d.Est, 2).P("cycles", d.Cycles)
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
            Snapshot s = TakeSnapshot(d);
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
                lock (_lock)
                    if (_forgotten.Contains(s.Day))
                        return;
                var sw = System.Diagnostics.Stopwatch.StartNew();
                string tmp = null;
                try
                {
                    System.IO.Directory.CreateDirectory(_dir);
                    string path = PathOf(s.Day);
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
                    OdDayInfo info = ParseHeaderJson(s.HeaderJson, s.Day);
                    if (info != null)
                    {
                        info.Bytes = bytes;
                        lock (_lock)
                            _info[s.Day] = info;
                    }
                }
                catch (Exception ex)
                {
                    LastIoError = "write " + FileName(s.Day) + ": " + ex.GetType().Name + ": " + ex.Message;
                    if (tmp != null)
                    {
                        try { File.Delete(tmp); } catch (IOException) { }
                    }
                }
            }
        }

        // ---------------------------------------------------------------- reading ----

        private static OdDayInfo ParseHeaderJson(string json, int day)
        {
            object h = OdJsonReader.Parse(json);
            var info = new OdDayInfo
            {
                Day = OdJsonReader.I(OdJsonReader.Get(h, "day"), day),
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

        private static OdDayInfo ReadHeader(string path, int day)
        {
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var gz = new GZipStream(fs, CompressionMode.Decompress))
            using (var sr = new StreamReader(gz, Encoding.UTF8, false, 1 << 16))
            {
                string line = sr.ReadLine();
                if (line == null)
                    return null;
                OdDayInfo info = ParseHeaderJson(line, day);
                info.Bytes = new FileInfo(path).Length;
                return info;
            }
        }

        private static OdDay ReadDay(string path, int day)
        {
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var gz = new GZipStream(fs, CompressionMode.Decompress))
            using (var sr = new StreamReader(gz, Encoding.UTF8, false, 1 << 16))
            {
                string line = sr.ReadLine();
                if (line == null)
                    throw new InvalidDataException("empty day file");
                object h = OdJsonReader.Parse(line);
                var d = new OdDay(OdJsonReader.I(OdJsonReader.Get(h, "day"), day)) { FromDisk = true };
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
