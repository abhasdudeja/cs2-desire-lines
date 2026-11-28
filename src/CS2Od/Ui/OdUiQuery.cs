using System;
using System.Collections.Generic;
using CS2Od;

namespace CS2Od.Ui
{
    /// <summary>Game-free helpers: panel filter JSON to the query dictionary of the OD reads, and the error reply.</summary>
    public static class OdUiQuery
    {
        /// <summary>Parses {"day":"latest","class":["car","bus"],"min":5,...} into the case-insensitive string dictionary OdService reads.</summary>
        public static Dictionary<string, string> Parse(string json)
        {
            var q = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrWhiteSpace(json))
                return q;
            object root;
            try { root = OdJsonReader.Parse(json); }
            catch (Exception ex) { throw new OdBadRequest("the filter is not valid JSON: " + ex.Message); }
            var d = root as Dictionary<string, object>;
            if (d == null)
                throw new OdBadRequest("the filter must be a JSON object");
            foreach (KeyValuePair<string, object> kv in d)
            {
                string s = Flat(kv.Key, kv.Value);
                if (s != null)
                    q[kv.Key] = s;
            }
            return q;
        }

        private static bool IsZoneKey(string key)
        {
            return string.Equals(key, "origin", StringComparison.OrdinalIgnoreCase) || string.Equals(key, "dest", StringComparison.OrdinalIgnoreCase)
                || string.Equals(key, "any_zone", StringComparison.OrdinalIgnoreCase);
        }

        private static string Scalar(object v)
        {
            if (v is string s)
                return s;
            if (v is double n)
                return OdConst.Inv(n);
            if (v is bool b)
                return b ? "1" : "0";
            return null;
        }

        private static string Flat(string key, object v)
        {
            if (v == null)
                return null;
            if (v is List<object> list)
            {
                var parts = new List<string>();
                foreach (object o in list)
                {
                    string p = Scalar(o);
                    if (!string.IsNullOrWhiteSpace(p))
                        parts.Add(p.Trim());
                }
                // zone names may hold commas, so zone lists are ';' separated (the query parsers split them the same way)
                return parts.Count == 0 ? null : string.Join(IsZoneKey(key) ? ";" : ",", parts);
            }
            string t = Scalar(v);
            return string.IsNullOrWhiteSpace(t) ? null : t;
        }

        /// <summary>{"error":message,"kind":kind}</summary>
        public static string Error(string kind, string message)
        {
            var w = new OdJsonWriter();
            w.Obj().P("error", message).P("kind", kind).EndObj();
            return w.ToString();
        }

        /// <summary>Runs a read and turns the module's exceptions into the error reply (never throws).</summary>
        public static string Guard(Func<string> call)
        {
            try { return call(); }
            catch (OdBadRequest ex) { return Error("bad_request", ex.Message); }
            catch (OdUnavailable ex) { return Error("unavailable", ex.Message); }
            catch (Exception ex) { return Error("internal", ex.GetType().Name + ": " + ex.Message); }
        }
    }
}
