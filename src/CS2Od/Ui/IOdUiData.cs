namespace CS2Od.Ui
{
    /// <summary>
    /// The ONE seam between the OD panel and wherever the numbers come from. Every method takes and returns plain JSON text so the panel (and the
    /// browser preview) never see a C# type. Filters are a flat JSON object whose keys are the query parameters of OdService's query reads
    /// (day, slice, class, purpose, o_type, d_type, type, line, origin, dest, any_zone, measure, by, top, min, internal, zone, direction, top_n,
    /// radar, day_a, day_b, slice_a, slice_b, sort, per_day, zones_top); a value may be a string, a number, a boolean or an array of those.
    /// A reply is the JSON body of the matching OdService read (see docs/OD_STORE.md section 4) or, when the
    /// call failed, {"error":"message","kind":"bad_request"|"unavailable"|"internal"}. Calls must come from the game's main thread.
    /// Implementations: OdUiDataReal (CS2Od.OdService.Instance) and OdUiDataSynthetic (an in-memory demo store).
    /// </summary>
    public interface IOdUiData
    {
        /// <summary>"real" or "synthetic"; the panel shows a badge for the synthetic source.</summary>
        string Source { get; }

        /// <summary>od_days body: the recorded days, slice labels, per-class coverage.</summary>
        string Days();

        /// <summary>od_cities body: every city with recorded data (key, name, days, bytes, last played), the current one, the disk cap. Deleting goes through SetRecorder
        /// ({"delete_city":"&lt;key&gt;|all","confirm":"delete_city"}).</summary>
        string Cities();

        /// <summary>od_matrix body for the filter (zone-pair rows, extra dimensions through "by", zones with centroids).</summary>
        string Matrix(string filterJson);

        /// <summary>od_spider body for the filter (needs "zone"): partners, mode split, share, centroids, radar blocks.</summary>
        string Spider(string filterJson);

        /// <summary>od_compare body: day selection day_a against day_b under the shared filters.</summary>
        string Compare(string filterJson);

        /// <summary>od_status body: recorder on/off, cycle cost, trips today, coverage, disk.</summary>
        string Status();

        /// <summary>od_recorder_set body for a request such as {"enabled":true} (also interval_game_minutes, classes, keep_days, flush, run_now).</summary>
        string SetRecorder(string requestJson);
    }
}
