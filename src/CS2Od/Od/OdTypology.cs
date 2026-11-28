using System;

namespace CS2Od
{
    /// <summary>
    /// Building typology of a trip end from the names the game gives it. The game layer passes the name of the building's zone prefab
    /// (for example "NA Residential Medium Row", "EU Commercial Low", "NA Office High") and its own prefab name; this class only does string rules.
    /// Typologies: res_low, res_medium, res_high, res_row, res_mixed, res_other, commercial, industrial, office, service, transit_stop,
    /// transit_station, outside, other, "?" (OdConst.Typologies).
    /// </summary>
    public static class OdTypology
    {
        /// <param name="zonePrefabName">name of SpawnableBuildingData.m_ZonePrefab, or null for a building that is not zoned</param>
        /// <param name="areaType">Game.Zones.AreaType name of that zone (Residential, Commercial, Industrial, None) or null</param>
        /// <param name="office">ZoneData.IsOffice()</param>
        /// <param name="buildingPrefabName">name of the building's own prefab, or null</param>
        public static string FromNames(string zonePrefabName, string areaType, bool office, string buildingPrefabName)
        {
            string z = (zonePrefabName ?? string.Empty).ToLowerInvariant();
            string b = (buildingPrefabName ?? string.Empty).ToLowerInvariant();
            if (office || z.IndexOf("office", StringComparison.Ordinal) >= 0)
                return "office";
            bool res = areaType == "Residential" || z.IndexOf("residential", StringComparison.Ordinal) >= 0;
            if (res)
                return Residential(z.Length > 0 ? z : b);
            if (areaType == "Commercial" || z.IndexOf("commercial", StringComparison.Ordinal) >= 0)
                return "commercial";
            if (areaType == "Industrial" || z.IndexOf("industr", StringComparison.Ordinal) >= 0)
                return "industrial";
            // not zoned (or no zone name): the building prefab name
            if (b.IndexOf("residential", StringComparison.Ordinal) >= 0 || b.IndexOf("housing", StringComparison.Ordinal) >= 0 || b.IndexOf("apartment", StringComparison.Ordinal) >= 0)
                return Residential(b);
            if (b.IndexOf("commercial", StringComparison.Ordinal) >= 0 || b.IndexOf("shop", StringComparison.Ordinal) >= 0 || b.IndexOf("market", StringComparison.Ordinal) >= 0)
                return "commercial";
            if (b.IndexOf("industr", StringComparison.Ordinal) >= 0 || b.IndexOf("factory", StringComparison.Ordinal) >= 0 || b.IndexOf("warehouse", StringComparison.Ordinal) >= 0 ||
                b.IndexOf("extractor", StringComparison.Ordinal) >= 0)
                return "industrial";
            if (b.IndexOf("office", StringComparison.Ordinal) >= 0)
                return "office";
            return "other";
        }

        private static string Residential(string name)
        {
            if (name.IndexOf("row", StringComparison.Ordinal) >= 0)
                return "res_row";
            if (name.IndexOf("mixed", StringComparison.Ordinal) >= 0)
                return "res_mixed";
            if (name.IndexOf("high", StringComparison.Ordinal) >= 0)
                return "res_high";
            if (name.IndexOf("medium", StringComparison.Ordinal) >= 0)
                return "res_medium";
            if (name.IndexOf("low", StringComparison.Ordinal) >= 0)
                return "res_low";
            return "res_other";
        }

        /// <summary>The typology filter accepts a group: "res" matches every res_*.</summary>
        public static bool Matches(string typology, string filter)
        {
            if (filter == "res")
                return typology.StartsWith("res_", StringComparison.Ordinal);
            return typology == filter;
        }
    }
}
