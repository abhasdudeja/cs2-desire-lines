using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace CS2Od
{
    // The user-facing settings of the mod, game-free (docs/OPTIONS.md). One file on disk, one object in memory, one funnel (OdSettingsHub):
    //
    //   <DataRoot>/od_settings.json   recorder (enabled, interval, budget, days kept, classes) + overlay defaults + the first-run notice flags + the hidden demo switch
    //   OdUserSettings                the parsed form (validation, migration of older files, JSON writer)
    //   OdSettingsHub                 the static funnel: the game's options page (Ui/OdUiSettings.cs), the panel's Recorder tab (through OdService) and the recorder core all read
    //                                 and write through it, so they always show the same values
    //
    // The hotkey is NOT here: a rebindable key lives in the game's own input system (ProxyBinding) and is saved by the game in its settings store (ModsSettings/...).

    /// <summary>Defaults of the two 3D overlays (arcs and road flow), applied when the game starts; the overlays themselves are always OFF at start (docs/OD_WORLD.md, docs/OD_FLOW.md).</summary>
    public sealed class OdOverlayDefaults
    {
        public const int MinArcWidthPct = 25, MaxArcWidthPct = 400, DefaultArcWidthPct = 100;
        public const int MinArcOpacityPct = 10, MaxArcOpacityPct = 100, DefaultArcOpacityPct = 80;
        public const string DrapeLifted = "lifted", DrapeProjected = "projected";

        public int ArcWidthPct = DefaultArcWidthPct;
        public int ArcOpacityPct = DefaultArcOpacityPct;
        /// <summary>A ring at every zone centre.</summary>
        public bool Rings = true;
        /// <summary>"lifted" (curves at terrain height plus an offset) or "projected" (the game's projected decal style).</summary>
        public string Drape = DrapeLifted;

        public OdOverlayDefaults Clone() => (OdOverlayDefaults)MemberwiseClone();

        public void Sanitize()
        {
            ArcWidthPct = Math.Max(MinArcWidthPct, Math.Min(MaxArcWidthPct, ArcWidthPct));
            ArcOpacityPct = Math.Max(MinArcOpacityPct, Math.Min(MaxArcOpacityPct, ArcOpacityPct));
            Drape = string.Equals(Drape, DrapeProjected, StringComparison.OrdinalIgnoreCase) ? DrapeProjected : DrapeLifted;
        }
    }

    /// <summary>The recorded vehicle / person classes as the options page groups them (one switch per group). Every class of OdConst.AllClasses is in exactly one group.</summary>
    public sealed class OdClassGroup
    {
        public readonly string Id;
        public readonly string Label;
        public readonly string[] Classes;

        private OdClassGroup(string id, string label, params string[] classes)
        {
            Id = id;
            Label = label;
            Classes = classes;
        }

        public static readonly OdClassGroup[] All =
        {
            new OdClassGroup("pedestrian", "Pedestrians", "pedestrian"),
            new OdClassGroup("car", "Cars", "car"),
            new OdClassGroup("taxi", "Taxis", "taxi"),
            new OdClassGroup("bus", "Buses", "bus"),
            new OdClassGroup("truck", "Trucks", "truck"),
            new OdClassGroup("rail", "Trams, trains and subways", "tram", "train", "subway"),
            new OdClassGroup("water_air", "Ferries, ships and aircraft", "ferry", "ship", "aircraft"),
            new OdClassGroup("other", "Bicycles, service vehicles and other", "bicycle", "service", "other"),
        };

        public static OdClassGroup Find(string id)
        {
            foreach (OdClassGroup g in All)
                if (g.Id == id)
                    return g;
            return null;
        }

        /// <summary>True when the recorder records at least one class of the group.</summary>
        public bool IsOn(OdSettings s)
        {
            foreach (string c in Classes)
                if (s.WantsClass(c))
                    return true;
            return false;
        }

        /// <summary>Switches every class of the group on or off. Returns false (and changes nothing) when that would leave no class recorded at all.</summary>
        public bool Set(OdSettings s, bool on)
        {
            var list = new List<string>(s.Classes);
            if (on)
            {
                foreach (string c in Classes)
                    if (!list.Contains(c))
                        list.Add(c);
            }
            else
            {
                foreach (string c in Classes)
                    list.Remove(c);
            }
            if (list.Count == 0)
                return false;
            // keep the canonical order of OdConst.AllClasses so the file and the status read are stable
            var ordered = new List<string>();
            foreach (string c in OdConst.AllClasses)
                if (list.Contains(c))
                    ordered.Add(c);
            s.Classes = ordered.ToArray();
            return true;
        }
    }

    /// <summary>The whole content of od_settings.json. Parse never throws: a bad value falls back to its default and a broken file gives the defaults (LoadWarning says why).</summary>
    public sealed class OdUserSettings
    {
        public const string FileName = "od_settings.json";
        /// <summary>1 = the research builds (enabled, interval_min, keep_days, budget_ms, classes; no version key). 2 = this layout.</summary>
        public const int CurrentSchema = 2;

        public int SchemaVersion = CurrentSchema;
        public OdSettings Recorder = new OdSettings();
        public OdOverlayDefaults Overlay = new OdOverlayDefaults();
        /// <summary>The first-run notice was dismissed (the panel banner is gone for good).</summary>
        public bool NoticeDismissed;
        /// <summary>The one-time game notification was pushed (it is shown once per install, the panel banner stays until dismissed).</summary>
        public bool ToastShown;
        /// <summary>Advanced option: show the built-in demo city in the panel instead of the recorded trips. Off by default.</summary>
        public bool DemoData;

        /// <summary>True when these values were read from a file; false for the defaults of a first run.</summary>
        public bool LoadedFromFile;
        /// <summary>Schema of the file that was read (0 = there was none).</summary>
        public int LoadedSchema;
        public string LoadWarning;

        public bool IsFirstRun => !LoadedFromFile;

        // ------------------------------------------------------------------------------------------------ validation

        /// <summary>Clamps a recorder setting to its legal range (the options page and od_recorder_set share these limits). Returns the same object.</summary>
        public static OdSettings Sanitize(OdSettings s)
        {
            s.IntervalMin = Math.Max(OdConst.MinIntervalMin, Math.Min(OdConst.MaxIntervalMin, s.IntervalMin));
            s.KeepDays = Math.Max(1, Math.Min(OdConst.MaxKeepDays, s.KeepDays));
            s.MaxDiskMb = s.MaxDiskMb <= 0 ? 0 : Math.Max(OdConst.MinMaxDiskMb, Math.Min(OdConst.MaxMaxDiskMb, s.MaxDiskMb));
            if (double.IsNaN(s.BudgetMs) || double.IsInfinity(s.BudgetMs))
                s.BudgetMs = OdConst.DefaultBudgetMs;
            s.BudgetMs = Math.Round(Math.Max(OdConst.MinBudgetMs, Math.Min(OdConst.MaxBudgetMs, s.BudgetMs)), 2);
            var names = new List<string>();
            if (s.Classes != null)
                foreach (string c in s.Classes)
                {
                    string n = c == null ? null : c.Trim().ToLowerInvariant();
                    if (n != null && OdConst.ClassIndex(n) >= 0 && !names.Contains(n))
                        names.Add(n);
                }
            s.Classes = names.Count > 0 ? names.ToArray() : (string[])OdConst.DefaultClasses.Clone();
            return s;
        }

        public void Sanitize()
        {
            if (Recorder == null) Recorder = new OdSettings();
            if (Overlay == null) Overlay = new OdOverlayDefaults();
            Sanitize(Recorder);
            Overlay.Sanitize();
        }

        // ------------------------------------------------------------------------------------------------ parse / write

        /// <summary>Reads settings text. Handles the research builds' file (schema 1: no version key, no overlay block, no notice flags): its recorder values are kept as they are
        /// and the first-run notice counts as already seen (that user has been running the mod, nothing new is switched on for them).</summary>
        public static OdUserSettings Parse(string json)
        {
            var u = new OdUserSettings();
            object h;
            try
            {
                h = OdJsonReader.Parse(json);
            }
            catch (Exception ex)
            {
                u.LoadWarning = "settings file unreadable (" + ex.Message + "): defaults used";
                return u;
            }
            if (!(h is Dictionary<string, object>))
            {
                u.LoadWarning = "settings file is not a JSON object: defaults used";
                return u;
            }
            u.LoadedFromFile = true;
            bool hasVersion = OdJsonReader.Get(h, "schema_version") is double;
            u.LoadedSchema = hasVersion ? OdJsonReader.I(OdJsonReader.Get(h, "schema_version"), 1) : 1;
            if (u.LoadedSchema > CurrentSchema)
                u.LoadWarning = "settings file is from a newer version (schema " + u.LoadedSchema + "): unknown keys ignored";

            var r = new OdSettings
            {
                Enabled = OdJsonReader.B(OdJsonReader.Get(h, "enabled"), OdConst.DefaultEnabled),
                IntervalMin = OdJsonReader.I(OdJsonReader.Get(h, "interval_min"), OdConst.DefaultIntervalMin),
                KeepDays = OdJsonReader.I(OdJsonReader.Get(h, "keep_days"), OdConst.DefaultKeepDays),
                // added with the per-city data layout (schema stays 2): a file without it gets the default cap, 0 = no cap
                MaxDiskMb = OdJsonReader.I(OdJsonReader.Get(h, "max_disk_mb"), OdConst.DefaultMaxDiskMb),
                BudgetMs = OdJsonReader.D(OdJsonReader.Get(h, "budget_ms"), OdConst.DefaultBudgetMs),
            };
            if (OdJsonReader.Get(h, "classes") is List<object> cl)
            {
                var names = new List<string>();
                foreach (object c in cl)
                    names.Add(OdJsonReader.S(c));
                r.Classes = names.ToArray();       // Sanitize drops unknown names and falls back to the defaults when nothing valid is left
            }
            u.Recorder = r;

            object ov = OdJsonReader.Get(h, "overlay");
            if (ov is Dictionary<string, object>)
            {
                u.Overlay = new OdOverlayDefaults
                {
                    ArcWidthPct = OdJsonReader.I(OdJsonReader.Get(ov, "arc_width_pct"), OdOverlayDefaults.DefaultArcWidthPct),
                    ArcOpacityPct = OdJsonReader.I(OdJsonReader.Get(ov, "arc_opacity_pct"), OdOverlayDefaults.DefaultArcOpacityPct),
                    Rings = OdJsonReader.B(OdJsonReader.Get(ov, "rings"), true),
                    Drape = OdJsonReader.S(OdJsonReader.Get(ov, "drape")) ?? OdOverlayDefaults.DrapeLifted,
                };
            }
            u.DemoData = OdJsonReader.B(OdJsonReader.Get(h, "demo_data"), false);
            u.ToastShown = OdJsonReader.B(OdJsonReader.Get(h, "toast_shown"), false);
            bool hasNotice = OdJsonReader.Get(h, "notice_dismissed") is bool;
            u.NoticeDismissed = hasNotice ? OdJsonReader.B(OdJsonReader.Get(h, "notice_dismissed")) : u.LoadedSchema < 2;
            if (u.LoadedSchema < 2)
                u.ToastShown = true;
            u.Sanitize();
            return u;
        }

        public string ToJson()
        {
            Sanitize();
            var w = new OdJsonWriter();
            w.Obj().P("schema_version", CurrentSchema);
            w.P("enabled", Recorder.Enabled).P("interval_min", Recorder.IntervalMin).P("keep_days", Recorder.KeepDays).P("max_disk_mb", Recorder.MaxDiskMb).P("budget_ms", Recorder.BudgetMs, 2);
            w.Key("classes").Arr();
            foreach (string c in Recorder.Classes) w.Str(c);
            w.EndArr();
            w.Key("overlay").Obj().P("arc_width_pct", Overlay.ArcWidthPct).P("arc_opacity_pct", Overlay.ArcOpacityPct).P("rings", Overlay.Rings).P("drape", Overlay.Drape).EndObj();
            w.P("notice_dismissed", NoticeDismissed).P("toast_shown", ToastShown).P("demo_data", DemoData);
            w.EndObj();
            return w.ToString();
        }

        /// <summary>Reads a settings file. A missing file gives the first-run defaults (IsFirstRun); an unreadable one gives the defaults and a LoadWarning.</summary>
        public static OdUserSettings Load(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
                return new OdUserSettings();
            try
            {
                return Parse(File.ReadAllText(path, Encoding.UTF8));
            }
            catch (Exception ex)
            {
                return new OdUserSettings { LoadWarning = "settings file unreadable (" + ex.Message + "): defaults used" };
            }
        }

        /// <summary>Writes the file atomically (temp file, then replace). Returns null on success, else the error text.</summary>
        public string Save(string path)
        {
            if (string.IsNullOrEmpty(path))
                return null;
            try
            {
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir))
                    Directory.CreateDirectory(dir);
                string tmp = path + ".tmp";
                File.WriteAllText(tmp, ToJson(), new UTF8Encoding(false));
                if (File.Exists(path))
                    File.Replace(tmp, path, null);
                else
                    File.Move(tmp, path);
                LoadedFromFile = true;
                return null;
            }
            catch (Exception ex)
            {
                return "settings write: " + ex.Message;
            }
        }
    }

    /// <summary>
    /// The one funnel to the settings, shared by the options page, the panel and the recorder core (all on the game's main thread). Game-free.
    /// Init is called once by Mod.OnLoad with the data folder; tests call Reset.
    /// </summary>
    public static class OdSettingsHub
    {
        /// <summary>Folder of od_settings.json; null before Init (tests, or a host without a data folder).</summary>
        public static string Root { get; private set; }

        private static OdUserSettings s_user;

        /// <summary>True when the last Init found no settings file (the mod runs for the first time on this PC).</summary>
        public static bool FirstRun { get; private set; }

        public static string FilePath => string.IsNullOrEmpty(Root) ? null : Path.Combine(Root, OdUserSettings.FileName);

        /// <summary>The shared settings object (never null; defaults until Init).</summary>
        public static OdUserSettings User => s_user ?? (s_user = new OdUserSettings());

        /// <summary>Loads the file (or the first-run defaults when there is none) and, on a first run, writes it so the choice is explicit on disk. Returns the load warning or null.</summary>
        public static string Init(string root)
        {
            Root = root;
            s_user = OdUserSettings.Load(FilePath);
            FirstRun = s_user.IsFirstRun;
            string warning = s_user.LoadWarning;
            if (FilePath != null && (s_user.IsFirstRun || s_user.LoadedSchema < OdUserSettings.CurrentSchema || warning != null))
            {
                string err = s_user.Save(FilePath);   // first run, a migrated file or a repaired one: write the current layout
                if (err != null && warning == null)
                    warning = err;
            }
            return warning;
        }

        public static void Reset()
        {
            Root = null;
            s_user = null;
            FirstRun = false;
        }

        /// <summary>The settings object a recorder core with a settings file at this path should use: the shared one when it is the shared file, else a fresh read (tests, other stores).</summary>
        public static OdUserSettings For(string path)
        {
            if (path == null)
                return new OdUserSettings();
            if (s_user != null && FilePath != null && string.Equals(Path.GetFullPath(FilePath), Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase))
                return s_user;
            return OdUserSettings.Load(path);
        }

        private static OdService Live
        {
            get
            {
                OdService s = OdService.Instance;
                return s != null && (s.Store.HasDisk || (s.Core.Cities != null && s.Core.Cities.HasDisk)) ? s : null;
            }
        }

        /// <summary>The recorder settings now in force: the running recorder's when a city is loaded, else the saved ones.</summary>
        public static OdSettings Recorder
        {
            get
            {
                OdService s = Live;
                return s != null ? s.Core.Settings : User.Recorder;
            }
        }

        /// <summary>Changes the recorder settings: copies the current ones, lets <paramref name="change"/> edit the copy, clamps it to the legal ranges and applies it (through the running
        /// recorder when a city is loaded, which also saves the file; else straight into the file). Returns null or an error text; nothing is applied on an error.</summary>
        public static string UpdateRecorder(Action<OdSettings> change)
        {
            try
            {
                OdSettings next = Recorder.Clone();
                change(next);
                OdUserSettings.Sanitize(next);
                OdService svc = Live;
                if (svc != null)
                {
                    svc.Configure(new OdRecorderRequest { Enabled = next.Enabled, IntervalMin = next.IntervalMin, Classes = next.Classes, KeepDays = next.KeepDays, MaxDiskMb = next.MaxDiskMb, BudgetMs = next.BudgetMs });
                    return null;
                }
                User.Recorder = next;
                return User.Save(FilePath);
            }
            catch (Exception ex)
            {
                return ex.Message;
            }
        }

        /// <summary>Changes the overlay defaults and saves. Returns null or an error text.</summary>
        public static string UpdateOverlay(Action<OdOverlayDefaults> change)
        {
            OdOverlayDefaults next = User.Overlay.Clone();
            change(next);
            next.Sanitize();
            User.Overlay = next;
            return User.Save(FilePath);
        }

        public static bool NoticePending => !User.NoticeDismissed;
        public static bool DemoData => User.DemoData;

        public static string DismissNotice() => SetFlag(u => u.NoticeDismissed = true);
        public static string ShowNoticeAgain() => SetFlag(u => { u.NoticeDismissed = false; u.ToastShown = false; });
        public static string MarkToastShown() => SetFlag(u => u.ToastShown = true);
        public static string SetDemoData(bool on) => SetFlag(u => u.DemoData = on);

        private static string SetFlag(Action<OdUserSettings> set)
        {
            set(User);
            return User.Save(FilePath);
        }

        // ------------------------------------------------------------------------------------------------ clear data

        /// <summary>True for a day file of any timeline (od_day_N.jsonl.gz, od_day_N.bK.jsonl.gz) or its temp file.</summary>
        public static bool IsDayFile(string fileName)
        {
            if (string.IsNullOrEmpty(fileName)) return false;
            string n = fileName.ToLowerInvariant();
            return n.StartsWith("od_day_", StringComparison.Ordinal) && (n.EndsWith(".jsonl.gz", StringComparison.Ordinal) || n.EndsWith(".tmp", StringComparison.Ordinal));
        }

        /// <summary>True for the files this mod writes as recorded data: the day files (every timeline), their temp files and a city folder's city.json. od_settings.json and the exports are NOT included.</summary>
        public static bool IsRecordedDataFile(string fileName)
        {
            if (string.IsNullOrEmpty(fileName)) return false;
            string n = fileName.ToLowerInvariant();
            return IsDayFile(n) || n == OdCityMeta.FileName || n == OdCityMeta.FileName + ".tmp";
        }

        /// <summary>Deletes every recorded file (day files of every timeline, temp files, city.json) under <paramref name="root"/> (all sub folders, so the per-city layout is covered), then empty sub folders.
        /// od_settings.json and everything else stays. Returns the number of day files deleted. This is the sweep for leftovers; the cities themselves go through OdCities.DeleteAllExcept.</summary>
        public static int DeleteRecordedFiles(string root, out string error)
        {
            error = null;
            int n = 0;
            if (string.IsNullOrEmpty(root) || !Directory.Exists(root))
                return 0;
            try
            {
                foreach (string f in Directory.GetFiles(root, "*", SearchOption.AllDirectories))
                {
                    if (!IsRecordedDataFile(Path.GetFileName(f)))
                        continue;
                    try { File.Delete(f); if (IsDayFile(Path.GetFileName(f))) n++; }
                    catch (IOException ex) { error = ex.Message; }
                    catch (UnauthorizedAccessException ex) { error = ex.Message; }
                }
                var dirs = new List<string>(Directory.GetDirectories(root, "*", SearchOption.AllDirectories));
                dirs.Sort((a, b) => b.Length.CompareTo(a.Length));      // deepest first
                foreach (string d in dirs)
                {
                    try
                    {
                        if (Directory.GetFileSystemEntries(d).Length == 0)
                            Directory.Delete(d);
                    }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
            }
            catch (Exception ex)
            {
                error = ex.Message;
            }
            return n;
        }

        /// <summary>
        /// "Clear all recorded data" of the options page. It ends in the same code path as the panel's "Delete all data": OdService.Configure with DeleteCity = "all" (every city folder
        /// including _legacy, the loaded city cleared in memory and on disk; the confirm flag is set here because the options page asked for the confirmation itself). Without a running service
        /// the folders are deleted through OdCities directly. A last sweep removes leftover recorded files (a flat file in the root, a temp file). Settings are kept.
        /// Returns the number of day files that were deleted; error is set when something could not be removed.
        /// </summary>
        public static int ClearAllData(out string error)
        {
            error = null;
            int n = CountDayFiles(Root);
            OdService svc = Live;
            try
            {
                if (svc != null && svc.Core.Cities != null)
                    svc.Configure(new OdRecorderRequest { DeleteCity = "all", DeleteConfirmed = true });
                else if (svc != null)
                    svc.Configure(new OdRecorderRequest { ClearDay = "all", ClearConfirmed = true });       // the single-folder mode (no city folders)
                else if (!string.IsNullOrEmpty(Root))
                    new OdCities(Root).DeleteAllExcept(null);
            }
            catch (Exception ex)
            {
                error = ex.Message;
            }
            string sweepError;
            DeleteRecordedFiles(Root, out sweepError);
            if (error == null)
                error = sweepError;
            return n;
        }

        private static int CountDayFiles(string root)
        {
            if (string.IsNullOrEmpty(root) || !Directory.Exists(root))
                return 0;
            int n = 0;
            try
            {
                foreach (string f in Directory.GetFiles(root, "*", SearchOption.AllDirectories))
                    if (IsDayFile(Path.GetFileName(f)))
                        n++;
            }
            catch (Exception) { }
            return n;
        }
    }
}
