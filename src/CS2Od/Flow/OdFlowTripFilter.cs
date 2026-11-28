using System;
using System.Collections.Generic;
using CS2Od;

namespace CS2Od.Flow
{
    /// <summary>
    /// Matches ONE decoded trip (an OdTrip with strings: class, purpose, zones, typologies, line) against an OdFilter. OdFilter itself tests stored cells (ids into per-day
    /// string tables, through OdFilter.Mask / Pass); the flow tracker sees trips before they are cells, so this adapter applies the very same rules on the strings:
    /// slice range, class set, purpose names / groups (OdFilter.PurposeOk), origin / destination / either-end typology sets with the "res" group (OdTypology.Matches),
    /// origin / destination / either-end zone names (case-insensitive), line substring (OdFilter.LineOk). The days of the filter are not used: the overlay is live.
    /// Tested for equality with the store's cell filter (tests/dotnet_odflow: every filter, every trip, adapter count == sum of the matching cells' n).
    /// </summary>
    public sealed class OdFlowTripFilter
    {
        private readonly OdFilter _f;

        public OdFlowTripFilter(OdFilter filter)
        {
            _f = filter ?? throw new ArgumentNullException(nameof(filter));
        }

        public OdFilter Filter => _f;
        public int SliceFrom => _f.SliceFrom;
        public int SliceTo => _f.SliceTo;
        public string Measure => _f.Measure;

        /// <summary>True when the cycle's two-hour slice (0..11) is inside the filter's slice range.</summary>
        public bool SliceOk(int slice) => slice >= _f.SliceFrom && slice <= _f.SliceTo;

        public bool Match(in OdTrip t, int slice)
        {
            if (!SliceOk(slice))
                return false;
            if (_f.Classes != null && !_f.Classes.Contains(t.Class))
                return false;
            if (_f.Purposes != null && !_f.PurposeOk(t.Purpose))
                return false;
            if (_f.OTypes != null && !TypeOk(_f.OTypes, t.OriginType))
                return false;
            if (_f.DTypes != null && !TypeOk(_f.DTypes, t.DestType))
                return false;
            if (_f.AnyTypes != null && !TypeOk(_f.AnyTypes, t.OriginType) && !TypeOk(_f.AnyTypes, t.DestType))
                return false;
            if (_f.Line != null && !_f.LineOk(t.Line))
                return false;
            if (_f.Origins != null && !_f.Origins.Contains(t.OriginZone))
                return false;
            if (_f.Dests != null && !_f.Dests.Contains(t.DestZone))
                return false;
            if (_f.AnyZones != null && !_f.AnyZones.Contains(t.OriginZone) && !_f.AnyZones.Contains(t.DestZone))
                return false;
            return true;
        }

        private static bool TypeOk(HashSet<string> set, string typology)
        {
            if (typology == null)
                return false;
            foreach (string f in set)
                if (OdTypology.Matches(typology, f))
                    return true;
            return false;
        }

        /// <summary>One line for the status: what the overlay is following.</summary>
        public string Describe()
        {
            var parts = new List<string>();
            if (_f.SliceFrom != 0 || _f.SliceTo != OdConst.Slices - 1)
                parts.Add("time " + OdClock.SliceLabel(_f.SliceFrom).Substring(0, 2) + "-" + OdClock.SliceLabel(_f.SliceTo).Substring(3));
            Add(parts, "mode", _f.Classes);
            Add(parts, "purpose", _f.Purposes);
            Add(parts, "origin type", _f.OTypes);
            Add(parts, "dest type", _f.DTypes);
            Add(parts, "either type", _f.AnyTypes);
            Add(parts, "from", _f.Origins);
            Add(parts, "to", _f.Dests);
            Add(parts, "either zone", _f.AnyZones);
            if (_f.Line != null)
                parts.Add("line " + _f.Line);
            if (_f.Measure != "trips")
                parts.Add("count " + _f.Measure);
            return parts.Count == 0 ? "all trips" : string.Join(", ", parts);
        }

        private static void Add(List<string> parts, string label, HashSet<string> set)
        {
            if (set == null || set.Count == 0)
                return;
            var l = new List<string>(set);
            l.Sort(StringComparer.Ordinal);
            parts.Add(label + " " + string.Join("/", l));
        }
    }
}
