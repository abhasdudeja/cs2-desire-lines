using System;
using System.Collections.Generic;

namespace CS2Od.Flow
{
    /// <summary>
    /// The game-free core of the road-flow overlay: a rolling accumulator of "how many matching trips use each road piece". It knows nothing of the game: the collector
    /// (OdFlowCollector) resolves a trip's path to road-piece keys (OdFlowKey) and feeds them in; the renderer reads the ranked view out.
    ///
    ///   cycle      one recorder cycle (every mover seen once). BeginCycle(slice, inSlice) opens an accumulator, EndCycle closes it into the window. A cycle outside the
    ///              filter's time slice is not opened at all: it adds nothing and does not age the window (the overlay keeps showing the last in-slice window).
    ///   trip       BeginTrip(id) is false when the trip identity was already counted in a cycle still inside the window (so a long trip seen by several cycles counts once
    ///              per window); then Add(key, w, lateral) for each road piece of its path, counted ONCE per trip (a per-trip stamp, no set).
    ///   window     the last Window closed cycles; the value of a road piece is the sum over them of decay^age * (weight sum of the trips of that cycle that used it).
    ///              Decay 1 = a plain count of distinct trips in the window.
    ///   lateral    the weighted mean sideways offset (metres, to the right of the edge's start-to-end direction) of the lanes used: where on the road the ribbon sits.
    ///   caps       a cycle holds at most 2 x MaxEdges pieces (new ones are ignored past it, counted in Overflow) and is trimmed to MaxEdges when closed; the window view is
    ///              trimmed to MaxEdges as well, always dropping the weakest.
    ///   rebuild    closing a cycle merges the window into one ranked view. That is the costly step (about 25 ms at the cap), so EndCycle(true) only queues it and the host
    ///              calls Step(maxOps) from later frames; readers keep the previous view until the new one is swapped in (Version changes then).
    /// Not thread safe: the host calls it from the game's main thread only.
    /// </summary>
    public sealed class OdFlowTracker
    {
        private sealed class Cycle
        {
            public readonly Dictionary<long, int> Index = new Dictionary<long, int>();
            public long[] Keys = new long[256];
            public double[] W = new double[256];
            public double[] LatW = new double[256];
            public int[] Stamp = new int[256];
            public int Count;
            public int Trips;
            public int Slice;
            public int Serial;

            public void Reset()
            {
                Index.Clear();
                Count = 0;
                Trips = 0;
            }

            public int Slot(long key, int hardCap, out bool overflow)
            {
                overflow = false;
                if (Index.TryGetValue(key, out int i))
                    return i;
                if (Count >= hardCap)
                {
                    overflow = true;
                    return -1;
                }
                if (Count == Keys.Length)
                {
                    int n = Keys.Length * 2;
                    Array.Resize(ref Keys, n);
                    Array.Resize(ref W, n);
                    Array.Resize(ref LatW, n);
                    Array.Resize(ref Stamp, n);
                }
                i = Count++;
                Keys[i] = key;
                W[i] = 0;
                LatW[i] = 0;
                Stamp[i] = -1;
                Index[key] = i;
                return i;
            }
        }

        public int Window = 6;
        public double Decay = 1.0;
        public int MaxEdges = 20000;

        private readonly List<Cycle> _done = new List<Cycle>();      // newest first
        private readonly Stack<Cycle> _pool = new Stack<Cycle>();
        private Cycle _cur;
        private int _serial;
        private int _tripStamp;
        private readonly Dictionary<long, int> _ids = new Dictionary<long, int>();
        private readonly List<long> _expired = new List<long>();

        // the window view, ranked by value, strongest first (what the readers see) ...
        private long[] _ck = new long[256];
        private double[] _cv = new double[256];
        private double[] _cl = new double[256];
        private int _cn;
        // ... the view being built (a merge of the cycles in the window) and the spare the ranked copy is made in, swapped in at the end
        private readonly Dictionary<long, int> _comb = new Dictionary<long, int>();
        private long[] _bk = new long[256];
        private double[] _bv = new double[256];
        private double[] _bl = new double[256];
        private int _bn;
        private long[] _sk = new long[256];
        private double[] _sv = new double[256];
        private double[] _sl = new double[256];
        private double[] _sortKey = new double[256];
        private int[] _sortIdx = new int[256];
        private readonly List<Cycle> _rbList = new List<Cycle>();
        private bool _rbActive, _rbCounted;
        private int _rbPhase, _rbCycleIdx, _rbPos, _rbTrips;
        private double _rbF;
        private Cycle _rbTrim;

        /// <summary>Incremented every time the window view changes (a rebuild finished, a reset).</summary>
        public int Version { get; private set; }

        // ---- statistics of the view and of the work ----
        public int Count => _cn;
        public int CyclesInView => _done.Count;
        public int TripsInView { get; private set; }
        public int LastCycleTrips { get; private set; }
        public int LastCycleSlice { get; private set; } = -1;
        public long CyclesSkippedOutOfSlice { get; private set; }
        public long Overflow { get; private set; }
        public long DroppedWeak { get; private set; }
        public long TripsOffered { get; private set; }
        public long TripsCounted { get; private set; }
        public long TripsDeduped { get; private set; }
        public double Max { get; private set; }
        public double Median { get; private set; }
        public double Min { get; private set; }
        public double Total { get; private set; }
        public bool Open => _cur != null;
        public int IdSetSize => _ids.Count;

        public long KeyAt(int rank) => _ck[rank];
        public double ValueAt(int rank) => _cv[rank];
        public float LateralAt(int rank) => (float)_cl[rank];

        // ------------------------------------------------------------------------------------------------------------ configuration

        public void Configure(int window, double decay, int maxEdges)
        {
            window = Math.Max(1, Math.Min(OdFlowSettings.MaxWindow, window));
            decay = Math.Max(0.3, Math.Min(1.0, decay));
            maxEdges = Math.Max(1000, Math.Min(OdFlowSettings.MaxEdgesCap, maxEdges));
            if (window == Window && decay == Decay && maxEdges == MaxEdges)
                return;
            Window = window;
            Decay = decay;
            MaxEdges = maxEdges;
            while (_done.Count > Window)
                Recycle(_done[_done.Count - 1], true);
            BeginRebuild(null);
            Finish();
        }

        /// <summary>Forgets everything (a new filter, a loaded save: entity ids are void).</summary>
        public void Reset()
        {
            if (_cur != null)
            {
                _cur.Reset();
                _pool.Push(_cur);
                _cur = null;
            }
            foreach (Cycle c in _done)
            {
                c.Reset();
                _pool.Push(c);
            }
            _done.Clear();
            _ids.Clear();
            _serial = 0;
            LastCycleTrips = 0;
            LastCycleSlice = -1;
            BeginRebuild(null);
            Finish();
        }

        // ------------------------------------------------------------------------------------------------------------ one cycle

        /// <summary>Opens a cycle. inSlice false (the cycle's time slice is outside the filter): nothing is recorded, the window does not age; returns false.</summary>
        public bool BeginCycle(int slice, bool inSlice)
        {
            if (_cur != null)
            {
                _cur.Reset();
                _pool.Push(_cur);
                _cur = null;
            }
            if (!inSlice)
            {
                CyclesSkippedOutOfSlice++;
                return false;
            }
            _cur = _pool.Count > 0 ? _pool.Pop() : new Cycle();
            _cur.Reset();
            _cur.Slice = slice;
            _cur.Serial = ++_serial;
            return true;
        }

        /// <summary>Drops the open cycle without adding it (the recorder aborted the cycle). The window does not age; its trips may be counted again by the next cycle.</summary>
        public void AbortCycle()
        {
            if (_cur == null)
                return;
            _cur.Reset();
            _pool.Push(_cur);
            _cur = null;
            _expired.Clear();
            foreach (KeyValuePair<long, int> kv in _ids)
                if (kv.Value == _serial)
                    _expired.Add(kv.Key);
            foreach (long k in _expired)
                _ids.Remove(k);
            _serial--;
        }

        /// <summary>True when this trip is new to the window (count it). False: not in a cycle, or the identity was counted by a cycle still in the window.</summary>
        public bool BeginTrip(long id)
        {
            if (_cur == null)
                return false;
            TripsOffered++;
            if (_ids.TryGetValue(id, out int s) && s > _serial - Window)
            {
                TripsDeduped++;
                return false;
            }
            _ids[id] = _serial;
            _tripStamp++;
            _cur.Trips++;
            TripsCounted++;
            return true;
        }

        /// <summary>Adds weight w of the current trip to a road piece (once per trip: repeats of the same key within one trip are ignored). lateral in metres.</summary>
        public void Add(long key, double w, float lateral)
        {
            Cycle c = _cur;
            if (c == null)
                return;
            int i = c.Slot(key, MaxEdges * 2, out bool overflow);
            if (i < 0)
            {
                if (overflow)
                    Overflow++;
                return;
            }
            if (c.Stamp[i] == _tripStamp)
                return;
            c.Stamp[i] = _tripStamp;
            c.W[i] += w;
            c.LatW[i] += w * lateral;
        }

        /// <summary>
        /// Closes the cycle into the window and starts rebuilding the ranked view. No-op when no cycle is open. With deferRebuild the merge is NOT done here (it is the expensive
        /// part: about 25 ms at the 20,000-piece cap): the host calls Step(maxOps) from later frames until it returns true, and readers keep seeing the previous view meanwhile.
        /// </summary>
        public void EndCycle(bool deferRebuild = false)
        {
            Cycle c = _cur;
            if (c == null)
                return;
            _cur = null;
            LastCycleTrips = c.Trips;
            LastCycleSlice = c.Slice;
            _done.Insert(0, c);
            while (_done.Count > Window)
                Recycle(_done[_done.Count - 1], true);
            BeginRebuild(c);
            if (!deferRebuild)
                Finish();
        }

        private void Recycle(Cycle c, bool fromDone)
        {
            if (fromDone)
                _done.Remove(c);
            c.Reset();
            _pool.Push(c);
        }

        private void PruneIds()
        {
            if (_ids.Count < 1024)
                return;
            _expired.Clear();
            int limit = _serial - Window;
            foreach (KeyValuePair<long, int> kv in _ids)
                if (kv.Value <= limit)
                    _expired.Add(kv.Key);
            foreach (long k in _expired)
                _ids.Remove(k);
        }

        private void EnsureSort(int n)
        {
            if (_sortKey.Length < n)
            {
                _sortKey = new double[Math.Max(n, _sortKey.Length * 2)];
                _sortIdx = new int[_sortKey.Length];
            }
        }

        // keeps the MaxEdges strongest pieces of a cycle
        private void Trim(Cycle c)
        {
            int n = c.Count;
            EnsureSort(n);
            for (int i = 0; i < n; i++)
            {
                _sortKey[i] = -c.W[i];
                _sortIdx[i] = i;
            }
            Array.Sort(_sortKey, _sortIdx, 0, n);
            int keep = MaxEdges;
            var keys = new long[Math.Max(256, keep)];
            var w = new double[keys.Length];
            var lw = new double[keys.Length];
            var st = new int[keys.Length];
            c.Index.Clear();
            for (int r = 0; r < keep; r++)
            {
                int i = _sortIdx[r];
                keys[r] = c.Keys[i];
                w[r] = c.W[i];
                lw[r] = c.LatW[i];
                st[r] = c.Stamp[i];
                c.Index[keys[r]] = r;
            }
            DroppedWeak += n - keep;
            c.Keys = keys;
            c.W = w;
            c.LatW = lw;
            c.Stamp = st;
            c.Count = keep;
        }

        // ------------------------------------------------------------------------------------------------------------ the window view

        /// <summary>True while a rebuild queued by EndCycle(true) is not finished.</summary>
        public bool RebuildPending => _rbActive;

        private void BeginRebuild(Cycle newest)
        {
            _rbActive = true;
            _rbPhase = 0;
            _rbTrim = newest;
        }

        /// <summary>Runs the rebuild to its end.</summary>
        public void Finish()
        {
            while (!Step(int.MaxValue))
            {
            }
        }

        /// <summary>
        /// Advances a pending rebuild by about maxOps merge operations (one dictionary update each, roughly 100 ns); true when nothing is pending any more. The phases: trim the new
        /// cycle to MaxEdges and snapshot the window, merge the cycles into one table, rank it and swap it in as the view.
        /// </summary>
        public bool Step(int maxOps)
        {
            if (!_rbActive)
                return true;
            long ops = 0;
            if (_rbPhase == 0)
            {
                if (_rbTrim != null && _rbTrim.Count > MaxEdges && _done.Contains(_rbTrim))
                    Trim(_rbTrim);
                _rbTrim = null;
                _rbList.Clear();
                _rbList.AddRange(_done);
                _comb.Clear();
                _bn = 0;
                _rbCycleIdx = 0;
                _rbPos = 0;
                _rbF = 1.0;
                _rbTrips = 0;
                _rbCounted = false;
                _rbPhase = 1;
                ops += 2000;
                if (ops >= maxOps)
                    return false;
            }
            if (_rbPhase == 1)
            {
                while (_rbCycleIdx < _rbList.Count)
                {
                    Cycle c = _rbList[_rbCycleIdx];
                    if (!_rbCounted)
                    {
                        _rbTrips += c.Trips;
                        _rbCounted = true;
                    }
                    int n = c.Count;
                    double f = _rbF;
                    while (_rbPos < n)
                    {
                        int i = _rbPos++;
                        long key = c.Keys[i];
                        if (!_comb.TryGetValue(key, out int j))
                        {
                            if (_bn == _bk.Length)
                            {
                                int m = _bk.Length * 2;
                                Array.Resize(ref _bk, m);
                                Array.Resize(ref _bv, m);
                                Array.Resize(ref _bl, m);
                            }
                            j = _bn++;
                            _bk[j] = key;
                            _bv[j] = 0;
                            _bl[j] = 0;
                            _comb[key] = j;
                        }
                        _bv[j] += f * c.W[i];
                        _bl[j] += f * c.LatW[i];
                        if (++ops >= maxOps && _rbPos < n)
                            return false;
                    }
                    _rbCycleIdx++;
                    _rbPos = 0;
                    _rbCounted = false;
                    _rbF *= Decay;
                    if (ops >= maxOps)
                        return false;
                }
                _rbPhase = 2;
                if (ops >= maxOps)
                    return false;
            }
            Publish();
            _rbActive = false;
            return true;
        }

        // ranks the merged table, applies the MaxEdges cap and swaps it in as the view
        private void Publish()
        {
            int n = _bn;
            EnsureSort(n);
            for (int i = 0; i < n; i++)
            {
                _sortKey[i] = -_bv[i];
                _sortIdx[i] = i;
            }
            if (n > 1)
                Array.Sort(_sortKey, _sortIdx, 0, n);
            int keep = Math.Min(n, MaxEdges);
            if (n > keep)
                DroppedWeak += n - keep;
            if (_sk.Length < keep)
            {
                int m = Math.Max(keep, _sk.Length * 2);
                _sk = new long[m];
                _sv = new double[m];
                _sl = new double[m];
            }
            double total = 0;
            for (int r = 0; r < keep; r++)
            {
                int i = _sortIdx[r];
                _sk[r] = _bk[i];
                _sv[r] = _bv[i];
                _sl[r] = _bv[i] > 0 ? _bl[i] / _bv[i] : 0.0;
                total += _sv[r];
            }
            long[] tk = _ck; double[] tv = _cv, tl = _cl;
            _ck = _sk; _cv = _sv; _cl = _sl;
            _sk = tk; _sv = tv; _sl = tl;
            _cn = keep;
            TripsInView = _rbTrips;
            Total = total;
            Max = keep > 0 ? _cv[0] : 0.0;
            Min = keep > 0 ? _cv[keep - 1] : 0.0;
            Median = keep == 0 ? 0.0 : (keep % 2 == 1 ? _cv[keep / 2] : 0.5 * (_cv[keep / 2 - 1] + _cv[keep / 2]));
            _comb.Clear();
            PruneIds();
            Version++;
        }
    }
}
