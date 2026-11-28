using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using CS2Od;

// Tests of the per-city data layout, the timelines (branches) and the retention / disk cap that span cities, and the scale test. Part of the OdCore self test
// (see Program.cs); everything is game-free and works on temporary folders.
internal static partial class Program
{
    private static readonly Guid GuidA = Guid.Parse("11111111-2222-3333-4444-555555555555");
    private static readonly Guid GuidB = Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee");
    private static readonly Guid GuidC = Guid.Parse("01234567-89ab-cdef-0123-456789abcdef");

    private static OdCityIdentity IdOf(Guid g, string name) => OdCityIdentity.FromSession(g, name, "Test Map", "1.5.0f1");

    /// <summary>Frame of an hour of a game day (the game has 262,144 frames per day).</summary>
    private static long Fr(int day, double hour) => (long)(day * 262144L + hour / 24.0 * 262144.0);

    private static DateTime _clock = new DateTime(2026, 11, 1, 10, 0, 0, DateTimeKind.Utc);

    private static OdService NewCityService(string root)
    {
        OdService svc = OdService.Create(root, () => _clock);
        svc.Core.Settings.Enabled = true;
        svc.CityActive = true;
        return svc;
    }

    private static void Tick(int minutes = 60) { _clock = _clock.AddMinutes(minutes); }

    private static void CityCycle(OdRecorderCore core, int day, double hour, int trips, string line = "")
    {
        long frame = Fr(day, hour);
        core.BeginCycle(frame, hour, day, Zones());
        Many(core, trips, "car", "going_home", "A", "B", "res_low", "office", line);
        core.EndCycle(1.0, 0.5, 2, 16);
    }

    private static void FlushAndWait(OdRecorderCore core)
    {
        core.Flush(true);
        core.Store.WaitForWrites(10000);
    }

    private static OdDay DiskDay(string cityDir, int branch, int day)
    {
        var s = new OdStore(null);
        s.Bind(cityDir);
        s.ViewBranch = branch;
        return s.Get(day, false);
    }

    private static string CityDir(OdService svc, Guid g) => Path.Combine(svc.Core.Cities.Root, g.ToString("N"));

    // ------------------------------------------------------------------------------------------------------------------------ identity
    private static void CityIdentityTests()
    {
        Check(OdCityIdentity.FromSession(Guid.Empty, "x", "m", "v") == null, "an empty session id is no identity");
        OdCityIdentity a = IdOf(GuidA, "  Springfield  ");
        Check(a.Key == "11111111222233334444555555555555" && a.Name == "Springfield" && a.Source == "session" && OdCities.IsValidKey(a.Key), "session key is the 32 hex digits: " + a.Key);
        Check(IdOf(GuidA, "Renamed").Key == a.Key, "a rename keeps the key");
        Check(IdOf(GuidB, "Springfield").Key != a.Key, "another session is another city even with the same name");
        Check(OdCityIdentity.FromSession(GuidC, null, null, null).Name == "City 01234567", "an empty name gets a readable stand-in: " + OdCityIdentity.FromSession(GuidC, null, null, null).Name);
        OdCityIdentity f1 = OdCityIdentity.FromNameAndMap("Springfield", "Bay Area", "1.5"), f2 = OdCityIdentity.FromNameAndMap(" springfield ", "BAY AREA", "1.5");
        Check(f1.Key == f2.Key && f1.Key.StartsWith("fb_") && f1.Source == "name+map" && OdCities.IsValidKey(f1.Key), "fallback key from name + map is stable and case-insensitive: " + f1.Key);
        Check(OdCityIdentity.FromNameAndMap("Springfield", "Other Map", "1.5").Key != f1.Key, "the map is part of the fallback key");
        Check(OdCityIdentity.FromNameAndMap("", "  ", "1.5") == null, "no name and no map: no identity");
        string[] bad = { null, "", "../x", "a/b", "A", "a b", "a.b", "a\\b", new string('a', 65), "x:y" };
        foreach (string k in bad)
            Check(!OdCities.IsValidKey(k), "invalid key: " + (k ?? "null"));
        Check(OdCities.IsValidKey("abc_123") && OdCities.IsValidKey("_legacy") && OdCities.IsValidKey(a.Key), "valid keys");
        Check(OdStore.FileName(10) == "od_day_000010.jsonl.gz" && OdStore.FileName(1, 10) == OdStore.FileName(10) && OdStore.FileName(2, 7) == "od_day_000007.b2.jsonl.gz", "file names");
        Check(OdStore.TryParseFileName("od_day_000007.b2.jsonl.gz", out int b, out int d) && b == 2 && d == 7, "parse a branch file name");
        Check(OdStore.TryParseFileName("od_day_000042.jsonl.gz", out b, out d) && b == 1 && d == 42, "parse a branch 1 file name");
        Check(!OdStore.TryParseFileName("od_day_000007.b1.jsonl.gz", out _, out _) && !OdStore.TryParseFileName("od_day_000007.bx.jsonl.gz", out _, out _) && !OdStore.TryParseFileName("od_day_x.jsonl.gz", out _, out _)
              && !OdStore.TryParseFileName("other.jsonl.gz", out _, out _) && !OdStore.TryParseFileName("od_day_000007.jsonl.gz.tmp", out _, out _), "file names that are not day files");
    }

    // ------------------------------------------------------------------------------------------------------------------------ layout, two cities
    private static void CityLayoutTests(string root)
    {
        OdService svc = NewCityService(root);
        OdRecorderCore core = svc.Core;
        Check(core.NeedsCity && core.CityKey == null && !core.CycleDue(1000), "no city bound yet: no cycle is due");
        Check(core.IdleReason.Contains("identity"), "idle reason while the identity is unknown: " + core.IdleReason);
        Check(J(svc.Days()) is object && Count(J(svc.Days()), "days") == 0, "nothing is listed before a city is bound");

        // ---- city A
        Check(core.BindCity(IdOf(GuidA, "Alpha")), "binding a city re-opens the store");
        Check(!core.BindCity(IdOf(GuidA, "Alpha")), "the same city again changes nothing");
        string dirA = CityDir(svc, GuidA);
        Check(Directory.Exists(dirA) && File.Exists(Path.Combine(dirA, "city.json")), "city folder and city.json exist");
        object meta = J(File.ReadAllText(Path.Combine(dirA, "city.json")));
        Check(S(meta, "key") == GuidA.ToString("N") && S(meta, "name") == "Alpha" && S(meta, "first_seen") == "2026-11-01T10:00:00Z" && S(meta, "last_seen") == "2026-11-01T10:00:00Z" && S(meta, "game_version") == "1.5.0f1" && S(meta, "map") == "Test Map",
            "city.json holds key, name, first / last seen, game version: " + File.ReadAllText(Path.Combine(dirA, "city.json")));
        CityCycle(core, 10, 6.5, 100);
        FlushAndWait(core);
        Check(File.Exists(Path.Combine(dirA, "od_day_000010.jsonl.gz")), "the day file is inside the city folder");
        Check(Directory.GetFiles(root, "od_day_*").Length == 0, "no day file in the data root");
        core.Apply(core.Settings.Clone());
        Check(File.Exists(Path.Combine(root, OdRecorderCore.SettingsFile)), "od_settings.json stays in the data root (global)");

        // ---- city B, later
        Tick(120);
        core.Store.WaitForWrites(10000);
        Check(core.BindCity(IdOf(GuidB, "Beta")), "another city re-opens the store");
        string dirB = CityDir(svc, GuidB);
        Check(core.Current == null && core.Cycle == null && svc.Store.Directory == dirB, "after a city change nothing of the old city is in progress");
        Check(Count(J(svc.Days()), "days") == 0, "the new city lists none of the old city's days");
        CityCycle(core, 10, 6.5, 7);              // the same game day number as city A
        FlushAndWait(core);
        Check(File.Exists(Path.Combine(dirB, "od_day_000010.jsonl.gz")) && File.Exists(Path.Combine(dirA, "od_day_000010.jsonl.gz")), "day 10 of both cities, each in its own folder");
        Check(DiskDay(dirA, 1, 10).Trips == 100 && DiskDay(dirB, 1, 10).Trips == 7, "the two cities' day 10 never share counts: A " + DiskDay(dirA, 1, 10).Trips + " B " + DiskDay(dirB, 1, 10).Trips);
        object daysB = J(svc.Days());
        Check(Count(daysB, "days") == 1 && D(daysB, "days", "0", "trips") == 7 && S(daysB, "city", "name") == "Beta" && S(daysB, "city", "key") == GuidB.ToString("N"), "reads list only the current city: " + svc.Days().Substring(0, 200));
        object mB = J(svc.Matrix(OdService.Query(new Dictionary<string, string> { { "day", "10" } })));
        Near(D(mB, "totals", "trips"), 7, "matrix of the current city");

        // ---- back to A: A's numbers are intact, first seen kept, last seen moved
        Tick(60);
        core.Store.WaitForWrites(10000);
        Check(core.BindCity(IdOf(GuidA, "Alpha renamed")), "back to city A");
        object daysA = J(svc.Days());
        Check(Count(daysA, "days") == 1 && D(daysA, "days", "0", "trips") == 100, "city A is back with its own day: " + D(daysA, "days", "0", "trips"));
        meta = J(File.ReadAllText(Path.Combine(dirA, "city.json")));
        Check(S(meta, "first_seen") == "2026-11-01T10:00:00Z" && string.CompareOrdinal(S(meta, "last_seen"), "2026-11-01T13:00:00Z") == 0 && S(meta, "name") == "Alpha renamed",
            "first seen kept, last seen updated, name follows a rename: " + File.ReadAllText(Path.Combine(dirA, "city.json")));

        // ---- the Cities list
        object cities = J(svc.Cities());
        Check(Count(cities, "cities") == 2 && S(cities, "current") == GuidA.ToString("N") && OdJsonReader.B(G(cities, "cities", "0", "current")) && S(cities, "cities", "0", "name") == "Alpha renamed"
              && S(cities, "cities", "1", "name") == "Beta" && D(cities, "cities", "0", "days") == 1 && D(cities, "cities", "1", "bytes") > 0 && D(cities, "total_bytes") > 0, "Cities lists both, the current one first: " + svc.Cities());
        Check(S(cities, "cities", "1", "last_seen") == "2026-11-01T12:00:00Z" || string.CompareOrdinal(S(cities, "cities", "1", "last_seen"), "2026-11-01T10:00:00Z") > 0, "last played of the other city");

        // ---- a load whose identity is not known yet waits and shows nothing
        core.BindCity(null);
        Check(core.CityKey == null && !core.CycleDue(Fr(11, 1)) && Count(J(svc.Days()), "days") == 0 && core.IdleReason.Contains("identity"), "no identity: waits, no data shown, no cycle");
        Check(core.BindCity(IdOf(GuidB, "Beta")) && D(J(svc.Days()), "days", "0", "trips") == 7, "the identity arrives: recording resumes in that city's folder");

        // ---- a city change in the middle of a cycle drops the cycle and keeps the counts written so far
        core.BeginCycle(Fr(10, 9), 9.0, 10, Zones());
        Many(core, 5, "car", "going_home", "A", "B", "res_low", "office");
        Check(core.Cycle != null, "a cycle is in progress");
        core.BindCity(IdOf(GuidA, "Alpha"));
        Check(core.Cycle == null && core.Current == null, "a city change aborts the cycle in progress");
        core.Store.WaitForWrites(10000);
        Check(DiskDay(dirB, 1, 10).Trips == 12, "the day of the old city was flushed, nothing lost: " + DiskDay(dirB, 1, 10).Trips);
        Check(DiskDay(dirA, 1, 10).Trips == 100, "and nothing leaked into the new city");
    }

    // ------------------------------------------------------------------------------------------------------------------------ timelines
    private static void BranchTests(string root)
    {
        OdService svc = NewCityService(root);
        OdRecorderCore core = svc.Core;
        OdStore store = svc.Store;
        core.BindCity(IdOf(GuidA, "Alpha"));
        string dir = CityDir(svc, GuidA);
        CityCycle(core, 10, 6.5, 10);
        CityCycle(core, 11, 6.5, 20);
        CityCycle(core, 12, 6.5, 30);
        CityCycle(core, 12, 18.0, 5);
        FlushAndWait(core);
        Check(store.WriteBranch == 1 && store.Branches().Count == 1 && core.BranchNotice == null, "one timeline so far");

        // ---- an older save of the same city is loaded: day 11, a frame before the last recorded one
        core.OnReload();
        CityCycle(core, 11, 12.0, 3);
        Check(core.Current.Branch == 2 && core.Current.Day == 11 && core.Current.Trips == 3, "time went back: a new branch, counting from zero: branch " + core.Current.Branch + " trips " + core.Current.Trips);
        Check(core.BranchNotice != null && core.BranchNotice.Contains("branch 2"), "the notice says so: " + core.BranchNotice);
        FlushAndWait(core);
        Check(File.Exists(Path.Combine(dir, "od_day_000011.b2.jsonl.gz")) && File.Exists(Path.Combine(dir, "od_day_000011.jsonl.gz")) && File.Exists(Path.Combine(dir, "od_day_000012.jsonl.gz")), "branch 2 has its own file, branch 1's files are untouched");
        Check(DiskDay(dir, 1, 11).Trips == 20 && DiskDay(dir, 1, 12).Trips == 35 && DiskDay(dir, 2, 11).Trips == 3, "the two timelines' day 11 hold their own counts");
        List<OdDayInfo> view = store.Days();
        Check(view.Count == 2 && view[0].Day == 10 && view[0].Branch == 1 && view[1].Day == 11 && view[1].Branch == 2, "the newest branch's view: day 10 from the parent, day 11 from branch 2 (days after the fork of branch 1 are not mixed in): "
              + string.Join(",", view.ConvertAll(x => x.Day + "/b" + x.Branch)));
        object days = J(svc.Days());
        Check(Count(days, "branches") == 2 && D(days, "branch") == 2 && D(days, "days", "1", "branch") == 2 && D(days, "days", "1", "trips") == 3 && D(days, "branches", "1", "parent") == 1 && D(days, "branches", "1", "fork_day") == 11
              && OdJsonReader.B(G(days, "branches", "1", "active")) && D(days, "branches", "0", "days") == 3, "od_days lists the branches: " + svc.Days().Substring(0, Math.Min(900, svc.Days().Length)));
        Near(D(J(svc.Matrix(OdService.Query(new Dictionary<string, string> { { "day", "latest" } }))), "totals", "trips"), 3, "reads default to the newest branch");
        Near(D(J(svc.Matrix(OdService.Query(new Dictionary<string, string> { { "day", "all" } }))), "totals", "trips"), 13, "day=all of the newest branch: day 10 (10) + day 11 of branch 2 (3)");

        // ---- the older timeline can still be read
        svc.Configure(new OdRecorderRequest { ViewBranch = 1 });
        Check(store.Days().Count == 3 && store.EffectiveViewBranch == 1, "view_branch=1 shows the first timeline: " + store.Days().Count);
        Near(D(J(svc.Matrix(OdService.Query(new Dictionary<string, string> { { "day", "11" } }))), "totals", "trips"), 20, "branch 1's day 11");
        svc.Configure(new OdRecorderRequest { ViewBranch = 0 });
        Check(store.EffectiveViewBranch == 2, "view_branch=0 is the newest again");
        bool badView = false;
        try { svc.Configure(new OdRecorderRequest { ViewBranch = -3 }); } catch (OdBadRequest) { badView = true; }
        Check(badView, "a negative view_branch is a bad request");
        store.ViewBranch = 9;
        Check(store.EffectiveViewBranch == 2, "an unknown view branch falls back to the active one");
        store.ViewBranch = 0;

        // ---- the later save is loaded again (its frame is past everything branch 1 recorded): branch 1 goes on, no new branch
        core.OnReload();
        CityCycle(core, 12, 20.0, 4);
        Check(core.Current.Branch == 1 && core.Current.Day == 12 && core.Current.Trips == 39 && store.WriteBranch == 1 && store.Branches().Count == 2, "the later save continues branch 1: branch " + core.Current.Branch + " trips " + core.Current.Trips);
        Check(store.Days().Count == 3 && store.Days()[2].Branch == 1, "the view follows the active branch");

        // ---- a third timeline from the active one (day 10 again)
        core.OnReload();
        CityCycle(core, 10, 8.0, 6);
        Check(core.Current.Branch == 3 && store.Branches().Count == 3, "going back to day 10 starts branch 3");
        OdBranchInfo b3 = store.Branches().Find(x => x.Id == 3);
        Check(b3.Parent == 1 && b3.ForkDay == 10 && b3.Active, "its parent is the branch that was active: " + b3.Parent);
        Check(store.Days().Count == 1 && store.Days()[0].Branch == 3 && store.Days()[0].Trips == 6, "branch 3's view is only its own day 10");

        // ---- time going back inside a session (no load flag): the frame alone decides
        CityCycle(core, 10, 9.0, 2);
        Check(core.Current.Branch == 3 && core.Current.Trips == 8, "forward frames stay in the branch");
        CityCycle(core, 10, 8.5, 9);
        Check(core.Current.Branch == 4 && core.Current.Trips == 9, "a frame that jumps back starts a new branch even without a load: branch " + core.Current.Branch);

        // ---- same lineage, resume: a frame a few frames under the last one is not 'time going back'
        FlushAndWait(core);
        long last = store.Branches().Find(x => x.Id == 4).LastFrame;
        core.OnReload();
        core.BeginCycle(last - 10, 8.5, 10, Zones());
        Check(core.Current.Branch == 4 && store.Branches().Count == 4, "a frame within the tolerance continues the branch");
        core.EndCycle(1, 1, 1, 16);
        FlushAndWait(core);

        // ---- everything survives a restart
        OdService svc2 = NewCityService(root);
        svc2.Core.BindCity(IdOf(GuidA, "Alpha"));
        Check(svc2.Store.Branches().Count == 4 && svc2.Store.WriteBranch == 4 && svc2.Store.Meta.Find(3).Parent == 1 && svc2.Store.Meta.Find(2).ForkDay == 11, "branches and the active branch are read back from city.json");
        Check(svc2.Store.Days().Count == 1 && svc2.Store.Days()[0].Branch == 4, "the view after a restart");

        // ---- city.json lost: the branches are rebuilt from the file names
        File.Delete(Path.Combine(dir, "city.json"));
        var s3 = new OdStore(null);
        s3.Bind(dir);
        Check(s3.Branches().Count == 4 && s3.WriteBranch == 4 && s3.Meta.Find(2).Parent == 1 && s3.Meta.Find(2).ForkDay == 11 && s3.Meta.Find(4).Parent == 3, "a lost city.json is rebuilt from the day files (parent = next lower branch, fork = first day)");
    }

    // ------------------------------------------------------------------------------------------------------------------------ pure planners
    private static OdFileEntry FE(string city, int branch, int day, long bytes = 100) => new OdFileEntry { City = city, Branch = branch, Day = day, Bytes = bytes };

    private static void PlannerTests()
    {
        var branches = new List<OdBranch>
        {
            new OdBranch { Id = 1, Parent = 0, ForkDay = 1 }, new OdBranch { Id = 2, Parent = 1, ForkDay = 6 }, new OdBranch { Id = 3, Parent = 2, ForkDay = 7 },
        };
        var pairs = new List<KeyValuePair<int, int>>();
        for (int d = 1; d <= 10; d++) pairs.Add(new KeyValuePair<int, int>(1, d));
        for (int d = 6; d <= 8; d++) pairs.Add(new KeyValuePair<int, int>(2, d));
        for (int d = 7; d <= 9; d++) pairs.Add(new KeyValuePair<int, int>(3, d));
        Dictionary<int, int> v1 = OdBranchChain.ViewDays(branches, 1, pairs), v2 = OdBranchChain.ViewDays(branches, 2, pairs), v3 = OdBranchChain.ViewDays(branches, 3, pairs);
        Check(v1.Count == 10 && v1[7] == 1, "view of branch 1: all its days");
        Check(v2.Count == 8 && v2[5] == 1 && v2[6] == 2 && v2[8] == 2 && !v2.ContainsKey(9) && !v2.ContainsKey(10), "view of branch 2: days below its fork from branch 1, then its own; branch 1's later days are another timeline");
        Check(v3.Count == 9 && v3[5] == 1 && v3[6] == 2 && v3[7] == 3 && v3[9] == 3 && !v3.ContainsKey(10), "view of branch 3: three links of the chain");
        var cyc = new List<OdBranch> { new OdBranch { Id = 1, Parent = 2, ForkDay = 5 }, new OdBranch { Id = 2, Parent = 1, ForkDay = 3 } };
        Check(OdBranchChain.Build(cyc, 1).Count == 2, "a cycle in the parent links cannot loop for ever");

        // keep_days: per city, over the active timeline
        var files = new List<OdFileEntry>();
        foreach (KeyValuePair<int, int> p in pairs) files.Add(FE("c", p.Key, p.Value));
        List<OdFileEntry> plan = OdRetention.PlanKeepDays(files, branches, 2, 3);        // active branch 2: view latest = 8 -> keep 6..8 -> delete every file of a day < 6
        Check(plan.Count == 5 && plan.TrueForAll(f => f.Day < 6 && f.Branch == 1), "keep_days 3 on branch 2's timeline deletes days below 6 of any branch: " + plan.Count);
        plan = OdRetention.PlanKeepDays(files, branches, 1, 3);                           // active branch 1: latest 10 -> keep 8..10
        Check(plan.Count == 10 && plan.TrueForAll(f => f.Day < 8), "keep_days 3 on branch 1's timeline: every file of a day below 8, whatever the branch: " + plan.Count);
        Check(OdRetention.PlanKeepDays(new List<OdFileEntry>(), branches, 1, 3).Count == 0 && OdRetention.PlanKeepDays(files, branches, 1, 100).Count == 0, "nothing to delete");

        // disk cap: least recently played city first, oldest days first, the protected file never
        var x = new OdCityFiles { Key = "x", LastSeen = "2026-01-01T00:00:00Z", Files = { FE("x", 1, 5), FE("x", 1, 3), FE("x", 1, 4) } };
        var y = new OdCityFiles { Key = "y", LastSeen = "2026-02-01T00:00:00Z", Files = { FE("y", 1, 9), FE("y", 1, 8) } };
        var z = new OdCityFiles { Key = "z", LastSeen = "2026-03-01T00:00:00Z", Current = true, Files = { FE("z", 1, 20), FE("z", 1, 21), FE("z", 1, 22), FE("z", 2, 22) } };
        var all = new List<OdCityFiles> { z, x, y };
        plan = OdRetention.PlanDiskCap(all, 700, 1, 22);
        Check(plan.Count == 2 && plan[0].City == "x" && plan[0].Day == 3 && plan[1].Day == 4, "cap 700 of 900: two oldest days of the least recently played city: " + plan.Count);
        plan = OdRetention.PlanDiskCap(all, 350, 1, 22);
        Check(plan.Count == 6 && plan[0].City == "x" && plan[3].City == "y" && plan[3].Day == 8 && plan[5].City == "z" && plan[5].Day == 20, "cap 350: x first, then y, then the current city's oldest: " + plan.Count + " " + string.Join(",", plan.ConvertAll(f => f.City + f.Day)));
        plan = OdRetention.PlanDiskCap(all, 1, 1, 22);
        Check(plan.Count == 8 && !plan.Exists(f => f.City == "z" && f.Branch == 1 && f.Day == 22), "even a cap of 1 byte never plans the protected file of the current city: " + plan.Count);
        Check(OdRetention.PlanDiskCap(all, 0, 1, 22).Count == 0 && OdRetention.PlanDiskCap(all, 900, 1, 22).Count == 0, "no cap / under the cap: nothing");
    }

    // ------------------------------------------------------------------------------------------------------------------------ retention per city, the cap, the settings
    private static void CityRetentionTests(string root)
    {
        OdService svc = NewCityService(root);
        OdRecorderCore core = svc.Core;
        core.Settings.KeepDays = 120;
        core.BindCity(IdOf(GuidA, "Alpha"));
        for (int d = 1; d <= 10; d++) CityCycle(core, d, 6.5, d);
        FlushAndWait(core);
        Tick(60);
        core.BindCity(IdOf(GuidB, "Beta"));
        for (int d = 100; d <= 101; d++) CityCycle(core, d, 6.5, d);
        FlushAndWait(core);
        core.Store.WaitForWrites(10000);

        // a new start with keep_days 3: every city is trimmed by ITS OWN newest day
        var rs = new OdRecorderCore(new OdStore(null), new OdCities(root));
        rs.LoadSettings();
        rs.Settings.KeepDays = 3;
        rs.SaveSettings();
        OdService svc2 = OdService.Create(root, () => _clock);
        Check(svc2.Core.Settings.KeepDays == 3, "keep_days read from od_settings.json");
        List<OdCityInfo> list = svc2.Core.Cities.List(null);
        OdCityInfo ia = list.Find(c => c.Key == GuidA.ToString("N")), ib = list.Find(c => c.Key == GuidB.ToString("N"));
        Check(ia.Days == 3 && ia.FirstDay == 8 && ia.LastDay == 10, "city A keeps its newest 3 days (8..10): " + ia.FirstDay + ".." + ia.LastDay);
        Check(ib.Days == 2 && ib.FirstDay == 100, "city B (2 days) is not touched by A's days: " + ib.Days);

        // while a city is open the store applies it at the day rollover
        svc2.Core.Settings.Enabled = true;
        svc2.Core.BindCity(IdOf(GuidA, "Alpha"));
        CityCycle(svc2.Core, 11, 6.5, 11);
        CityCycle(svc2.Core, 12, 6.5, 12);
        FlushAndWait(svc2.Core);
        Check(svc2.Store.Days().Count == 3 && svc2.Store.Days()[0].Day == 10 && svc2.Core.Cities.List(null).Find(c => c.Key == GuidB.ToString("N")).Days == 2, "the open city keeps 3 days (10..12); the other city is untouched: " + svc2.Store.Days().Count);

        // the cap: settings validation
        bool bad = false;
        try { svc2.Configure(new OdRecorderRequest { MaxDiskMb = 10 }); } catch (OdBadRequest) { bad = true; }
        Check(bad && svc2.Core.Settings.MaxDiskMb == OdConst.DefaultMaxDiskMb && OdConst.DefaultMaxDiskMb == 500, "max_disk_mb below 50 is rejected; the default is 500");
        svc2.Configure(new OdRecorderRequest { MaxDiskMb = 0 });
        Check(svc2.Core.Settings.MaxDiskMb == 0, "0 = no cap");
        svc2.Set(OdService.Query(new Dictionary<string, string> { { "max_disk_mb", "64" } }));
        Check(svc2.Core.Settings.MaxDiskMb == 64 && D(J(svc2.Status()), "max_disk_mb") == 64, "max_disk_mb through the query form and the status");
        var core3 = new OdRecorderCore(new OdStore(null), new OdCities(root));
        core3.LoadSettings();
        Check(core3.Settings.MaxDiskMb == 64, "max_disk_mb survives a restart");

        // the cap on real files: A (older) loses its oldest days first, B (current, last played) is touched only when A is gone
        long total = svc2.Core.Cities.TotalBytes();
        OdCities cs = svc2.Core.Cities;
        string keyA = GuidA.ToString("N"), keyB = GuidB.ToString("N");
        long bytesA = 0, bytesB = 0;
        foreach (OdFileEntry f in cs.FilesOf(keyA)) bytesA += f.Bytes;
        foreach (OdFileEntry f in cs.FilesOf(keyB)) bytesB += f.Bytes;
        Check(total == bytesA + bytesB && bytesA > 0 && bytesB > 0, "total bytes over all cities");
        // B is the current city, A was played earlier: make B the open one
        svc2.Core.BindCity(IdOf(GuidB, "Beta"));
        svc2.Core.Store.WaitForWrites(10000);
        svc2.Core.Current = null;
        long freed = cs.EnforceCap(total - 10, svc2.Store, keyB, 1, 101);
        List<OdFileEntry> filesA = cs.FilesOf(keyA);
        Check(freed > 0 && filesA.Count == 2 && !filesA.Exists(f => f.Day == 10), "a cap just under the total deletes the oldest day of the least recently played city (A day 10 went first): " + filesA.Count);
        // the open city's own file is kept, the others go
        freed = cs.EnforceCap(1, svc2.Store, keyB, 1, 101);
        Check(cs.FilesOf(keyA).Count == 0 && !Directory.Exists(cs.DirOf(keyA)), "a city emptied by the cap is removed with its folder");
        List<OdFileEntry> filesB = cs.FilesOf(keyB);
        Check(filesB.Count == 1 && filesB[0].Day == 101, "the protected day of the current city survives any cap: " + filesB.Count);
    }

    // ------------------------------------------------------------------------------------------------------------------------ the cities list, deleting, legacy files
    private static void CityApiTests(string root)
    {
        // a leftover of a version without city keys
        Directory.CreateDirectory(root);
        string legacyFile;
        {
            var s = new OdStore(Path.Combine(root, "_make"));
            OdDay d = s.Get(7, true);
            d.AddCell("A", "B", "car", "going_home", "res_low", "office", "", 3, 5, 0, 5);
            s.Save(d, false);
            legacyFile = Path.Combine(root, OdStore.FileName(7));
            File.Copy(Path.Combine(root, "_make", OdStore.FileName(7)), legacyFile);
            Directory.Delete(Path.Combine(root, "_make"), true);
        }
        File.WriteAllText(Path.Combine(root, "od_day_000099.jsonl.gz.tmp"), "x");
        OdService svc = NewCityService(root);
        OdRecorderCore core = svc.Core;
        Check(!File.Exists(legacyFile) && File.Exists(Path.Combine(root, "_legacy", OdStore.FileName(7))), "a day file left in the data root moves to the _legacy folder");
        Check(!File.Exists(Path.Combine(root, "od_day_000099.jsonl.gz.tmp")), "a leftover temp file in the root is removed");
        Tick(10);
        core.BindCity(IdOf(GuidA, "Alpha"));
        CityCycle(core, 10, 6.5, 11);
        FlushAndWait(core);
        Tick(30);
        core.BindCity(IdOf(GuidB, "Beta"));
        CityCycle(core, 3, 6.5, 22);
        FlushAndWait(core);
        core.Store.WaitForWrites(10000);
        object cities = J(svc.Cities());
        Check(Count(cities, "cities") == 3 && OdJsonReader.B(G(cities, "cities", "2", "legacy")) && S(cities, "cities", "0", "name") == "Beta", "the legacy folder is listed as a city of its own, not mixed in: " + svc.Cities());
        Check(Count(J(svc.Days()), "days") == 1 && D(J(svc.Days()), "days", "0", "day") == 3, "reads never show the legacy days");

        string keyA = GuidA.ToString("N");
        Dictionary<string, string> q(params string[] kv)
        {
            var dd = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < kv.Length; i += 2) dd[kv[i]] = kv[i + 1];
            return dd;
        }
        string[][] bad =
        {
            new[] { "delete_city", keyA }, new[] { "delete_city", "../x", "confirm", "delete_city" }, new[] { "delete_city", "nosuchcity", "confirm", "delete_city" }, new[] { "delete_city", "A B", "confirm", "delete_city" },
            new[] { "delete_city", keyA, "confirm", "clear" },
        };
        foreach (string[] kv in bad)
        {
            bool threw = false;
            try { svc.Set(q(kv)); } catch (OdBadRequest) { threw = true; }
            Check(threw, "delete_city " + string.Join("/", kv) + " is refused");
        }
        Check(Directory.Exists(Path.Combine(root, keyA)), "a refused delete removed nothing");
        svc.Set(q("delete_city", keyA, "confirm", "delete_city"));
        Check(!Directory.Exists(Path.Combine(root, keyA)) && Directory.Exists(Path.Combine(root, GuidB.ToString("N"))) && Count(J(svc.Cities()), "cities") == 2, "delete one other city (with confirm): its folder is gone, the others stay");
        Check(D(J(svc.Days()), "days", "0", "trips") == 22, "the current city's data is untouched by that");

        // deleting the current city clears it and recording starts clean
        svc.Set(q("delete_city", GuidB.ToString("N"), "confirm", "delete_city"));
        Check(core.Current == null && Count(J(svc.Days()), "days") == 0 && Directory.GetFiles(Path.Combine(root, GuidB.ToString("N")), "od_day_*").Length == 0, "deleting the current city removes its days");
        CityCycle(core, 3, 6.5, 4);
        Check(core.Current.Branch == 1 && core.Current.Trips == 4, "and recording goes on in a fresh timeline: branch " + core.Current.Branch);
        FlushAndWait(core);
        // delete all
        svc.Set(q("delete_city", "all", "confirm", "delete_city"));
        Check(!Directory.Exists(Path.Combine(root, "_legacy")) && Count(J(svc.Days()), "days") == 0 && File.Exists(Path.Combine(root, OdRecorderCore.SettingsFile)), "delete all: every city's data is gone, the settings stay");
        object left = J(svc.Cities());
        Check(Count(left, "cities") == 1 && D(left, "cities", "0", "days") == 0 && D(left, "total_bytes") == 0, "nothing is left in the list but the (now empty) current city: " + svc.Cities());

        // the single-folder mode has no cities to delete
        var mem = new OdService(new OdStore(null), new OdRecorderCore(new OdStore(null)));
        bool noCities = false;
        try { mem.Set(q("delete_city", "all", "confirm", "delete_city")); } catch (OdBadRequest) { noCities = true; }
        Check(noCities && Count(J(mem.Cities()), "cities") == 1, "without a data folder delete_city is refused and the list shows one entry");
    }

    // ------------------------------------------------------------------------------------------------------------------------ the dedupe set
    private static void IdSetTests()
    {
        var set = new OdIdSet();
        Check(set.Add(0) && !set.Add(0) && set.Contains(0) && set.Count == 1, "identity 0 is a valid identity");
        var tbl = new OdCellTable(1000);
        for (ulong k = 1; k <= 5000; k++) tbl[k * 7919] = new OdCell { N = (int)k };
        int tn = 0; long tsum = 0;
        foreach (KeyValuePair<ulong, OdCell> kv in tbl) { tn++; tsum += kv.Value.N; }
        Check(tbl.Count == 5000 && tn == 5000 && tsum == 5000L * 5001 / 2 && tbl.TryGetValue(7919UL * 42, out OdCell c42) && c42.N == 42 && !tbl.TryGetValue(3, out _) && tbl.ContainsKey(7919) && tbl[7919UL * 5000].N == 5000, "the sharded cell table behaves like a dictionary");
        var rng = new Random(1);
        var hs = new HashSet<long> { 0 };
        int disagree = 0;
        for (int i = 0; i < 300000; i++)
        {
            long v = rng.Next(3) == 0 ? rng.Next(1000) : rng.NextInt64();
            if (set.Add(v) != hs.Add(v))
                disagree++;
        }
        Check(disagree == 0, "OdIdSet and HashSet agree on every Add: " + disagree + " differ");
        bool all = set.Count == hs.Count;
        foreach (long v in hs) all &= set.Contains(v);
        Check(all && set.Contains(123456789012345L) == hs.Contains(123456789012345L), "every identity is found; an absent one is not");
        Check(set.LargestShardSlots * 64L < set.Bytes / 8 * 3, "shards stay balanced: largest " + set.LargestShardSlots + " slots of " + set.Bytes / 8);
        set.Clear();
        Check(set.Count == 0 && set.Bytes == 0 && !set.Contains(0) && set.Add(5), "Clear gives the memory back");
    }

    // ------------------------------------------------------------------------------------------------------------------------ SCALE
    // A synthetic large city: 500,000 movers per cycle, 40 cycles in one game day (every 36 game minutes would be 40; the recorder default is 20 min = 72 cycles), hundreds of thousands of cells.
    // The game-free model cannot time the ECS decode (the live run measured about 11 microseconds per mover), so the test times what the model owns - Observe: the identity test, the cell
    // update, the tables - and replays the recorder's own time slicing (a tick ends when the budget is used up) to find the number of ticks and the worst tick; the decode cost is added
    // from the live figure. Numbers are printed (cells, dedupe set, bytes per day file, flush and load times).
    private static int _scaleMovers = 500000, _scaleCycles = 40;

    private static void ScaleTests(string root)
    {
        const double liveDecodeUs = 11.0;           // measured in the game: 330-380 ms of summed work for about 31k decoded movers
        int movers = _scaleMovers, cycles = _scaleCycles;
        var rng = new Random(7);
        string[] zones = new string[60];
        for (int i = 0; i < zones.Length; i++) zones[i] = "District " + i;
        string[] classes = { "pedestrian", "car", "bus", "taxi", "truck" };
        string[] purposes = { "going_to_work", "going_home", "shopping", "leisure", "going_to_school", "transit_service", "delivering", "returning_empty" };
        string[] types = { "res_low", "res_medium", "res_high", "res_row", "commercial", "industrial", "office", "service" };
        string[] lines = new string[20];
        for (int i = 0; i < lines.Length; i++) lines[i] = "Bus " + i;

        var store = new OdStore(Path.Combine(root, "scale"));
        var core = new OdRecorderCore(store);
        core.Settings.Enabled = true;
        core.Settings.IntervalMin = 36;
        double budgetMs = core.Settings.BudgetMs;
        int day = 50;
        var zm = new OdZoneMap();
        zm.Add("District 0", new float[] { 0, 1000, 1000, 0 }, new float[] { 0, 0, 1000, 1000 });

        // a mover population that turns over: every cycle 12 % of the identities are new (trips are longer than the interval); the rest were seen by an earlier cycle
        long nextId = 1;
        var live = new long[movers];
        for (int i = 0; i < movers; i++) live[i] = nextId++;
        // per mover attributes are fixed by its id, so a repeated identity always lands in the same cell
        OdTrip Make(long id)
        {
            ulong h = (ulong)id * 0x9E3779B97F4A7C15UL;
            int pc = (int)((h >> 8) % 100);
            int cls = pc < 55 ? 0 : pc < 85 ? 1 : pc < 93 ? 2 : pc < 96 ? 3 : 4;
            // a few busy districts and a long tail (u squared), the way a real city's trips concentrate
            double u1 = ((h >> 16) & 0xFFF) / 4096.0, u2 = ((h >> 28) & 0xFFF) / 4096.0;
            int o = (int)(zones.Length * u1 * u1), dd = (int)(zones.Length * u2 * u2);
            return new OdTrip
            {
                Id = id, Class = classes[cls], Purpose = purposes[(cls * 2 + (int)((h >> 40) % 2)) % 8], OriginZone = zones[o], DestZone = zones[dd],
                OriginType = types[o % 8], DestType = types[dd % 8],
                Line = cls == 2 ? lines[(o + dd) % lines.Length] : string.Empty, DurationFrames = 3000 + (int)((h >> 20) % 9000), Pax = cls == 2 ? 12 : 0,
                HasOriginPos = true, HasDestPos = true, OriginX = o * 40, OriginZ = o * 30, DestX = dd * 40, DestZ = dd * 30,
            };
        }

        double observeNs, maxCallUs = 0, worstTickMs = 0, worstTickWithGcMs = 0, maxCallWithGcUs = 0;
        int callsOver1ms = 0, callsOver1msGc = 0, callsOverBudgetNoGc = 0;
        var tickList = new List<double>(100000);
        long totalObserve = 0, ticksNeeded = 0;
        int maxTickMovers = 0;
        var sw = Stopwatch.StartNew();
        var trips = new OdTrip[movers];
        TimeSpan gcPause0 = GC.GetTotalPauseDuration();
        int g0 = GC.CollectionCount(0), g2 = GC.CollectionCount(2);
        for (int c = 0; c < cycles; c++)
        {
            long frame = Fr(day, c * 36.0 / 60.0) + 1;
            int renew = (int)(movers * 0.12);
            for (int i = 0; i < renew; i++) live[rng.Next(movers)] = nextId++;
            for (int i = 0; i < movers; i++) trips[i] = Make(live[i]);          // building the OdTrips is the decoder's job: not timed
            core.BeginCycle(frame, c * 0.6, day, zm);
            // the recorder's slicing: decode under a budget per tick, the clock read every 4 movers
            int pos = 0;
            while (pos < movers)
            {
                var tick = Stopwatch.StartNew();
                TimeSpan pause0 = GC.GetTotalPauseDuration();
                int since = 0, inTick = 0;
                while (pos < movers)
                {
                    int gcBefore = GC.CollectionCount(0);
                    long t0 = Stopwatch.GetTimestamp();
                    core.NoteMover(OdConst.ClassIndex(trips[pos].Class));
                    core.Observe(ref trips[pos]);
                    double us = (Stopwatch.GetTimestamp() - t0) * 1e6 / Stopwatch.Frequency;
                    bool hadGc = GC.CollectionCount(0) != gcBefore;
                    if (us > 1000) { callsOver1ms++; if (hadGc) callsOver1msGc++; }
                    if (!hadGc && us > budgetMs * 1000) callsOverBudgetNoGc++;
                    if (hadGc) { if (us > maxCallWithGcUs) maxCallWithGcUs = us; }
                    else if (us > maxCallUs) maxCallUs = us;
                    pos++; inTick++;
                    if (++since >= 4)
                    {
                        since = 0;
                        // the model's per-mover decode cost stands in for the ECS decode, so a tick holds budget / (decode + observe) movers
                        if (tick.Elapsed.TotalMilliseconds + inTick * liveDecodeUs / 1000.0 > budgetMs) break;
                    }
                }
                double ms = tick.Elapsed.TotalMilliseconds + inTick * liveDecodeUs / 1000.0;
                double pauseMs = (GC.GetTotalPauseDuration() - pause0).TotalMilliseconds;
                if (ms > worstTickWithGcMs) worstTickWithGcMs = ms;
                if (ms - pauseMs > worstTickMs) worstTickMs = ms - pauseMs;
                tickList.Add(ms - pauseMs);
                if (inTick > maxTickMovers) maxTickMovers = inTick;
                ticksNeeded++;
            }
            totalObserve += movers;
            core.EndCycle(1, 1, 1, 16);
        }
        double observeSec = sw.Elapsed.TotalSeconds;
        Console.WriteLine("SCALE GC during the run: gen0 {0} gen2 {1} collections, {2:F0} ms paused in total", GC.CollectionCount(0) - g0, GC.CollectionCount(2) - g2, (GC.GetTotalPauseDuration() - gcPause0).TotalMilliseconds);
        OdDay cur = core.Current;
        observeNs = observeSec * 1e9 / Math.Max(1, totalObserve);
        double cycleModelMs = observeSec * 1000.0 / cycles;
        double cycleTotalMs = cycleModelMs + movers * liveDecodeUs / 1000.0;
        double ticksPerCycle = (double)ticksNeeded / cycles;
        double intervalFrames = core.Settings.IntervalFrames;
        Console.WriteLine("SCALE movers/cycle {0} cycles {1} unique trips {2} | cells {3} dropped {4} | dedupe set {5} identities {6:F1} MB ({7:F1} B/identity, largest shard {8} slots)",
            movers, cycles, cur.Trips, cur.Cells.Count, cur.Dropped, cur.Seen.Count, cur.Seen.Bytes / 1048576.0, cur.Seen.Bytes / (double)Math.Max(1, cur.Seen.Count), cur.Seen.LargestShardSlots);
        Console.WriteLine("SCALE observe {0:F0} ns/mover (model, total {1:F1} s), worst single Observe {2:F0} us (without a garbage collection in it; {12} calls over 1 ms, {13} of them with a GC pause, worst of those {14:F0} us) | per cycle: model {3:F0} ms + decode at {4} us/mover {5:F0} ms = {6:F0} ms = {7:F0} ticks of at most {8} ms (interval {9:F0} frames); worst tick {10:F2} ms outside GC pauses ({15:F2} ms with them), most movers in a tick {11}",
            observeNs, observeSec, maxCallUs, cycleModelMs, liveDecodeUs, movers * liveDecodeUs / 1000.0, cycleTotalMs, ticksPerCycle, budgetMs, intervalFrames, worstTickMs, maxTickMovers, callsOver1ms, callsOver1msGc, maxCallWithGcUs, worstTickWithGcMs);
        Check(cur.Cells.Count >= 200000 && cur.Cells.Count <= (int)(OdDay.DefaultMaxCells * 1.25) + 1, "hundreds of thousands of cells, bounded by the cell budget: " + cur.Cells.Count);
        Check(cur.Seen.Count >= movers && cur.Seen.Count == cur.Trips + cur.Dropped, "every identity seen is in the dedupe set, counted or dropped by the cell budget: " + cur.Seen.Count + " / " + cur.Trips + " + " + cur.Dropped);
        tickList.Sort();
        double p99Tick = tickList[(int)(tickList.Count * 0.99)], p50Tick = tickList[tickList.Count / 2];
        Console.WriteLine("SCALE ticks {0}: median {1:F2} ms, p99 {2:F2} ms, worst {3:F2} ms (outside GC pauses); single calls over the budget: {4}", tickList.Count, p50Tick, p99Tick, worstTickMs, callsOverBudgetNoGc);
        // timing on a shared machine has hiccups of its own: the 99th percentile must hold the budget, and a stall like the 10 ms table rehash this test found (it happened at every growth step) must not repeat
        // Real-time checks: strict on a quiet machine, relaxed while the game (or OD_TIMING_RELAXED=1) keeps the CPU busy: the scale test measures wall-clock ticks, and a running Cities2.exe
        // makes scheduler stalls of 5-10 ms that say nothing about the recorder. A real stall (the 10 ms table rehash at every growth step) still shows in the relaxed limits.
        bool busy = System.Diagnostics.Process.GetProcessesByName("Cities2").Length > 0 || Environment.GetEnvironmentVariable("OD_TIMING_RELAXED") == "1";
        double p99Limit = budgetMs + (busy ? 3.0 : 0.5), worstLimit = budgetMs + (busy ? 40 : 8);
        int callsLimit = busy ? 250 : 2;
        if (busy) Console.WriteLine("SCALE timing limits relaxed: the game (or OD_TIMING_RELAXED=1) keeps the machine busy");
        Check(p99Tick <= p99Limit, "99 % of the ticks stay within the budget (" + budgetMs + " ms) even at 500k movers (outside garbage collections): p99 " + p99Tick.ToString("F2") + " ms");
        Check(worstTickMs <= worstLimit && callsOverBudgetNoGc <= callsLimit, "no stall inside a tick: worst " + worstTickMs.ToString("F2") + " ms, calls over a whole budget " + callsOverBudgetNoGc);
        Check(ticksPerCycle < intervalFrames * 0.75, "a cycle finishes well inside the interval: " + ticksPerCycle.ToString("F0") + " ticks of " + intervalFrames.ToString("F0") + " frames");
        Check(cur.Seen.LargestShardSlots <= 1 << 18, "the dedupe set grows in small steps: largest shard " + cur.Seen.LargestShardSlots + " slots");
        double dedupeMb = cur.Seen.Bytes / 1048576.0;
        {
            long m0 = GC.GetTotalMemory(true);
            var plain = new HashSet<long>();
            for (long i = 0; i < cur.Seen.Count; i++) plain.Add(i * 7919L + 1);
            long m1 = GC.GetTotalMemory(true);
            Console.WriteLine("SCALE for comparison a HashSet<long> of the same {0} identities holds {1:F1} MB ({2:F1} B/identity) against {3:F1} MB", plain.Count, (m1 - m0) / 1048576.0, (m1 - m0) / (double)plain.Count, dedupeMb);
            GC.KeepAlive(plain);
        }
        Check(dedupeMb < 160, "the dedupe set of a 500k-mover day stays under 160 MB: " + dedupeMb.ToString("F1"));

        // ---- flush and load
        var sw2 = Stopwatch.StartNew();
        store.Save(cur, false);
        double flushMs = sw2.Elapsed.TotalMilliseconds;
        long fileBytes = store.LastWriteBytes;
        double snapshotMs = store.LastSnapshotMs;
        var store2 = new OdStore(Path.Combine(root, "scale"));
        sw2.Restart();
        store2.ScanIndex();
        double scanMs = sw2.Elapsed.TotalMilliseconds;
        sw2.Restart();
        OdDay loaded = store2.Get(day, false);
        double loadMs = sw2.Elapsed.TotalMilliseconds;
        Console.WriteLine("SCALE day file {0:F1} MB ({1:F1} B/cell); flush: game-thread snapshot copy {2:F1} ms, write (gzip, worker thread) {3:F0} ms; start-up header scan {4:F0} ms; load of the day {5:F0} ms",
            fileBytes / 1048576.0, fileBytes / (double)Math.Max(1, cur.Cells.Count), snapshotMs, flushMs, scanMs, loadMs);
        Check(loaded != null && loaded.Cells.Count == cur.Cells.Count && loaded.Trips == cur.Trips, "the big day loads back equal");
        Check(snapshotMs < 60, "the game-thread part of a flush (the copy of the cells) stays small: " + snapshotMs.ToString("F1") + " ms");

        // ---- across days: the identities of a closed day are released, memory does not grow
        long bytesDay1 = cur.Seen.Bytes;
        var closedDays = new List<OdDay>();
        for (int d = 1; d <= 4; d++)
        {
            closedDays.Add(core.Current);
            int nd = day + d;
            core.BeginCycle(Fr(nd, 0.5), 0.5, nd, zm);
            for (int i = 0; i < 20000; i++) { OdTrip t = Make(nextId++); core.NoteMover(0); core.Observe(ref t); }
            core.EndCycle(1, 1, 1, 16);
        }
        long held = 0;
        foreach (OdDay od in closedDays)
            if (!ReferenceEquals(od, core.Current)) held += od.Seen.Bytes;
        Console.WriteLine("SCALE after 4 more days: dedupe memory of the closed days still in memory {0} bytes (day 1 had {1:F1} MB); the open day's set {2} identities", held, bytesDay1 / 1048576.0, core.Current.Seen.Count);
        Check(held == 0 && cur.Seen.Count == 0 && cur.PendingCounts.Count == 0, "a closed day releases its dedupe set (the identities are only valid for the day in progress)");
        Check(core.Current.Seen.Bytes < 4 * 1048576, "the new day starts with an empty set: " + core.Current.Seen.Bytes + " bytes");
        Check(store.CellCapacityHint > 0 && store.CellCapacityHint <= OdDay.DefaultMaxCells * 5 / 4, "the next day's cell table is pre-sized from the last one: " + store.CellCapacityHint);
        store.WaitForWrites(120000);
    }

    // ------------------------------------------------------------------------------------------------------------------------ the settings file carries the disk cap
    private static void MaxDiskSettingsTests()
    {
        OdUserSettings old2 = OdUserSettings.Parse("{\"schema_version\":2,\"enabled\":true,\"interval_min\":30,\"keep_days\":9}");
        Check(old2.Recorder.MaxDiskMb == 500 && old2.Recorder.KeepDays == 9 && OdUserSettings.CurrentSchema == 2, "a schema 2 file written before the disk cap gets 500 MB, schema stays 2");
        OdUserSettings old1 = OdUserSettings.Parse("{\"enabled\":false,\"interval_min\":40,\"keep_days\":5,\"budget_ms\":2.5,\"classes\":[\"car\"]}");
        Check(old1.LoadedSchema == 1 && old1.Recorder.MaxDiskMb == 500 && old1.Recorder.IntervalMin == 40, "a research-build file (schema 1) also gets 500 MB");
        var u = new OdUserSettings();
        u.Recorder.MaxDiskMb = 0;
        OdUserSettings back = OdUserSettings.Parse(u.ToJson());
        Check(back.Recorder.MaxDiskMb == 0 && D(J(u.ToJson()), "max_disk_mb") == 0 && D(J(u.ToJson()), "schema_version") == 2, "0 (no cap) is written and read back");
        u.Recorder.MaxDiskMb = 1234;
        Check(OdUserSettings.Parse(u.ToJson()).Recorder.MaxDiskMb == 1234, "a cap is written and read back");
        OdUserSettings tiny = OdUserSettings.Parse("{\"schema_version\":2,\"max_disk_mb\":10}");
        OdUserSettings huge = OdUserSettings.Parse("{\"schema_version\":2,\"max_disk_mb\":999999999}");
        OdUserSettings neg = OdUserSettings.Parse("{\"schema_version\":2,\"max_disk_mb\":-5}");
        Check(tiny.Recorder.MaxDiskMb == OdConst.MinMaxDiskMb && huge.Recorder.MaxDiskMb == OdConst.MaxMaxDiskMb && neg.Recorder.MaxDiskMb == 0, "out-of-range caps are clamped (below 50 -> 50, above the limit -> the limit, negative -> no cap)");
        Check(new OdSettings().MaxDiskMb == 500 && new OdUserSettings().Recorder.MaxDiskMb == 500, "the default cap is 500 MB");
        // through the funnel: the options page and the panel share it
        string dir = Path.Combine(Path.GetTempPath(), "od_maxdisk_" + Guid.NewGuid().ToString("N"));
        try
        {
            OdSettingsHub.Reset();
            OdSettingsHub.Init(dir);
            Check(OdSettingsHub.UpdateRecorder(s => s.MaxDiskMb = 2000) == null && OdSettingsHub.Recorder.MaxDiskMb == 2000 && D(J(File.ReadAllText(Path.Combine(dir, OdUserSettings.FileName))), "max_disk_mb") == 2000, "UpdateRecorder saves the cap");
            OdService svc = OdService.Create(dir);
            OdService.Instance = svc;
            try
            {
                Check(OdSettingsHub.UpdateRecorder(s => s.MaxDiskMb = 750) == null && svc.Core.Settings.MaxDiskMb == 750 && D(J(svc.Status()), "max_disk_mb") == 750, "with a running recorder the cap reaches it and the status");
                Check(D(J(File.ReadAllText(Path.Combine(dir, OdUserSettings.FileName))), "max_disk_mb") == 750, "...and the one settings file");
            }
            finally { OdService.Instance = null; }
        }
        finally
        {
            OdSettingsHub.Reset();
            try { Directory.Delete(dir, true); } catch (IOException) { }
        }
    }

    // ------------------------------------------------------------------------------------------------------------------------ "Clear all recorded data" of the options page = the panel's "Delete all data"
    private static void ClearAllCitiesTests(string root)
    {
        Check(OdSettingsHub.IsRecordedDataFile("od_day_000007.b2.jsonl.gz") && OdSettingsHub.IsRecordedDataFile("city.json") && OdSettingsHub.IsRecordedDataFile("od_day_000007.b12.jsonl.gz.tmp") && OdSettingsHub.IsRecordedDataFile("CITY.JSON.TMP")
              && !OdSettingsHub.IsRecordedDataFile("od_settings.json") && !OdSettingsHub.IsRecordedDataFile("notes.json"), "branch files and city.json are recorded data, the settings file is not");
        OdSettingsHub.Reset();
        OdSettingsHub.Init(root);
        // a legacy flat file, so that _legacy exists
        {
            var s = new OdStore(Path.Combine(root, "_make"));
            OdDay d = s.Get(7, true);
            d.AddCell("A", "B", "car", "going_home", "res_low", "office", "", 3, 5, 0, 5);
            s.Save(d, false);
            File.Copy(Path.Combine(root, "_make", OdStore.FileName(7)), Path.Combine(root, OdStore.FileName(7)));
            Directory.Delete(Path.Combine(root, "_make"), true);
        }
        OdService svc = OdService.Create(root, () => _clock);
        OdService.Instance = svc;
        try
        {
            OdRecorderCore core = svc.Core;
            core.Settings.Enabled = true;
            core.BindCity(IdOf(GuidA, "Alpha"));
            CityCycle(core, 10, 6.5, 10);
            CityCycle(core, 11, 6.5, 20);
            core.OnReload();
            CityCycle(core, 10, 12.0, 3);                       // time went back: branch 2
            FlushAndWait(core);
            Tick(30);
            core.Store.WaitForWrites(10000);
            core.BindCity(IdOf(GuidB, "Beta"));
            CityCycle(core, 4, 6.5, 8);
            FlushAndWait(core);
            string keyA = GuidA.ToString("N");
            Check(File.Exists(Path.Combine(root, keyA, "od_day_000010.b2.jsonl.gz")) && Directory.Exists(Path.Combine(root, "_legacy")), "set-up: a city with a .b2 file, another city, and _legacy");
            Check(Count(J(svc.Cities()), "cities") == 3, "three entries before");
            int n = OdSettingsHub.ClearAllData(out string err);
            Check(err == null && n == 5, "the button deletes 5 day files (3 of A incl. the .b2, 1 of B, 1 legacy): " + n + " " + err);
            Check(Directory.GetFiles(root, "od_day_*", SearchOption.AllDirectories).Length == 0 && !Directory.Exists(Path.Combine(root, keyA)) && !Directory.Exists(Path.Combine(root, "_legacy")), "no day file, no foreign city folder, no _legacy left");
            Check(File.Exists(Path.Combine(root, OdUserSettings.FileName)), "the settings file stays");
            Check(core.Current == null && Count(J(svc.Days()), "days") == 0, "the loaded city is cleared in memory");
            CityCycle(core, 4, 6.5, 2);
            Check(core.Current != null && core.Current.Branch == 1 && core.Current.Trips == 2, "the recorder carries on after the clear, in a fresh timeline");
            FlushAndWait(core);
            // the panel's path ends in the same place
            Tick(30);
            core.BindCity(IdOf(GuidC, "Gamma"));
            CityCycle(core, 2, 6.5, 3);
            FlushAndWait(core);
            core.Store.WaitForWrites(10000);
            svc.Set(OdService.Query(new Dictionary<string, string> { { "delete_city", "all" }, { "confirm", "delete_city" } }));
            Check(Directory.GetFiles(root, "od_day_*", SearchOption.AllDirectories).Length == 0 && Count(J(svc.Days()), "days") == 0, "the panel's Delete all data leaves the same empty state");
        }
        finally
        {
            OdService.Instance = null;
            OdSettingsHub.Reset();
        }
    }
}
