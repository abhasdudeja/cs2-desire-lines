using System;
using System.Collections.Generic;
using System.Globalization;

namespace CS2Od
{
    // =====================================================================================================================================
    // CS2Od: the origin-destination (OD) recorder and analysis module. Everything under src/CS2Od/Od/ is game-free except
    // OdRecorderSystem*.cs (the ECS side). Mod.cs registers OdRecorderSystem and sets OdHost.DataRoot; the panel reaches the module only
    // through OdService (see docs/OD_STORE.md).
    // =====================================================================================================================================

    /// <summary>A malformed query or action parameter (the panel shows the message).</summary>
    public sealed class OdBadRequest : Exception
    {
        public OdBadRequest(string message) : base(message) { }
    }

    /// <summary>The module cannot answer now, for example no city is loaded or the recorder system is not running (the panel shows the message).</summary>
    public sealed class OdUnavailable : Exception
    {
        public OdUnavailable(string message) : base(message) { }
    }

    /// <summary>Host configuration set once by the adapter before the game system is created.</summary>
    public static class OdHost
    {
        /// <summary>Folder that holds the day files and od_settings.json. Null means the module does nothing on disk.</summary>
        public static string DataRoot;

        /// <summary>Name used in notes and file headers.</summary>
        public static string ModName = "CS2Od";
    }

    /// <summary>Constants shared by the store, the recorder and the queries.</summary>
    public static class OdConst
    {
        public const int FormatVersion = 1;
        public const double FramesPerDay = 262144.0;
        public const double FramesPerGameMinute = 262144.0 / 1440.0;
        /// <summary>Slice width in game hours (the census this was calibrated against used 2 h too).</summary>
        public const int SliceHours = 2;
        public const int Slices = 24 / SliceHours;

        /// <summary>The recorder is ON for a new install (docs/OPTIONS.md section 2); a first-run notice says so.</summary>
        public const bool DefaultEnabled = true;
        public const int DefaultIntervalMin = 20;
        public const int MinIntervalMin = 5;
        public const int MaxIntervalMin = 720;
        public const int DefaultKeepDays = 14;
        public const int MaxKeepDays = 120;
        public const double MinBudgetMs = 0.5;
        public const double DefaultBudgetMs = 2.0;
        /// <summary>Overall cap of the mod's day files over ALL cities, in MB (0 = no cap). The oldest days of the least recently played city go first.</summary>
        public const int DefaultMaxDiskMb = 500;
        public const int MinMaxDiskMb = 50;
        public const int MaxMaxDiskMb = 100000;
        public const double MaxBudgetMs = 3.0;
        public const int DefaultMemoryDays = 4;

        // the same families as GET /state/paths
        public static readonly string[] SkipReasons = { "gone", "class_not_wanted", "carriage", "rider_aboard", "no_route" };
        public static readonly string[] AllClasses =
        {
            "pedestrian", "car", "taxi", "truck", "bus", "tram", "train", "subway", "ferry", "ship", "aircraft", "bicycle", "service", "other",
        };

        public static readonly string[] DefaultClasses = { "pedestrian", "car", "bus", "taxi", "truck" };

        public static int ClassIndex(string name)
        {
            for (int i = 0; i < AllClasses.Length; i++)
                if (string.Equals(AllClasses[i], name, StringComparison.OrdinalIgnoreCase))
                    return i;
            return -1;
        }

        public const string Outside = "outside";
        public const string Unknown = "?";

        // typologies
        public static readonly string[] Typologies =
        {
            "res_low", "res_medium", "res_high", "res_row", "res_mixed", "res_other", "commercial", "industrial", "office", "service",
            "transit_stop", "transit_station", "outside", "other", "?",
        };

        // Purpose groups for the radar block.
        public static string PurposeGroup(string purpose)
        {
            switch (purpose)
            {
                case "going_to_work":
                case "working":
                    return "work";
                case "going_to_school":
                case "studying":
                    return "school";
                case "shopping":
                case "company_shopping":
                case "buying":
                    return "shopping";
                case "going_home":
                case "sleeping":
                case "waiting_home":
                    return "home";
                case "leisure":
                case "traveling":
                case "sightseeing":
                case "relaxing":
                case "visit_attractions":
                    return "leisure";
                case "transit_service":
                case "returning_empty":
                case "delivering":
                case "delivery":
                case "storage_transfer":
                case "upkeep_delivery":
                case "cargo_import_export":
                case "taxi_fare":
                case "taxi_dispatch":
                case "service_call":
                case "exporting":
                case "hospital":
                case "safety":
                case "deathcare":
                case "collect":
                    return "service";
                default:
                    return "other";
            }
        }

        public static readonly string[] PurposeGroups = { "work", "school", "shopping", "home", "leisure", "service", "other" };

        // the typology axes of a radar chart (res_other, the two transit kinds and the unknowns are folded)
        public static readonly string[] TypeAxes =
        {
            "res_low", "res_medium", "res_high", "res_row", "res_mixed", "commercial", "industrial", "office", "service", "transit", "outside", "other",
        };

        public static int TypeAxisOf(string typology)
        {
            switch (typology)
            {
                case "transit_stop":
                case "transit_station":
                    return Array.IndexOf(TypeAxes, "transit");
                case "res_other":
                case "other":
                case "?":
                    return Array.IndexOf(TypeAxes, "other");
                default:
                    int i = Array.IndexOf(TypeAxes, typology);
                    return i >= 0 ? i : Array.IndexOf(TypeAxes, "other");
            }
        }

        public static readonly string[] Compass = { "N", "NE", "E", "SE", "S", "SW", "W", "NW" };

        /// <summary>Compass sector of a bearing in degrees (0 = north = +z, clockwise), 8 sectors centred on N, NE, ...</summary>
        public static int CompassSector(double bearingDeg)
        {
            double b = bearingDeg % 360.0;
            if (b < 0)
                b += 360.0;
            return (int)((b + 22.5) / 45.0) % 8;
        }

        public static string Inv(double v) => v.ToString("R", CultureInfo.InvariantCulture);
    }

    /// <summary>Game clock helpers (pure).</summary>
    public static class OdClock
    {
        public static int SliceOf(double hour)
        {
            int s = (int)(hour / OdConst.SliceHours);
            return s < 0 ? 0 : s >= OdConst.Slices ? OdConst.Slices - 1 : s;
        }

        public static string SliceLabel(int slice)
        {
            int a = slice * OdConst.SliceHours;
            return a.ToString("00", CultureInfo.InvariantCulture) + "-" + (a + OdConst.SliceHours).ToString("00", CultureInfo.InvariantCulture);
        }
    }

    /// <summary>
    /// One observed trip as the game layer decodes it. Zone names are already resolved (district name, 500 m cell label, or "outside").
    /// Identity is a 64-bit hash of the mover and its trip (see OdRecorderSystem); the recorder counts an identity once per game day.
    /// </summary>
    public struct OdTrip
    {
        public long Id;
        public string Class;
        public string Purpose;
        public string OriginZone, DestZone;
        public string OriginType, DestType;
        public float OriginX, OriginZ, DestX, DestZ;
        public bool HasOriginPos, HasDestPos;
        /// <summary>The mover has no computed route yet (people waiting at a stop): counted now from PathInformation/Target and upgraded when the route (and its transit line) exists.</summary>
        public bool Pending;
        /// <summary>Transit lines on the legs of the trip, in ride order, joined with '+' (empty when none).</summary>
        public string Line;
        /// <summary>PathInformation.m_Duration * 60 frames; 0 or less when unknown.</summary>
        public double DurationFrames;
        /// <summary>Passengers aboard (vehicles); 0 otherwise.</summary>
        public int Pax;
    }

    /// <summary>Settings of the recorder (persisted in od_settings.json).</summary>
    public sealed class OdSettings
    {
        public bool Enabled = OdConst.DefaultEnabled;
        public int IntervalMin = OdConst.DefaultIntervalMin;
        public int KeepDays = OdConst.DefaultKeepDays;
        public int MaxDiskMb = OdConst.DefaultMaxDiskMb;
        public double BudgetMs = OdConst.DefaultBudgetMs;
        public string[] Classes = (string[])OdConst.DefaultClasses.Clone();

        public long MaxDiskBytes => MaxDiskMb <= 0 ? 0 : MaxDiskMb * 1048576L;

        /// <summary>0 (no cap) or MinMaxDiskMb..MaxMaxDiskMb.</summary>
        public static bool ValidMaxDiskMb(int v) => v == 0 || (v >= OdConst.MinMaxDiskMb && v <= OdConst.MaxMaxDiskMb);

        public double IntervalFrames => IntervalMin * OdConst.FramesPerGameMinute;

        public OdSettings Clone()
        {
            var c = (OdSettings)MemberwiseClone();
            c.Classes = (string[])Classes.Clone();
            return c;
        }

        public bool WantsClass(string name)
        {
            foreach (string c in Classes)
                if (c == name)
                    return true;
            return false;
        }

        public static string[] ParseClasses(string text)
        {
            var list = new List<string>();
            foreach (string raw in text.Split(new[] { ',', ';', '+' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string n = raw.Trim().ToLowerInvariant();
                if (n.Length == 0)
                    continue;
                if (n == "all")
                    return (string[])OdConst.AllClasses.Clone();
                if (OdConst.ClassIndex(n) < 0)
                    throw new OdBadRequest("classes: unknown class '" + n + "' (use " + string.Join(", ", OdConst.AllClasses) + " or all)");
                if (!list.Contains(n))
                    list.Add(n);
            }
            if (list.Count == 0)
                throw new OdBadRequest("classes is empty");
            return list.ToArray();
        }
    }
}
