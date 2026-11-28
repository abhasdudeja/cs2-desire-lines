using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace CS2Od
{
    // =====================================================================================================================================
    // Data is keyed by CITY. One folder per city under the data root, named by the city's key:
    //
    //     <data root>/<cityKey>/city.json                      {key, name, map, source, first_seen, last_seen, game_version, active_branch, branches[]}
    //     <data root>/<cityKey>/od_day_NNNNNN.jsonl.gz         game day N of branch 1 (the first timeline of the city)
    //     <data root>/<cityKey>/od_day_NNNNNN.b2.jsonl.gz      game day N of branch 2 (a timeline started by loading an older save of the same city) ...
    //     <data root>/od_settings.json                         the recorder settings (global)
    //
    // The key is the game's own session id of the playthrough (Telemetry.GetCurrentSession(), saved in every save): it survives a re-save, a rename and
    // "save as", and is new for a new game. See docs/OD_STORE.md section 3 for the evidence and the fallback. This file is game-free.
    // =====================================================================================================================================

    /// <summary>Who the loaded city is, as the game layer reads it.</summary>
    public sealed class OdCityIdentity
    {
        public const string SourceSession = "session";
        public const string SourceFallback = "name+map";

        /// <summary>Folder-safe key: 32 hex digits of the session guid, or fb_ + 16 hex digits of a hash of the name and the map.</summary>
        public string Key;
        public string Name;
        public string Map;
        public string Source = SourceSession;
        public string GameVersion;

        /// <summary>From the game's session guid (null / empty / all zero = no identity). The name may be empty.</summary>
        public static OdCityIdentity FromSession(Guid session, string name, string map, string gameVersion)
        {
            if (session == Guid.Empty)
                return null;
            string key = session.ToString("N", CultureInfo.InvariantCulture).ToLowerInvariant();
            return new OdCityIdentity { Key = key, Name = CleanName(name, key), Map = map ?? string.Empty, Source = SourceSession, GameVersion = gameVersion ?? string.Empty };
        }

        /// <summary>When the session id is not available: a key from the name and the map name (null when both are empty: then there is no identity).</summary>
        public static OdCityIdentity FromNameAndMap(string name, string map, string gameVersion)
        {
            string n = (name ?? string.Empty).Trim(), m = (map ?? string.Empty).Trim();
            if (n.Length == 0 && m.Length == 0)
                return null;
            ulong h = 14695981039346656037UL;
            foreach (char c in (n.ToLowerInvariant() + "|" + m.ToLowerInvariant()))
            {
                h ^= c;
                h *= 1099511628211UL;
            }
            string key = "fb_" + h.ToString("x16", CultureInfo.InvariantCulture);
            return new OdCityIdentity { Key = key, Name = CleanName(n, key), Map = m, Source = SourceFallback, GameVersion = gameVersion ?? string.Empty };
        }

        public static string CleanName(string name, string key)
        {
            string n = (name ?? string.Empty).Trim();
            if (n.Length > 80)
                n = n.Substring(0, 80);
            if (n.Length == 0)
                n = "City " + (key.Length > 8 ? key.Substring(key.StartsWith("fb_", StringComparison.Ordinal) ? 3 : 0, 8) : key);
            return n;
        }
    }

    /// <summary>One timeline of a city. Branch 1 is the first; a later branch starts when an older save of the same city is loaded after later days were recorded.</summary>
    public sealed class OdBranch
    {
        public int Id;
        /// <summary>The branch whose history this one continues (0 = none).</summary>
        public int Parent;
        /// <summary>The first game day recorded in this branch: the days before it belong to the parent's timeline.</summary>
        public int ForkDay;
        public string Created;
    }

    /// <summary>city.json: the city's identity, when it was seen, and the branches of its timelines.</summary>
    public sealed class OdCityMeta
    {
        public const string FileName = "city.json";
        public string Key = string.Empty, Name = string.Empty, Map = string.Empty, Source = string.Empty, FirstSeen, LastSeen, GameVersion = string.Empty;
        public int ActiveBranch;
        public readonly List<OdBranch> Branches = new List<OdBranch>();

        public OdBranch Find(int id)
        {
            foreach (OdBranch b in Branches)
                if (b.Id == id)
                    return b;
            return null;
        }

        public string ToJson()
        {
            var w = new OdJsonWriter();
            w.Obj().P("v", 1).P("key", Key).P("name", Name).P("map", Map).P("source", Source).P("first_seen", FirstSeen).P("last_seen", LastSeen)
                .P("game_version", GameVersion).P("active_branch", ActiveBranch);
            w.Key("branches").Arr();
            foreach (OdBranch b in Branches)
                w.Obj().P("id", b.Id).P("parent", b.Parent).P("fork_day", b.ForkDay).P("created", b.Created).EndObj();
            w.EndArr().EndObj();
            return w.ToString();
        }

        public static OdCityMeta Parse(string json)
        {
            object h = OdJsonReader.Parse(json);
            var m = new OdCityMeta
            {
                Key = OdJsonReader.S(OdJsonReader.Get(h, "key")) ?? string.Empty,
                Name = OdJsonReader.S(OdJsonReader.Get(h, "name")) ?? string.Empty,
                Map = OdJsonReader.S(OdJsonReader.Get(h, "map")) ?? string.Empty,
                Source = OdJsonReader.S(OdJsonReader.Get(h, "source")) ?? string.Empty,
                FirstSeen = OdJsonReader.S(OdJsonReader.Get(h, "first_seen")),
                LastSeen = OdJsonReader.S(OdJsonReader.Get(h, "last_seen")),
                GameVersion = OdJsonReader.S(OdJsonReader.Get(h, "game_version")) ?? string.Empty,
                ActiveBranch = OdJsonReader.I(OdJsonReader.Get(h, "active_branch")),
            };
            if (OdJsonReader.Get(h, "branches") is List<object> bl)
                foreach (object o in bl)
                {
                    int id = OdJsonReader.I(OdJsonReader.Get(o, "id"));
                    if (id > 0 && m.Find(id) == null)
                        m.Branches.Add(new OdBranch { Id = id, Parent = OdJsonReader.I(OdJsonReader.Get(o, "parent")), ForkDay = OdJsonReader.I(OdJsonReader.Get(o, "fork_day")), Created = OdJsonReader.S(OdJsonReader.Get(o, "created")) });
                }
            return m;
        }

        /// <summary>The city.json of a city folder, or null when it is missing or unreadable.</summary>
        public static OdCityMeta Read(string dir)
        {
            try
            {
                string p = Path.Combine(dir, FileName);
                return File.Exists(p) ? Parse(File.ReadAllText(p, Encoding.UTF8)) : null;
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>Atomic write (temp file, then replace). Returns an error text, or null.</summary>
        public string Write(string dir)
        {
            try
            {
                Directory.CreateDirectory(dir);
                string p = Path.Combine(dir, FileName), tmp = p + ".tmp";
                File.WriteAllText(tmp, ToJson(), new UTF8Encoding(false));
                if (File.Exists(p))
                    File.Replace(tmp, p, null);
                else
                    File.Move(tmp, p);
                return null;
            }
            catch (Exception ex)
            {
                return "city.json: " + ex.Message;
            }
        }
    }

    /// <summary>The ancestry of a branch: which branches contribute which days to its timeline.</summary>
    public static class OdBranchChain
    {
        public struct Link
        {
            public int Branch;
            /// <summary>This branch contributes the days strictly below Limit (int.MaxValue = all of them).</summary>
            public int Limit;
        }

        /// <summary>The branch itself (all its days), then its parent below the branch's fork day, then the grandparent below the smaller of the forks, and so on.</summary>
        public static List<Link> Build(IList<OdBranch> branches, int branch)
        {
            var links = new List<Link>();
            var seen = new HashSet<int>();
            int limit = int.MaxValue, cur = branch;
            while (cur > 0 && seen.Add(cur) && links.Count < 64)
            {
                links.Add(new Link { Branch = cur, Limit = limit });
                OdBranch b = null;
                foreach (OdBranch x in branches)
                    if (x.Id == cur) { b = x; break; }
                if (b == null)
                    break;
                limit = Math.Min(limit, b.ForkDay);
                cur = b.Parent;
            }
            return links;
        }

        /// <summary>Of the given (branch, day) files, those that belong to the timeline of the branch: for each day the nearest branch of the chain that has it (and is allowed to give it).</summary>
        public static Dictionary<int, int> ViewDays(IList<OdBranch> branches, int branch, IEnumerable<KeyValuePair<int, int>> files)
        {
            List<Link> links = Build(branches, branch);
            var order = new Dictionary<int, int>();
            var limit = new Dictionary<int, int>();
            for (int i = 0; i < links.Count; i++)
            {
                order[links[i].Branch] = i;
                limit[links[i].Branch] = links[i].Limit;
            }
            var best = new Dictionary<int, int>();           // day -> chain order of the owner
            var owner = new Dictionary<int, int>();          // day -> branch
            foreach (KeyValuePair<int, int> f in files)
            {
                if (!order.TryGetValue(f.Key, out int ord) || f.Value >= limit[f.Key])
                    continue;
                if (!best.TryGetValue(f.Value, out int cur) || ord < cur)
                {
                    best[f.Value] = ord;
                    owner[f.Value] = f.Key;
                }
            }
            return owner;
        }
    }

    /// <summary>A day file of a city (one branch of one game day) with its size.</summary>
    public struct OdFileEntry
    {
        public string City;
        public int Branch, Day;
        public long Bytes;
    }

    /// <summary>All the day files of one city, as the retention planners see them.</summary>
    public sealed class OdCityFiles
    {
        public string Key;
        public string LastSeen;
        public bool Current;
        public OdCityMeta Meta;
        public List<OdFileEntry> Files = new List<OdFileEntry>();
    }

    /// <summary>Pure retention planning (no file access): which day files to delete. The executors are OdStore.Prune and OdCities.EnforceCap / PruneAll.</summary>
    public static class OdRetention
    {
        /// <summary>
        /// keep_days of ONE city: the newest keepDays days of the active timeline are kept (days of the timeline = the active branch plus its ancestors below their fork days);
        /// every day file older than the cutoff, of any branch, goes.
        /// </summary>
        public static List<OdFileEntry> PlanKeepDays(IList<OdFileEntry> files, IList<OdBranch> branches, int activeBranch, int keepDays)
        {
            var plan = new List<OdFileEntry>();
            if (files.Count == 0 || keepDays < 1)
                return plan;
            int active = activeBranch;
            if (active <= 0)
                foreach (OdFileEntry f in files)
                    active = Math.Max(active, f.Branch);
            var pairs = new List<KeyValuePair<int, int>>();
            foreach (OdFileEntry f in files)
                pairs.Add(new KeyValuePair<int, int>(f.Branch, f.Day));
            Dictionary<int, int> view = OdBranchChain.ViewDays(branches, active, pairs);
            int latest = int.MinValue;
            foreach (int d in view.Keys)
                if (d > latest) latest = d;
            if (latest == int.MinValue)
            {
                foreach (OdFileEntry f in files)
                    if (f.Day > latest) latest = f.Day;
            }
            int cutoff = latest - keepDays + 1;
            foreach (OdFileEntry f in files)
                if (f.Day < cutoff)
                    plan.Add(f);
            return plan;
        }

        /// <summary>
        /// The overall disk cap: while the total of all cities exceeds capBytes, the oldest days (lowest day number, then lowest branch) of the least recently played city go first;
        /// then the next city. The day file (protectBranch, protectDay) of the current city is never planned. capBytes &lt;= 0 = no cap.
        /// </summary>
        public static List<OdFileEntry> PlanDiskCap(IList<OdCityFiles> cities, long capBytes, int protectBranch, int protectDay)
        {
            var plan = new List<OdFileEntry>();
            if (capBytes <= 0)
                return plan;
            long total = 0;
            foreach (OdCityFiles c in cities)
                foreach (OdFileEntry f in c.Files)
                    total += f.Bytes;
            if (total <= capBytes)
                return plan;
            var order = new List<OdCityFiles>(cities);
            order.Sort((a, b) =>
            {
                int c = a.Current.CompareTo(b.Current);                     // the current city last
                if (c != 0) return c;
                c = string.CompareOrdinal(a.LastSeen ?? string.Empty, b.LastSeen ?? string.Empty);   // least recently played first
                return c != 0 ? c : string.CompareOrdinal(a.Key, b.Key);
            });
            foreach (OdCityFiles c in order)
            {
                if (total <= capBytes)
                    break;
                var files = new List<OdFileEntry>(c.Files);
                files.Sort((a, b) => a.Day != b.Day ? a.Day.CompareTo(b.Day) : a.Branch.CompareTo(b.Branch));
                foreach (OdFileEntry f in files)
                {
                    if (total <= capBytes)
                        break;
                    if (c.Current && f.Branch == protectBranch && f.Day == protectDay)
                        continue;
                    plan.Add(f);
                    total -= f.Bytes;
                }
            }
            return plan;
        }
    }

    /// <summary>Summary of a city folder for the Cities list.</summary>
    public sealed class OdCityInfo
    {
        public string Key, Name = string.Empty, Source = string.Empty, Map = string.Empty, FirstSeen, LastSeen, GameVersion = string.Empty;
        public int Days, Files, Branches, FirstDay = -1, LastDay = -1, ActiveBranch;
        public long Bytes;
        public bool Current;
    }

    /// <summary>The data root: the city folders, their listing, deletion, legacy migration, and the retention that spans cities (per-city keep_days at start, the overall disk cap).</summary>
    public sealed class OdCities
    {
        public const string LegacyKey = "_legacy";

        public readonly string Root;
        /// <summary>The clock (UTC); tests replace it.</summary>
        public Func<DateTime> Now = () => DateTime.UtcNow;

        public OdCities(string root)
        {
            Root = root;
        }

        public bool HasDisk => !string.IsNullOrEmpty(Root);

        public string NowText() => Stamp(Now());

        public static string Stamp(DateTime utc) => utc.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

        /// <summary>Keys are folder names: lower case letters, digits and underscore only, so a key can never name a path outside the data root.</summary>
        public static bool IsValidKey(string key)
        {
            if (string.IsNullOrEmpty(key) || key.Length > 64)
                return false;
            foreach (char c in key)
                if (!((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '_'))
                    return false;
            return true;
        }

        public string DirOf(string key) => Path.Combine(Root, key);

        // ---------------------------------------------------------------- scanning ----

        private static IEnumerable<string> DayFiles(string dir)
        {
            if (!Directory.Exists(dir))
                yield break;
            foreach (string f in Directory.GetFiles(dir, OdStore.Prefix + "*" + OdStore.Suffix))
                yield return f;
        }

        public IEnumerable<string> CityKeys()
        {
            if (!HasDisk || !Directory.Exists(Root))
                yield break;
            foreach (string d in Directory.GetDirectories(Root))
            {
                string k = Path.GetFileName(d);
                if (IsValidKey(k))
                    yield return k;
            }
        }

        /// <summary>Every day file of a city folder with its size (temp files are not day files).</summary>
        public List<OdFileEntry> FilesOf(string key)
        {
            var list = new List<OdFileEntry>();
            foreach (string f in DayFiles(DirOf(key)))
            {
                if (!OdStore.TryParseFileName(Path.GetFileName(f), out int branch, out int day))
                    continue;
                long bytes = 0;
                try { bytes = new FileInfo(f).Length; } catch (IOException) { }
                list.Add(new OdFileEntry { City = key, Branch = branch, Day = day, Bytes = bytes });
            }
            return list;
        }

        /// <summary>Moves day files left in the data root by versions before city keys into the folder "_legacy" (a city that belongs to nobody), so they never mix with a city.</summary>
        public int MigrateLegacy()
        {
            if (!HasDisk || !Directory.Exists(Root))
                return 0;
            int moved = 0;
            try
            {
                string[] files = Directory.GetFiles(Root, OdStore.Prefix + "*" + OdStore.Suffix);
                if (files.Length == 0)
                    return 0;
                string dir = DirOf(LegacyKey);
                Directory.CreateDirectory(dir);
                foreach (string f in files)
                {
                    string to = Path.Combine(dir, Path.GetFileName(f));
                    if (File.Exists(to))
                        continue;
                    File.Move(f, to);
                    moved++;
                }
                if (OdCityMeta.Read(dir) == null)
                {
                    string now = NowText();
                    new OdCityMeta { Key = LegacyKey, Name = "Before city keys (unassigned)", Source = "legacy", FirstSeen = now, LastSeen = now, ActiveBranch = 1 }.Write(dir);
                }
                foreach (string tmp in Directory.GetFiles(Root, OdStore.Prefix + "*.tmp"))
                {
                    try { File.Delete(tmp); } catch (IOException) { }
                }
            }
            catch (Exception)
            {
                // a locked file stays where it is; the next start tries again
            }
            return moved;
        }

        /// <summary>All cities with data (or a city.json), the current one first, then the most recently played.</summary>
        public List<OdCityInfo> List(string currentKey)
        {
            var list = new List<OdCityInfo>();
            foreach (string key in CityKeys())
            {
                List<OdFileEntry> files = FilesOf(key);
                OdCityMeta m = OdCityMeta.Read(DirOf(key));
                if (files.Count == 0 && m == null)
                    continue;
                var i = new OdCityInfo { Key = key, Files = files.Count, Current = key == currentKey };
                if (m != null)
                {
                    i.Name = m.Name; i.Source = m.Source; i.Map = m.Map; i.FirstSeen = m.FirstSeen; i.LastSeen = m.LastSeen; i.GameVersion = m.GameVersion; i.ActiveBranch = m.ActiveBranch;
                }
                if (string.IsNullOrEmpty(i.Name))
                    i.Name = OdCityIdentity.CleanName(null, key);
                var days = new HashSet<int>();
                var branches = new HashSet<int>();
                foreach (OdFileEntry f in files)
                {
                    days.Add(f.Day);
                    branches.Add(f.Branch);
                    i.Bytes += f.Bytes;
                    if (i.FirstDay < 0 || f.Day < i.FirstDay) i.FirstDay = f.Day;
                    if (f.Day > i.LastDay) i.LastDay = f.Day;
                }
                i.Days = days.Count;
                i.Branches = branches.Count;
                list.Add(i);
            }
            list.Sort((a, b) =>
            {
                int c = b.Current.CompareTo(a.Current);
                if (c != 0) return c;
                c = string.CompareOrdinal(b.LastSeen ?? string.Empty, a.LastSeen ?? string.Empty);
                return c != 0 ? c : string.CompareOrdinal(a.Key, b.Key);
            });
            return list;
        }

        public long TotalBytes()
        {
            long total = 0;
            foreach (string key in CityKeys())
                foreach (OdFileEntry f in FilesOf(key))
                    total += f.Bytes;
            return total;
        }

        // ---------------------------------------------------------------- opening a city ----

        /// <summary>Binds the store to the city's folder (created when new), records the identity and that the city is being played now.</summary>
        public void Open(OdStore store, OdCityIdentity id)
        {
            store.Bind(HasDisk ? DirOf(id.Key) : null);
            OdCityMeta m = store.Meta;
            string now = NowText();
            m.Key = id.Key;
            m.Name = id.Name ?? m.Name;
            m.Map = id.Map ?? m.Map;
            m.Source = id.Source ?? m.Source;
            m.GameVersion = id.GameVersion ?? m.GameVersion;
            if (string.IsNullOrEmpty(m.FirstSeen))
                m.FirstSeen = now;
            m.LastSeen = now;
            store.SaveMeta();
        }

        // ---------------------------------------------------------------- deleting ----

        /// <summary>Deletes a city's recorded files and its folder when nothing else is in it (not the open one: the service clears that one through its store). Returns the bytes freed, or -1 for an unknown key.</summary>
        public long Delete(string key)
        {
            if (!HasDisk || !IsValidKey(key) || !Directory.Exists(DirOf(key)))
                return -1;
            long bytes = 0;
            foreach (OdFileEntry f in FilesOf(key))
                bytes += f.Bytes;
            // only what this mod wrote (day files of every timeline, their temp files, city.json) is deleted; a folder that holds anything else stays
            string dir = DirOf(key);
            foreach (string f in Directory.GetFiles(dir))
            {
                string n = Path.GetFileName(f).ToLowerInvariant();
                bool ours = n.StartsWith(OdStore.Prefix, StringComparison.Ordinal) && (n.EndsWith(OdStore.Suffix, StringComparison.Ordinal) || n.EndsWith(".tmp", StringComparison.Ordinal))
                    || n == OdCityMeta.FileName || n == OdCityMeta.FileName + ".tmp";
                if (ours)
                    File.Delete(f);
            }
            try { Directory.Delete(dir); } catch (IOException) { }
            return bytes;
        }

        /// <summary>Deletes every city folder except keepKey (null = all, the _legacy folder included). Returns the bytes freed.</summary>
        public long DeleteAllExcept(string keepKey)
        {
            long bytes = 0;
            foreach (string key in new List<string>(CityKeys()))
            {
                if (key == keepKey)
                    continue;
                long b = Delete(key);
                if (b > 0)
                    bytes += b;
            }
            return bytes;
        }

        // ---------------------------------------------------------------- retention across cities ----

        /// <summary>keep_days applied to EVERY city folder on disk by its own newest day (the open city is also kept by its store at every day rollover). Returns the files deleted.</summary>
        public int PruneAll(int keepDays, string exceptKey = null)
        {
            int n = 0;
            foreach (string key in CityKeys())
            {
                if (key == exceptKey)
                    continue;
                OdCityMeta m = OdCityMeta.Read(DirOf(key));
                var branches = m != null ? (IList<OdBranch>)m.Branches : new List<OdBranch>();
                IList<OdBranch> chainBranches = SynthesizeBranches(branches, FilesOf(key));
                foreach (OdFileEntry f in OdRetention.PlanKeepDays(FilesOf(key), chainBranches, m != null ? m.ActiveBranch : 0, keepDays))
                {
                    try { File.Delete(Path.Combine(DirOf(key), OdStore.FileName(f.Branch, f.Day))); n++; } catch (IOException) { }
                }
            }
            return n;
        }

        /// <summary>The branches of a city, completed for branches that have files but no entry (a lost city.json): parent = the next lower branch, fork = its first day.</summary>
        public static IList<OdBranch> SynthesizeBranches(IList<OdBranch> known, IList<OdFileEntry> files)
        {
            var list = new List<OdBranch>(known);
            var ids = new SortedSet<int>();
            var first = new Dictionary<int, int>();
            foreach (OdFileEntry f in files)
            {
                ids.Add(f.Branch);
                if (!first.TryGetValue(f.Branch, out int d) || f.Day < d)
                    first[f.Branch] = f.Day;
            }
            int prev = 0;
            foreach (int id in ids)
            {
                bool have = false;
                foreach (OdBranch b in list)
                    if (b.Id == id) { have = true; break; }
                if (!have)
                    list.Add(new OdBranch { Id = id, Parent = prev, ForkDay = first[id] });
                prev = id;
            }
            return list;
        }

        /// <summary>
        /// Enforces the overall disk cap over all cities: deletes the oldest days of the least recently played city first (see OdRetention.PlanDiskCap). The open city's files go through
        /// its store (so memory and the write queue stay consistent); a city left without day files is removed with its folder. Returns the bytes freed.
        /// </summary>
        public long EnforceCap(long capBytes, OdStore open, string openKey, int protectBranch, int protectDay)
        {
            if (!HasDisk || capBytes <= 0)
                return 0;
            var cities = new List<OdCityFiles>();
            foreach (string key in CityKeys())
            {
                OdCityMeta m = OdCityMeta.Read(DirOf(key));
                cities.Add(new OdCityFiles { Key = key, LastSeen = m != null ? m.LastSeen : null, Current = key == openKey, Meta = m, Files = FilesOf(key) });
            }
            List<OdFileEntry> plan = OdRetention.PlanDiskCap(cities, capBytes, protectBranch, protectDay);
            long freed = 0;
            var touched = new HashSet<string>();
            foreach (OdFileEntry f in plan)
            {
                touched.Add(f.City);
                if (f.City == openKey && open != null)
                {
                    open.ForgetDay(f.Branch, f.Day);
                    freed += f.Bytes;
                    continue;
                }
                try
                {
                    File.Delete(Path.Combine(DirOf(f.City), OdStore.FileName(f.Branch, f.Day)));
                    freed += f.Bytes;
                }
                catch (IOException) { }
            }
            foreach (string key in touched)
            {
                if (key == openKey)
                    continue;
                if (FilesOf(key).Count == 0)
                {
                    try { Directory.Delete(DirOf(key), true); } catch (IOException) { }
                }
            }
            return freed;
        }
    }
}
