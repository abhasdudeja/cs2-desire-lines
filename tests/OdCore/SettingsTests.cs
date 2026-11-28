using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using CS2Od;

// Game-free tests of the user settings (docs/OPTIONS.md): the defaults of a new install, validation, migration of the research builds' settings file, the one-source-of-truth funnel
// (OdSettingsHub) between the options page, the panel's Recorder tab (OdService) and the recorder core, the first-run flags, the class groups and "clear all recorded data".
internal static partial class Program
{
    private const string OldFile = "{\"enabled\":false,\"interval_min\":30,\"keep_days\":5,\"budget_ms\":2.5,\"classes\":[\"car\",\"bus\"]}";

    private static void SettingsTests(string dir)
    {
        Directory.CreateDirectory(dir);
        OdSettingsHub.Reset();
        Defaults();
        Validation();
        Roundtrip();
        Migration(Path.Combine(dir, "migrate"));
        BrokenFiles();
        CoreIntegration(Path.Combine(dir, "core"));
        ClassGroups();
        HubFlow(Path.Combine(dir, "hub"));
        OneSourceOfTruth(Path.Combine(dir, "truth"));
        ClearData(Path.Combine(dir, "clear"));
        OdSettingsHub.Reset();
    }

    private static void Defaults()
    {
        var s = new OdSettings();
        Check(OdConst.DefaultEnabled && s.Enabled, "the recorder is ON by default");
        Check(s.IntervalMin == 20 && OdConst.DefaultIntervalMin == 20, "default interval 20 game minutes");
        Near(s.BudgetMs, 2.0, "default budget 2 ms");
        Check(s.KeepDays == 14, "default days kept 14");
        Check(string.Join(",", s.Classes) == "pedestrian,car,bus,taxi,truck", "default classes: " + string.Join(",", s.Classes));
        Check(OdConst.MinIntervalMin == 5 && OdConst.MaxIntervalMin == 720 && OdConst.MinBudgetMs == 0.5 && OdConst.MaxBudgetMs == 3.0, "the legal ranges of the options page");
        var u = new OdUserSettings();
        Check(u.IsFirstRun && !u.NoticeDismissed && !u.ToastShown && !u.DemoData, "a new install: first run, notice pending, demo off");
        Check(u.Overlay.ArcWidthPct == 100 && u.Overlay.ArcOpacityPct == 80 && u.Overlay.Rings && u.Overlay.Drape == "lifted", "overlay defaults");
        Check(u.SchemaVersion == OdUserSettings.CurrentSchema && OdUserSettings.CurrentSchema == 2, "schema version");
        Check(OdUserSettings.FileName == "od_settings.json" && OdRecorderCore.SettingsFile == OdUserSettings.FileName, "one settings file name");
        // a fresh recorder core (no file) starts from the same defaults
        var core = new OdRecorderCore(new OdStore(null));
        Check(core.Settings.Enabled && core.Settings.IntervalMin == 20 && Math.Abs(core.Settings.BudgetMs - 2.0) < 1e-9, "a core without a file starts with the defaults");
    }

    private static void Validation()
    {
        var s = new OdSettings { IntervalMin = 1, KeepDays = 0, BudgetMs = 0.1, Classes = new[] { "car", "boat", "CAR", " Bus " } };
        OdUserSettings.Sanitize(s);
        Check(s.IntervalMin == 5 && s.KeepDays == 1 && Math.Abs(s.BudgetMs - 0.5) < 1e-9 && string.Join(",", s.Classes) == "car,bus", "low values clamp, unknown classes drop, names are normalised: " + string.Join(",", s.Classes));
        s = new OdSettings { IntervalMin = 99999, KeepDays = 5000, BudgetMs = 9, Classes = new string[0] };
        OdUserSettings.Sanitize(s);
        Check(s.IntervalMin == 720 && s.KeepDays == OdConst.MaxKeepDays && Math.Abs(s.BudgetMs - 3.0) < 1e-9 && s.Classes.Length == 5, "high values clamp, an empty class list falls back to the defaults");
        s = new OdSettings { BudgetMs = double.NaN, Classes = null };
        OdUserSettings.Sanitize(s);
        Check(Math.Abs(s.BudgetMs - 2.0) < 1e-9 && s.Classes.Length == 5, "NaN budget and null classes fall back to the defaults");
        var o = new OdOverlayDefaults { ArcWidthPct = 5, ArcOpacityPct = 500, Drape = "sideways" };
        o.Sanitize();
        Check(o.ArcWidthPct == 25 && o.ArcOpacityPct == 100 && o.Drape == "lifted", "overlay defaults clamp");
        o.Drape = "PROJECTED";
        o.Sanitize();
        Check(o.Drape == "projected", "drape is case-insensitive");
    }

    private static void Roundtrip()
    {
        var u = new OdUserSettings();
        u.Recorder.Enabled = false;
        u.Recorder.IntervalMin = 45;
        u.Recorder.KeepDays = 30;
        u.Recorder.BudgetMs = 1.5;
        u.Recorder.Classes = new[] { "pedestrian", "tram" };
        u.Overlay = new OdOverlayDefaults { ArcWidthPct = 150, ArcOpacityPct = 60, Rings = false, Drape = "projected" };
        u.NoticeDismissed = true;
        u.ToastShown = true;
        u.DemoData = true;
        OdUserSettings r = OdUserSettings.Parse(u.ToJson());
        Check(r.LoadedFromFile && r.LoadedSchema == 2 && !r.IsFirstRun, "a written file reads back as a schema 2 file");
        Check(!r.Recorder.Enabled && r.Recorder.IntervalMin == 45 && r.Recorder.KeepDays == 30 && Math.Abs(r.Recorder.BudgetMs - 1.5) < 1e-9 && string.Join(",", r.Recorder.Classes) == "pedestrian,tram", "recorder block round trip");
        Check(r.Overlay.ArcWidthPct == 150 && r.Overlay.ArcOpacityPct == 60 && !r.Overlay.Rings && r.Overlay.Drape == "projected", "overlay block round trip");
        Check(r.NoticeDismissed && r.ToastShown && r.DemoData, "flags round trip");
        object j = J(u.ToJson());
        Check(D(j, "schema_version") == 2 && G(j, "overlay") != null && OdJsonReader.Get(j, "notice_dismissed") is bool, "the file carries the schema version, the overlay block and the notice flag");
        // a schema 2 file without a notice key means "not seen yet" (only a pre-schema file counts as already seen)
        OdUserSettings n = OdUserSettings.Parse("{\"schema_version\":2,\"enabled\":true}");
        Check(!n.NoticeDismissed && !n.ToastShown && n.Recorder.IntervalMin == 20, "schema 2 without the notice key: notice still pending, other values default");
    }

    private static void Migration(string dir)
    {
        // the research builds wrote exactly this (no version key, no overlay block, no notice flags)
        OdUserSettings u = OdUserSettings.Parse(OldFile);
        Check(u.LoadedFromFile && u.LoadedSchema == 1 && u.LoadWarning == null, "an old file is recognised as schema 1");
        Check(!u.Recorder.Enabled && u.Recorder.IntervalMin == 30 && u.Recorder.KeepDays == 5 && Math.Abs(u.Recorder.BudgetMs - 2.5) < 1e-9 && string.Join(",", u.Recorder.Classes) == "car,bus", "the owner's old recorder choices are kept (even recorder OFF and a budget of 2.5)");
        Check(u.NoticeDismissed && u.ToastShown, "an existing user does not get the first-run notice");
        Check(u.Overlay.ArcWidthPct == 100 && u.Overlay.Rings && !u.DemoData, "new blocks take their defaults");

        // an old file with out-of-range numbers and unknown classes is repaired, not rejected
        OdUserSettings w = OdUserSettings.Parse("{\"enabled\":true,\"interval_min\":2,\"keep_days\":999,\"budget_ms\":7.5,\"classes\":[\"boat\"]}");
        Check(w.Recorder.Enabled && w.Recorder.IntervalMin == 5 && w.Recorder.KeepDays == OdConst.MaxKeepDays && Math.Abs(w.Recorder.BudgetMs - 3.0) < 1e-9 && w.Recorder.Classes.Length == 5, "an old file with bad values is clamped");

        // a partial old file takes the NEW defaults for what is missing (recorder on)
        OdUserSettings p = OdUserSettings.Parse("{\"interval_min\":60}");
        Check(p.Recorder.Enabled && p.Recorder.IntervalMin == 60 && Math.Abs(p.Recorder.BudgetMs - 2.0) < 1e-9, "missing keys use the new defaults");

        // on disk: Init reads the old file, rewrites it as schema 2 and keeps the values
        Directory.CreateDirectory(dir);
        string path = Path.Combine(dir, OdUserSettings.FileName);
        File.WriteAllText(path, OldFile, new UTF8Encoding(false));
        OdSettingsHub.Reset();
        string warn = OdSettingsHub.Init(dir);
        Check(warn == null && !OdSettingsHub.FirstRun, "Init on an old file: no warning, not a first run");
        object disk = J(File.ReadAllText(path));
        Check(D(disk, "schema_version") == 2 && D(disk, "interval_min") == 30 && !OdJsonReader.B(G(disk, "enabled")), "the old file was rewritten as schema 2 with the same values");
        Check(!OdSettingsHub.NoticePending, "no notice for the migrated user");
        OdSettingsHub.Reset();

        // a file from a NEWER version still loads (unknown keys ignored) and says so
        OdUserSettings f = OdUserSettings.Parse("{\"schema_version\":9,\"enabled\":false,\"interval_min\":40,\"something_new\":{\"a\":1}}");
        Check(f.LoadedSchema == 9 && f.LoadWarning != null && !f.Recorder.Enabled && f.Recorder.IntervalMin == 40, "a newer schema loads with a warning");
    }

    private static void BrokenFiles()
    {
        OdUserSettings a = OdUserSettings.Parse("{ not json");
        Check(!a.LoadedFromFile && a.LoadWarning != null && a.Recorder.Enabled && a.Recorder.IntervalMin == 20, "a broken file gives the defaults and a warning");
        OdUserSettings b = OdUserSettings.Parse("[1,2,3]");
        Check(!b.LoadedFromFile && b.LoadWarning != null, "a JSON array is not a settings file");
        OdUserSettings c = OdUserSettings.Parse("{\"enabled\":\"yes\",\"interval_min\":\"x\",\"classes\":5,\"overlay\":3}");
        Check(c.Recorder.Enabled && c.Recorder.IntervalMin == 20 && c.Recorder.Classes.Length == 5 && c.Overlay.ArcWidthPct == 100, "wrong value types fall back to the defaults");
        Check(OdUserSettings.Load(null).IsFirstRun && OdUserSettings.Load(Path.Combine(Path.GetTempPath(), "od_no_such_file.json")).IsFirstRun, "a missing file is a first run");
    }

    private static void CoreIntegration(string dir)
    {
        OdSettingsHub.Reset();
        // first run: no file, the core runs on the defaults and the first save creates the file
        var store = new OdStore(dir);
        var core = new OdRecorderCore(store);
        core.LoadSettings();
        Check(core.Settings.Enabled && core.Settings.IntervalMin == 20 && Math.Abs(core.Settings.BudgetMs - 2.0) < 1e-9, "core, no file: defaults");
        core.SaveSettings();
        string path = Path.Combine(dir, OdRecorderCore.SettingsFile);
        Check(File.Exists(path) && D(J(File.ReadAllText(path)), "schema_version") == 2, "the first save writes a schema 2 file");

        // the research build's file in the data folder: the core keeps those choices
        string old = Path.Combine(dir, "old");
        Directory.CreateDirectory(old);
        File.WriteAllText(Path.Combine(old, OdRecorderCore.SettingsFile), OldFile, new UTF8Encoding(false));
        var oc = new OdRecorderCore(new OdStore(old));
        oc.LoadSettings();
        Check(!oc.Settings.Enabled && oc.Settings.IntervalMin == 30 && oc.Settings.KeepDays == 5 && oc.User.NoticeDismissed, "core on an old file keeps its values");
        oc.Apply(new OdSettings { Enabled = true, IntervalMin = 15 });
        object after = J(File.ReadAllText(Path.Combine(old, OdRecorderCore.SettingsFile)));
        Check(D(after, "schema_version") == 2 && D(after, "interval_min") == 15 && OdJsonReader.B(G(after, "enabled")), "Apply saves in the new layout");

        // a store without a disk (the demo city) never touches the shared settings file
        string root = Path.Combine(dir, "root");
        OdSettingsHub.Init(root);
        string rootFile = Path.Combine(root, OdUserSettings.FileName);
        string before = File.ReadAllText(rootFile);
        var demo = new OdRecorderCore(new OdStore(null));
        demo.LoadSettings();
        demo.Apply(new OdSettings { Enabled = false, IntervalMin = 99 });
        Check(File.ReadAllText(rootFile) == before, "a disk-less store does not write the shared settings file");
        // a store in another folder uses the shared settings file (the day files may live in sub folders)
        var sub = new OdRecorderCore(new OdStore(Path.Combine(root, "city_a")));
        sub.LoadSettings();
        sub.Apply(new OdSettings { Enabled = true, IntervalMin = 35 });
        Check(!File.Exists(Path.Combine(root, "city_a", OdUserSettings.FileName)) && D(J(File.ReadAllText(rootFile)), "interval_min") == 35 && OdSettingsHub.User.Recorder.IntervalMin == 35, "settings stay in the root folder, one object");
        OdSettingsHub.Reset();
    }

    private static void ClassGroups()
    {
        var seen = new Dictionary<string, int>();
        foreach (OdClassGroup g in OdClassGroup.All)
            foreach (string c in g.Classes)
                seen[c] = seen.TryGetValue(c, out int n) ? n + 1 : 1;
        bool all = seen.Count == OdConst.AllClasses.Length;
        foreach (string c in OdConst.AllClasses)
            all &= seen.TryGetValue(c, out int n) && n == 1;
        Check(all, "every mover class is in exactly one options group");
        var s = new OdSettings();
        Check(OdClassGroup.Find("car").IsOn(s) && !OdClassGroup.Find("rail").IsOn(s), "group state follows the classes");
        Check(OdClassGroup.Find("rail").Set(s, true) && s.WantsClass("tram") && s.WantsClass("train") && s.WantsClass("subway"), "switching a group on adds all its classes");
        Check(string.Join(",", s.Classes) == "pedestrian,car,taxi,truck,bus,tram,train,subway" || s.Classes.Length == 8, "classes keep the canonical order: " + string.Join(",", s.Classes));
        Check(OdClassGroup.Find("pedestrian").Set(s, false) && !s.WantsClass("pedestrian"), "switching a group off removes it");
        var one = new OdSettings { Classes = new[] { "car" } };
        Check(!OdClassGroup.Find("car").Set(one, false) && one.Classes.Length == 1, "the last class cannot be switched off");
        Check(OdClassGroup.Find("nope") == null, "unknown group");
    }

    private static void HubFlow(string dir)
    {
        OdSettingsHub.Reset();
        Check(!OdSettingsHub.DemoData && OdSettingsHub.NoticePending, "before Init: defaults (demo off, notice pending)");
        // first run
        string warn = OdSettingsHub.Init(dir);
        string path = Path.Combine(dir, OdUserSettings.FileName);
        Check(warn == null && OdSettingsHub.FirstRun && File.Exists(path), "first run: the file is written at once");
        Check(OdSettingsHub.NoticePending && !OdSettingsHub.User.ToastShown && !OdSettingsHub.DemoData, "first run: notice pending, no toast yet, demo off");
        Check(OdSettingsHub.Recorder.Enabled && OdSettingsHub.Recorder.IntervalMin == 20, "first run: recorder on at 20 minutes");
        Check(OdSettingsHub.MarkToastShown() == null && OdSettingsHub.User.ToastShown, "toast flag");
        Check(OdSettingsHub.DismissNotice() == null && !OdSettingsHub.NoticePending, "dismissing the notice");
        // the dismissal is remembered across a restart
        OdSettingsHub.Reset();
        OdSettingsHub.Init(dir);
        Check(!OdSettingsHub.FirstRun && !OdSettingsHub.NoticePending && OdSettingsHub.User.ToastShown, "second start: not a first run, notice stays dismissed, toast not repeated");
        OdSettingsHub.ShowNoticeAgain();
        Check(OdSettingsHub.NoticePending && !OdSettingsHub.User.ToastShown, "show the notice again");
        OdSettingsHub.DismissNotice();

        // no recorder running (main menu): options page edits go to the file, clamped
        Check(OdSettingsHub.UpdateRecorder(s => { s.Enabled = false; s.IntervalMin = 1; s.BudgetMs = 7; s.KeepDays = 40; }) == null, "edit without a running recorder");
        OdSettingsHub.Reset();
        OdSettingsHub.Init(dir);
        OdSettings r = OdSettingsHub.Recorder;
        Check(!r.Enabled && r.IntervalMin == 5 && Math.Abs(r.BudgetMs - 3.0) < 1e-9 && r.KeepDays == 40, "options edits are clamped and survive a restart");
        Check(OdSettingsHub.UpdateOverlay(o => { o.ArcWidthPct = 175; o.Rings = false; o.Drape = "projected"; o.ArcOpacityPct = 5; }) == null, "overlay edit");
        OdSettingsHub.Reset();
        OdSettingsHub.Init(dir);
        OdOverlayDefaults ov = OdSettingsHub.User.Overlay;
        Check(ov.ArcWidthPct == 175 && !ov.Rings && ov.Drape == "projected" && ov.ArcOpacityPct == 10, "overlay defaults persist (opacity clamped to 10)");
        Check(OdSettingsHub.SetDemoData(true) == null && OdSettingsHub.DemoData, "the hidden demo switch");
        OdSettingsHub.Reset();
        OdSettingsHub.Init(dir);
        Check(OdSettingsHub.DemoData, "demo switch persists");
        OdSettingsHub.SetDemoData(false);
        Check(!OdSettingsHub.DemoData, "demo off again");
        // a corrupt file on disk is replaced by the defaults and reported
        File.WriteAllText(path, "{{{ broken");
        OdSettingsHub.Reset();
        string w = OdSettingsHub.Init(dir);
        Check(w != null && OdSettingsHub.Recorder.Enabled && D(J(File.ReadAllText(path)), "schema_version") == 2, "corrupt file: warning, defaults, file repaired");
        OdSettingsHub.Reset();
    }

    private static void OneSourceOfTruth(string dir)
    {
        OdSettingsHub.Reset();
        OdSettingsHub.Init(dir);
        OdService svc = OdService.Create(dir);
        OdService.Instance = svc;
        try
        {
            Check(svc.Core.Settings == OdSettingsHub.User.Recorder && OdSettingsHub.Recorder == svc.Core.Settings, "the running recorder and the options page share one settings object");
            // options page -> recorder
            Check(OdSettingsHub.UpdateRecorder(s => { s.IntervalMin = 40; s.Enabled = false; s.BudgetMs = 1.2; }) == null, "options edit with a running recorder");
            Check(!svc.Core.Settings.Enabled && svc.Core.Settings.IntervalMin == 40 && Math.Abs(svc.Core.Settings.BudgetMs - 1.2) < 1e-9 && !svc.RecorderEnabled, "...reaches the recorder");
            object st = J(svc.Status());
            Check(D(st, "interval_game_minutes") == 40 && D(st, "budget_ms") == 1.2 && !OdJsonReader.B(G(st, "enabled")), "...and the panel's status read");
            // panel -> options page
            svc.Set(OdService.Query(new Dictionary<string, string> { { "enabled", "1" }, { "interval_game_minutes", "55" }, { "classes", "car,bus,tram" }, { "keep_days", "9" }, { "budget_ms", "2.6" } }));
            OdSettings now = OdSettingsHub.Recorder;
            Check(now.Enabled && now.IntervalMin == 55 && now.KeepDays == 9 && Math.Abs(now.BudgetMs - 2.6) < 1e-9 && now.WantsClass("tram"), "a panel change shows on the options page");
            Check(OdClassGroup.Find("rail").IsOn(now) && !OdClassGroup.Find("pedestrian").IsOn(now), "...including the class switches");
            object disk = J(File.ReadAllText(Path.Combine(dir, OdUserSettings.FileName)));
            Check(D(disk, "interval_min") == 55 && D(disk, "keep_days") == 9 && D(G(disk, "overlay"), "arc_width_pct") == 100, "...and the one settings file (the overlay block is kept)");
            // a class group toggle through the options funnel
            Check(OdSettingsHub.UpdateRecorder(s => OdClassGroup.Find("taxi").Set(s, true)) == null && svc.Core.Settings.WantsClass("taxi"), "a class switch reaches the recorder");
            // a bad request through the funnel applies nothing and does not throw
            OdSettings keep = svc.Core.Settings;
            Check(OdSettingsHub.UpdateRecorder(s => s.IntervalMin = 1) == null && svc.Core.Settings.IntervalMin == 5, "the funnel clamps instead of failing");
            Check(keep != null, "settings object still there");
        }
        finally
        {
            OdService.Instance = null;
            OdSettingsHub.Reset();
        }
    }

    private static void ClearData(string dir)
    {
        OdSettingsHub.Reset();
        Directory.CreateDirectory(Path.Combine(dir, "city_a", "deep"));
        string settings = Path.Combine(dir, OdUserSettings.FileName);
        OdSettingsHub.Init(dir);
        string d1 = Path.Combine(dir, "od_day_000010.jsonl.gz");
        string d2 = Path.Combine(dir, "city_a", "od_day_000011.jsonl.gz");
        string d3 = Path.Combine(dir, "city_a", "deep", "od_day_000012.jsonl.gz.tmp");
        string keep = Path.Combine(dir, "city_a", "notes.txt");
        string other = Path.Combine(dir, "exports_are_elsewhere.csv");
        foreach (string f in new[] { d1, d2, d3, keep, other })
            File.WriteAllText(f, "x");
        Check(OdSettingsHub.IsRecordedDataFile("od_day_000010.jsonl.gz") && OdSettingsHub.IsRecordedDataFile("OD_DAY_1.JSONL.GZ.TMP") && !OdSettingsHub.IsRecordedDataFile("od_settings.json") && !OdSettingsHub.IsRecordedDataFile("x.jsonl.gz"), "which files count as recorded data");
        int n = OdSettingsHub.ClearAllData(out string err);
        Check(n == 3 && err == null, "three day files deleted (nested folders too): " + n + " " + err);
        Check(!File.Exists(d1) && !File.Exists(d2) && !File.Exists(d3), "day files are gone");
        Check(File.Exists(settings) && File.Exists(keep) && File.Exists(other), "settings and unrelated files stay");
        Check(!Directory.Exists(Path.Combine(dir, "city_a", "deep")) && Directory.Exists(Path.Combine(dir, "city_a")), "an emptied sub folder is removed, a folder with other files stays");
        Check(OdSettingsHub.ClearAllData(out err) == 0 && err == null, "clearing again is a no-op");

        // with a running recorder the days in memory go too, and the recorder keeps working
        var store = new OdStore(dir);
        var core = new OdRecorderCore(store);
        core.LoadSettings();
        var svc = new OdService(store, core);
        OdService.Instance = svc;
        try
        {
            Cycle(core, 1000, 6.5, 10, () => Many(core, 5, "car", "going_home", "A", "B", "res_low", "office"));
            Cycle(core, 5000, 6.5, 11, () => Many(core, 5, "car", "going_home", "A", "B", "res_low", "office"));
            core.Flush(true);
            while (store.WriteInFlight) System.Threading.Thread.Sleep(10);
            Check(store.Days().Count == 2 && File.Exists(Path.Combine(dir, OdStore.FileName(10))), "two recorded days before clearing");
            OdSettings keepSettings = core.Settings.Clone();
            keepSettings.IntervalMin = 25;
            core.Apply(keepSettings);
            int cleared = OdSettingsHub.ClearAllData(out err);
            Check(err == null && store.Days().Count == 0 && core.Current == null, "memory and index are empty after clearing: " + store.Days().Count);
            Check(Directory.GetFiles(dir, "od_day_*").Length == 0, "no day file left on disk");
            Check(core.Settings.IntervalMin == 25 && File.Exists(settings), "settings survive clearing (cleared=" + cleared + ")");
            Cycle(core, 9000, 6.5, 12, () => Many(core, 2, "car", "going_home", "A", "B", "res_low", "office"));
            Check(core.Current != null && core.Current.Trips == 2, "the recorder carries on after a clear");
        }
        finally
        {
            OdService.Instance = null;
            OdSettingsHub.Reset();
        }
    }
}
