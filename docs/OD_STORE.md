# OD store: the mod's own origin-destination recorder and analysis

The mod records where the city's movers go, day by day, and analyses it, so the panel (OD table, spider map, radar, compare days) and the in-world arcs and road flow can be drawn
without any outside tool. Inside the mod the movers are enumerated through ECS queries, so a cycle sees ALL of them, time-sliced over ticks.

> Origin: this document was written in the research repository this mod was extracted from (commit af807a2, tag `od-fork-point`). Paths, names and commands are updated for this repository; where a passage still talks about the lab (its HTTP bridge, Python tools or saves) it is kept as history and is marked as such.

```
dotnet run -c Release --project tests/OdCore/OdCore.csproj      # the game-free core: self test ("OD OK n")
python -m unittest tests.test_od_core                           # layout checks + the C# core against the Python model on 31 queries
```

## 1. What is where

| Part | Files | Notes |
|---|---|---|
| OD core, game-free | `src/CS2Od/Od/OdModel.cs OdJson.cs OdZones.cs OdTypology.cs OdStore.cs OdCities.cs OdRecorder.cs OdFilter.cs OdQueries.cs OdService.cs` (`OdCities.cs`: city identity, `city.json`, branches, retention planners, the city catalog) | namespace `CS2Od`; no Game / Unity / Colossal types; compiled and run on its own by `tests/OdCore` |
| OD core, ECS side | `src/CS2Od/Od/OdRecorderSystem.cs`, `OdRecorderSystem.Decode.cs`, `OdRecorderSystem.FlowHook.cs` | a `SystemBase`; read-only (a test forbids every write API); the only OD-core files that touch the game |
| Host | `src/CS2Od/Mod.cs` | sets `OdHost.DataRoot` (the root of the city folders) / `OdHost.ModName`, registers the recorder before `ModificationSystem` and the UI, World and Flow parts |
| Panel, arcs, flow | `src/CS2Od/Ui/`, `src/CS2Od/World/`, `src/CS2Od/Flow/`, `ui/` | see `OD_UI.md`, `OD_WORLD.md`, `OD_FLOW.md` |
| Python parity model | `tests/parity/od_model.py` (mirror of the C# arithmetic), `tests/parity/od_dataset.py` (synthetic city) | test-only; not shipped |
| Tests | `tests/OdCore` (self test, typed API, parity), `tests/test_od_core.py` | the C# core and `od_model.py` are checked against each other on 31 queries |

## 2. The recorder

The panel's recorder switch (`OdService.SetEnabled`) turns it on (default ON since the options page work, see `OPTIONS.md`; settings are saved in `ModsData/CS2Od/od/od_settings.json`, global to all cities, and come back at the next launch).
The recorder starts a cycle only once the loaded city's identity is known (section 3). Every
`interval_game_minutes` (default 20, 5..720) of game time it runs one **cycle**.

* **Enumeration, complete and sliced.** A cycle visits the 16 `UpdateFrame` groups of the movers (the mover query of the lab's `/state/paths` read: `PathOwner + PathElement + Transform +
  UpdateFrame`, any of Car / Train / Watercraft / Aircraft / Human, not parked, not a trip source, not a group follower). Group by group, the group's entities are copied out of the
  query once (a plain managed array: nothing native lives across ticks), then decoded a few at a time under a wall-clock budget per tick (`budget_ms`, default 2.5, at most 3.0; the
  clock is read every 4 movers). Starting a cycle (district outlines and names) is a tick of its own. An entity that died between the listing and its turn is skipped
  (`EntityManager.Exists`); one born in between is picked up by the next cycle. `Status().worst_tick_ms` is the number to hold under 3.
* **Decoding** is the derivation of the lab's `/state/paths` read, re-implemented here: class (`PcPed ...`), purpose (`TravelPurpose` of the resident or the car's keeper, truck and taxi
  flags), origin = `PathInformation.m_Origin` else the first path element, destination = `Target.m_Target` else `PathInformation.m_Destination` else the last element, a delivery
  truck's origin = its owner company's property (`PthTruckStart`), transit lines = the owners of the `Game.Routes.Segment` elements of a pedestrian's path (a transit vehicle: its
  `CurrentRoute`). Riders (a pedestrian with `CurrentVehicle`), carriages and movers with an empty `PathElement` buffer are skipped. A trip end resolves through
  `PropertyRenter` and the `Owner` chain (6 hops) to a building, outside connection, stop, edge or node.
* **Zone** of an end = the name of the smallest district outline that contains it (point in polygon on `Game.Areas.Node`), else a 500 m cell label `cell_<ix>_<iz>`, else `outside`
  (outside connection) or `?` (no position). Zones are keyed by NAME, never by entity id.
* **Typology** of a building end: from the zone prefab of its `SpawnableBuildingData` (`NA Residential Low` -> `res_low`, `... Medium Row` -> `res_row`, `... Medium` -> `res_medium`,
  `... High` -> `res_high`, `... Mixed` -> `res_mixed`, `Commercial` -> `commercial`, `Industrial` -> `industrial`, `ZoneData.IsOffice()` -> `office`); a prefab with `ServiceObjectData`
  -> `service`; a stop / station -> `transit_stop` / `transit_station`; outside connection -> `outside`; a lane edge or node -> `other`; unresolved -> `?`. Rules are in
  `OdTypology.cs` (plain string rules, unit-tested).
* **Counting once per day.** The identity of a trip is a 64-bit hash of (mover entity index + version, purpose, destination position); the day's set of identities (`OdIdSet`, about 12 bytes per identity,
  sharded so it never grows in one big step, at most 8 million identities: past that new trips are dropped and counted in `dropped`) is released (not just cleared) at the day rollover and on a load. A trip seen by several cycles is counted once (`od_status.last_cycle.duplicates`). Transit vehicles (bus, tram, train, subway, ferry, ship, aircraft,
  service) keep one entity for days, so their identity also includes the cycle number: for them a count is "vehicle runs observed", and `pax` (passengers aboard) is what to read.
* **Expansion estimate.** A cycle sees a trip only while it is under way; a trip of duration D (`PathInformation.m_Duration` * 60 frames, at least 600) is seen with probability
  min(1, D / interval). Each counted trip also adds weight 1/p (at most 20) to `est`. `trips` is what was counted, `est` the estimate of all trips; `od_status.today.coverage[class]`
  = trips / est. With the default 20 game minutes most trips outlast the interval, so coverage is near 1 for cars and walks of any length; shorten the interval to see short trips.
* **Cell key** (per day): slice (12 two-hour slices, 0 = 00-02) | class | purpose | origin typology | destination typology | origin zone | destination zone | transit line (a
  multi-line trip is `Bus 5+Tram 2`), packed in 64 bits; each cell holds `n` (unique trips), `pax`, `est`. The string tables are per day. A day is capped at 400,000 cells (past it,
  new cells drop their typologies and line; past 1.25 x it drops the count and tallies `dropped`). The cell table is split into 32 dictionaries so a growing day never rehashes everything inside one tick, and a new day's table is
  pre-sized from the last day's cell count.
* **Day** = `TimeSystem.GetDay(frame, TimeData)`; the hour of day = `TimeSystem.normalizedTime * 24`. A save load / restore aborts the cycle in progress, clears the entity caches and
  the identity set, and starts a cycle at the next tick; the city identity is read again (a different city re-opens the store, section 3.3) and an older save of the same city (time going back) starts a new timeline instead of
  counting into the old day's file (section 3.4).

## 3. Cities, persistence and timelines

The data is keyed by CITY. Two cities, or an older save of one city loaded after later days were recorded, never write into the same file.

### 3.1 The identity of a city

**Chosen: the game's session id of the playthrough**, `Game.PSI.Telemetry.GetCurrentSession()` (a `Guid`), read by `OdRecorderSystem.ReadIdentity`. The key is its 32 lowercase hex digits (`OdCityIdentity.FromSession`).
The display name is `CityConfigurationSystem.cityName`, the map name `MapMetadataSystem.mapName`, the game version `Game.Version.current.fullVersion` (all for display only; none is part of the key).

Why this one, with the decompiled evidence (lab repository `data/decomp_game/`):

| Question | Answer | Evidence |
|---|---|---|
| Is there an id that survives a re-save and a rename? | Yes: `SaveInfo.sessionGuid`, stored in the save's metadata and refreshed on every save with the id of the running session, so every save of one playthrough carries the same value | `Game.Assets/SaveInfo.cs:64` (property), `Game.SceneFlow/GameManager.cs:959` (`meta.sessionGuid = Telemetry.GetCurrentSession()` inside `Save`) |
| What happens when a save is loaded? | The load path passes the save's `sessionGuid` on, and `Telemetry.OpenSession` makes it the running session | `GameManager.cs:1154-1160` (`GetSessionGuid`), `1180` / `1197` (`Load(... GetSessionGuid(purpose, target.sessionGuid))`), `1114` / `1119` (`Telemetry.OpenSession(sessionGuid)` for Game and Editor), `Telemetry.cs:1448-1456` |
| New game? | A new random guid: a new playthrough is a new city, also on the same map and with the same name | `GameManager.cs:1156-1158` (`NewGame` / `NewMap` -> `Guid.NewGuid()`) |
| Can a mod read it? | Yes: `Telemetry` is a public static class and `GetCurrentSession()` public; it is the live value, valid as soon as loading ends (the session is opened inside `Load` (`GameManager.cs:1119`) before the state leaves Loading (`1064` .. `1138`, `isGameLoading` at `265`), and the recorder only runs when the game is not loading) | `Telemetry.cs:34` (`public static class Telemetry`), `1442-1445` (`GetCurrentSession`), `571-575` (`Session.Open` keeps the given guid, makes a random one only for an empty guid), `GameManager.cs:2399` (`Telemetry.gameplayData` is created with the systems, so `OpenSession` is never a no-op in game) |
| Why not the city name? | The player can rename the city at any time (`ToolbarBottomUISystem` `setCityName`) and two cities can share a name; the name is saved in the config (`cityNameInConfig`) and is shown here but never keyed | `Game.UI.InGame/ToolbarBottomUISystem.cs:93-96`, `Game.City/CityConfigurationSystem.cs:70`, `269`, `322-329` |
| Why not the save's asset guid (`SaveGameMetadata:<guid>` in `SceneFlow.log`)? | It is the id of ONE save file: every save (and autosave) of the same city has another, so it would split a city into many | `GameManager.cs:1054`, `1108`, `1197` (`saveGameMetadata.id`, the file's asset id, is only the "instigator" of the load context; the session id is a separate argument) |
| Map name / start frame? | Not unique per city (many cities share a map, every new city starts at the same frame) | `Game.UI/MapMetadataSystem.cs:197`, `Game.Common/TimeData.cs` |

**Fallback.** If no session id shows up for 120 consecutive ticks (never seen in the game: `OpenSession` runs at every load), the key is `fb_` plus 16 hex digits of a hash of the lower-cased name and map name
(`OdCityIdentity.FromNameAndMap`; `source` = `name+map` in `city.json`). A key from the fallback is renamed-fragile by nature; it only exists so that a recorder never records into a wrong or shared folder.
**Known limit:** a save made by a very old game version has no session id; the game then opens a RANDOM session at each load until the next save writes it, so loading such a save twice before re-saving it gives
two city folders (the second one is small, and `Delete data` removes it). The mod cannot tell that case from a new game on the same map. Not verifiable without such a save.

### 3.2 Layout

```
<Application.persistentDataPath>/ModsData/CS2Od/od/
    od_settings.json                          the recorder settings, global to all cities (enabled, interval, classes, keep_days, max_disk_mb, budget_ms)
    <cityKey>/city.json                       {v, key, name, map, source, first_seen, last_seen, game_version, active_branch, branches:[{id,parent,fork_day,created}]}
    <cityKey>/od_day_NNNNNN.jsonl.gz          game day N, timeline (branch) 1
    <cityKey>/od_day_NNNNNN.bK.jsonl.gz       game day N, timeline K >= 2
    _legacy/                                  day files that earlier versions left in the root, moved here once at start (a "city" nobody owns; listed in Cities, deletable, never mixed into a city)
```

`<cityKey>` is `[a-z0-9_]{1,64}`: a key can never name a path outside the root (`OdCities.IsValidKey`; every delete validates it). `first_seen` / `last_seen` are UTC (`2026-11-01T10:00:00Z`); `last_seen` is set when the city is bound and
at every flush (so it is "last played"). A day file header carries `city`, `branch` and `day` as well (the file name decides). Day files are otherwise as before:

```
line 1  header   {"v":1,"city":key,"branch":b,"day":N,"closed":bool,"trips":..,"est":..,"cycles":..,"cells":..,"dropped":..,"first_frame":..,"last_frame":..,"interval_min":..,"slice_hours":2,
                  "classes":[..],"zones":[{"n":name,"k":0|1|2|3,"c":obs,"mx":..,"mz":..,"px":..,"pz":..}, ...],"purposes":[..],"types":[..],"lines":[..],
                  "cls_seen":[14],"cls_counted":[14],"cls_est":[14],"cls_no_duration":[14],"slice_cycles":[12]}
line 2+  cell     [slice,class,origin,destination,purpose,originType,destType,line,n,pax,est]      (ids into the header tables; class = index in the 14 path classes)
```

Zone kind `k`: 0 district, 1 cell, 2 outside, 3 other. `px/pz` is the district outline's centroid, `mx/mz` the mean of the observed trip ends (the fallback, and the position of `outside`). The current day is flushed
every 3 cycles, at the day rollover, on `flush=1`, when the recorder is switched off, when the city changes and when the system is destroyed. The write is on a worker thread (the cells are copied on the game thread
first: 1.8 ms for 291,000 cells, see section 8), to `<file>.tmp` and then `File.Replace` / `File.Move` (atomic); leftover `.tmp` files are deleted at start. At start the headers of the open city's files are read (cheap)
so `Days()` lists everything at once; a day's cells are loaded from its file when a read first needs it (about 130 ms for 291,000 cells) and the last 4 days stay in memory. A write queued for a day that was deleted never
brings the file back (the store remembers deleted days), and a write still running for the previous city finishes in that city's folder. Not persisted: the identity set (see limits).

### 3.3 The recorder follows the loaded city

`OdRecorderSystem` reads the identity right after every load and then every 64 ticks (a rename). `OdRecorderCore.BindCity(identity)`:

* **no identity yet** (null): the store is unbound (no city's data is listed or read), `CycleDue` is false, `idle_reason` = "waiting for the city identity". Nothing is recorded into a guessed folder.
* **same key**: only the name / map in `city.json` is refreshed.
* **another key** (a load of another city, or the first bind): the cycle in progress is dropped, the day in progress is flushed to the OLD city's folder, `OdStore.Bind` re-points the store at the new city's folder (memory
  copies are dropped; `city.json` is created or updated, `first_seen` kept, `last_seen` = now), keep_days and the disk cap are applied, and the next cycle decides the timeline (3.4).

`OdService.Create` does not bind anything: until the first bind the panel shows no data.

### 3.4 Timelines (an older save of the same city)

Inside one timeline the game frame only goes forward. After a load (and on any frame that jumps back by more than 64 frames) the first cycle calls `OdStore.ChooseWriteBranch(frame, day)`:

* every timeline of the city has a last recorded frame (`last_frame` of its day files, or the day in memory); the timeline to continue is the one with the **greatest last frame that is not ahead of the current frame**
  (so loading the newest save continues the newest timeline, and a later save of an older timeline continues that one);
* if every timeline already reached a later frame, an OLDER save was loaded (time went back): a **new branch** `K = max + 1` is created, `parent` = the branch that was active, `fork_day` = the day being recorded.
  Its files are `od_day_N.bK.jsonl.gz`; the old timeline's files are not touched, and `BranchNotice` / `od_status.city.branch_notice` says so (the panel shows it, and `Mod` logs it).

**What a read sees** is ONE timeline, the "viewed" branch (default: the branch being recorded into, i.e. the newest one): its own days, plus its parent's days below the fork day (the history before the restored save), plus the
grandparent's below the smaller fork, and so on (`OdBranchChain`). Days of an older branch above a fork belong to the other timeline and are not shown. `od_days` lists `branches` (id, parent, fork_day, days, first/last day,
trips, bytes, first/last frame, `active`, `viewed`) and each day's `branch`; `view_branch=N` (in `Set`, or `OdService.Configure(ViewBranch = N)`) reads another timeline, `0` = the newest again.
The day of the fork itself is recorded from the restored save onwards in the new branch (the half of that day recorded before the restore stays in the old branch): one day per timeline is therefore partial at a fork.

Heuristic limits: the lineage is decided by frames only. (1) A save of timeline A loaded while timeline B (which went further) is the one with the greatest last frame not ahead of the loaded frame continues B (rare;
two timelines of one city only diverge when the player restores a save). (2) A frame within 64 of the last recorded one counts as the same timeline. `city.json` lost: the branches are rebuilt from the file names
(parent = the next lower branch, fork = its first day) and the highest branch becomes the active one.

### 3.5 Retention and the disk cap

* **keep_days (default 14, 1..120) applies per city.** The newest `keep_days` days of a city's ACTIVE timeline are kept; every day file of that city older than the cutoff goes, whatever its branch (`OdRetention.PlanKeepDays`).
  It runs at every day rollover of the open city and when a city is bound, and **at start for every city folder on disk** by that city's own newest day, so a city you stopped playing is trimmed too, and one city's newest day never
  trims another's.
* **Overall disk cap, `max_disk_mb` (default 500, 0 = none, else 50..100000)..** It is part of `od_settings.json` (schema stays 2; a file written before it reads as 500). When the day files of all cities exceed it, the oldest days (lowest day number, then lowest branch) of the **least recently played city**
  (`last_seen`) are deleted first, then the next city, the loaded city last; the day file being recorded is never deleted. A city left without day files is removed with its folder (`OdRetention.PlanDiskCap`, `OdCities.EnforceCap`).
  Checked at start, at every day rollover, when a city is bound and when the setting changes. Panel: the cap dropdown in the Cities section; `Set max_disk_mb=N`.
* **Deleting a city** (panel: "Delete data" with a second "Yes, delete" click, or "Delete all data"; `Set delete_city=<key>|all&confirm=delete_city`) removes the city's whole folder. The loaded city is cleared instead (its folder
  and `city.json` stay, recording starts over in a fresh timeline). The options page's "Clear all recorded data" (`OdSettingsHub.ClearAllData`) ends in the same call (`OdService.Configure` with `DeleteCity = "all"`), then sweeps leftover recorded files (`OdSettingsHub.IsRecordedDataFile`: day files of every timeline, `.tmp` files, `city.json`). Only files this mod wrote are deleted; a city folder that holds anything else stays. A delete without the confirm parameter, with an invalid key (`../x`) or an unknown key is a bad request and removes nothing.
* **Legacy files** (a flat `od_day_*.jsonl.gz` in the root from versions before city keys) are moved to `_legacy/` at start. The owner's older days in `ModsData/CS2Bridge/od` (the research repository's folder) are not touched; copy
  them into a city folder by hand if wanted (rename each file to the city's key folder).

## 4. Reads and the action

All reads answer from the accumulated tables only; they touch no ECS data. Parameters (a query dictionary, which is also what the panel sends), all optional unless said: `day` = `latest`
(default) | `N` | `N-M` | `all` | `latest-K`; `slice` = `N` | `N-M` (0..11); `class` (comma list); `purpose` (names or groups `work school shopping home leisure service other`); `o_type`,
`d_type`, `type` (typologies, `res` = every `res_*`; `type` = either end); `line` (substring); `origin`, `dest`, `any_zone` (zone names, `;` separated); `measure` = `trips` | `est` | `pax`.

| Read (`OdService`) | What |
|---|---|
| `Days()` | the days of the viewed timeline of the CURRENT city: trips, est, cycles, cells, zones, closed flag, per-class coverage, file size, slice labels, each day's `branch`; plus `city` {key, name, map, source, first/last seen, game_version}, `branch` (viewed), and `branches` (id, parent, fork_day, days, first/last day, trips, bytes, frames, active, viewed) |
| `Cities()` | every city folder with data: key, name, map, days (and first / last day), files, branches, bytes, last_seen, `current`, `legacy`; the loaded city first, then the most recently played; `disk_cap_mb`, `total_bytes`. The panel's Cities section |
| `Matrix(q)` | zone-pair rows (`origin`, `destination`, `trips`, `est`, `pax`, `value`, `share`, `share_of_origin`, `dominant_mode`) over the filters; `by=` adds dimensions (`class purpose purpose_group slice o_type d_type line day`); `top` (200), `min`, `internal=0`; the `zones` list gives `x`, `z`, `kind`, `out`, `in`, `internal` |
| `Spider(q)` (`zone=`) | the centre zone's totals and top `top_n` partners for `direction` out / in / both: trips, mode split (`modes`, `mode_share`), `share_of_total`, `dominant_mode`, `purpose_groups`, `x`/`z` centroid of every zone, `distance_m`, `bearing_deg`, an `(others)` row; and a `radar` block per zone (`radar=centre` default, `top`, `all`, `none`): axes `modes`, `purposes`, `time_of_day`, `compass`, `typology`, each with `labels`, `out` / `in` shares and `out_n` / `in_n` values. An unknown zone is `found=false` with `similar` names |
| `Compare(q)` (`day_a=`, `day_b=`) | day (or range) A against B (`day_b` default latest); `slice` (both) or `slice_a` / `slice_b`; per pair `a`, `b`, `delta`, `delta_pct`, `share_a`, `share_b`, `share_delta_pp`; `mode_share` with `shift_pp`; `zones.gained` / `lost`; `per_day=1` (default) divides each side by its days; `sort` delta / share / a / b |
| `Status()` | on/off, `idle_reason`, `city` {bound, key, name, branch, view_branch, branches, branch_notice}, `max_disk_mb`, last and worst cycle ms (summed work of all ticks), `worst_tick_ms`, movers decoded / counted / duplicates / skipped, trips today (`dedupe_set`, `dedupe_bytes`), per-class coverage, disk numbers (`last_snapshot_ms`, `cap_freed_bytes`) |
| `Set(q)` / `SetEnabled` / `Configure` | `enabled`, `interval_game_minutes`, `classes` (default `pedestrian,car,bus,taxi,truck`), `keep_days`, `max_disk_mb` (0 or 50..100000), `budget_ms`, `view_branch=N` (0 = newest), `flush=1`, `run_now=1`, `clear_day=N|all` with `confirm=clear` (a day of the viewed timeline of the current city), `delete_city=<key>|all` with `confirm=delete_city`. Validates every value first (a bad one applies none). Own state only: no game write |

## 4b. In-process API for the UI

The query layer is plain C#. `CS2Od.OdService` is the one object (`OdService.Instance`, null until `OdRecorderSystem` has been created; the query-dictionary reads are thin forwards to the very same
methods: `OdFilter.ParseMatrix / ParseSpider / ParseCompare` turn a query into the typed filter, nothing else differs). Everything is
game-free C# (namespace `CS2Od`, no host type) and every call returns the JSON text of the reply body (`OdJsonReader.Parse` gives a `Dictionary<string, object>` /
`List<object>` / `double` / `string` tree if a typed object is wanted; `OdService.Wrap(root, body)` adds a root key). Call it on the game's main thread (from a UI system's `OnUpdate`
or a binding handler of the game's own UI), as the query reads do; the store is not thread safe. Errors: `OdBadRequest` (a bad value, message for the user), `OdUnavailable`.

```csharp
OdService od = OdService.Instance;                       // null: the module is not running
OdFilter f = od.NewFilter("latest");                     // days: latest | N | N-M | all | latest-K  (od.Days() lists what exists)
f.SliceFrom = 6; f.SliceTo = 9;                          // two-game-hour slices 0..11 (06-08 .. 18-20)
f.Classes   = new HashSet<string> { "pedestrian", "bus" };               // modes (null = all recorded)
f.Purposes  = new HashSet<string> { "work", "going_home" };              // purpose names or groups work school shopping home leisure service other
f.OTypes    = new HashSet<string> { "res" };             // origin typologies (res = every res_*, or res_low res_medium res_high res_row res_mixed commercial industrial office service transit_stop transit_station outside other)
f.DTypes    = new HashSet<string> { "office", "commercial" };            // destination typologies; f.AnyTypes = either end
f.Origins   = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Maple Junction" };   // origin zones; f.Dests = destination zones; f.AnyZones = either end
f.Line      = "bus 5";                                   // substring of a transit line name
f.Measure   = "trips";                                   // trips | est | pax
f.MinValue  = 20;  f.TopN = 50;                          // drop rows below 20, at most 50 rows (0 = the read's default)

string matrix = od.Matrix(f);                            // od_matrix body: zone-pair rows; f.By = {"class","slice"} adds dimensions; f.Internal = false drops intra-zone trips
f.Zone = "Maple Junction"; f.Direction = "both";         // out | in | both
f.TopN = 10;       f.Radar = "centre";                   // none | centre | top | all
string spider = od.Spider(f);                            // od_spider body: partners with trips, mode split, share, centroid x/z, plus the radar block(s)
OdFilter a = od.NewFilter("10"), b = od.NewFilter("11"); // slice-matched: set SliceFrom/SliceTo on both; options (TopN, Sort delta|share|a|b, PerDay, MinValue, ZonesTop) are read from a
string compare = od.Compare(a, b);                       // od_compare body
string days = od.Days();                                 // od_days body
string status = od.Status();                             // od_status body: on/off, cycle ms, worst tick ms, trips today, coverage
```

| Call | Equals | Notes |
|---|---|---|
| `OdService.Matrix(OdFilter)` / `OdQueries.Matrix(OdStore, OdFilter)` | the query form | `OdFilter` fields: `Days` (via `NewFilter` / `SelectDays`), `SliceFrom/SliceTo`, `Classes`, `Purposes`, `OTypes`, `DTypes`, `AnyTypes`, `Origins`, `Dests`, `AnyZones`, `Line`, `Measure`, `MinValue`, `TopN`, `By`, `Internal` |
| `OdService.Spider(OdFilter)` | the query form | adds `Zone` (required), `Direction`, `TopN`, `Radar`; an unknown zone answers `found=false` with `similar` |
| `OdService.Compare(OdFilter a, OdFilter b)` | the query form | each side has its own days and slices; the other filters should be set equal on both; options from `a` |
| `OdService.Days()` / `Status()` / `Cities()` | | no filter |
| `OdService.NewFilter(days)` / `OdFilter.ForDays(store, days)` | | a filter with only the days set |
| `OdService.SetEnabled(bool)` | | the UI toggle; persists in `od_settings.json`; returns the recorder-settings body (settings, `applied`, `status`) |
| `OdService.Configure(OdRecorderRequest)` | | nullable `Enabled`, `IntervalMin`, `Classes`, `KeepDays`, `MaxDiskMb`, `ViewBranch`, `BudgetMs`; `Flush`, `RunNow`, `ClearDay` + `ClearConfirmed`, `DeleteCity` + `DeleteConfirmed`; every field validated first, a bad one applies none |
| `OdService.RecorderEnabled` | | the current switch, for a checkbox |

The recorder is ON by default (20 game minutes, 2 ms budget; `OPTIONS.md` section 2); the UI and the options page switch it with `SetEnabled(true)` or an interval / class change through `Configure`, and the choice is saved
in `od_settings.json`. A panel that wants a live status line polls `Status()` (cheap: no ECS access) and, for a "recording..." indicator, reads `cycle_in_progress`, `last_cycle`,
`today.trips`. To draw a map layer from `Spider()`: `centre.x/z` and each partner's `x/z` are map metres (x east, z north), `bearing_deg` is 0 = north clockwise, `value` is in the chosen
measure. `tests/OdCore` checks that the typed calls and the query forms return byte-identical text, and the C# core against `tests/parity/od_model.py` on 31 queries.

## 5. Limits (known, by design)

1. A cycle is a snapshot: a trip shorter than the interval can be missed (see `est` and `coverage`). Nothing is observed between cycles.
2. Entity ids change on a load, so a trip under way across a save load is counted again afterwards (the identity set is cleared at a load). A re-routed mover keeps its identity (origin
   is not part of it), but a mover that gets a new purpose and the same destination within a day is counted once.
3. Pedestrian groups: only the leader carries a path (group members are left out by the mover query), so a family walking together counts once.
4. Transit vehicles are counted per cycle (run observations), not per trip; riders appear as the pedestrian trip with a `line`. A journey with a transfer shows its lines as `A+B`.
5. `PathInformation.m_Duration` is the pathfinder's estimate of the whole path (a transit rider's duration includes the ride, which is not observable as a walker), so `est` for those
   walkers is low-biased; the unit (60 frames per second) is taken from the paths read and is to be checked live.
6. Zone centres are outline centroids (or the mean of the observed ends for `outside`); a district edited during a day uses the latest outline for the whole day's zone name lookups of
   later cycles, and the centroid recorded for that day is the last one.
7. Restoring an older save of a city starts a new timeline (branch) instead of mixing into the old day files; the choice is made from frames alone (section 3.4 lists the heuristic's limits), and the day of the fork is partial in
   each timeline. `Configure` with `ClearDay` removes a day of the viewed timeline.
8. First read over many days loads each day's file (about 50 ms per 100,000 cells) on the game thread; the day list and recent days are cheap.
9. District names that appear twice are one zone; an unnamed district is skipped.
10. Typology of a lane-edge or node end is `other` (about 12 % of origins in the Python census were such); trips between two such ends carry no typology.
11. A save that predates the session id (see 3.1) gets a new city folder at each load until it is re-saved.
12. The 400,000-cell day budget is a hard bound: a day whose cells all differ (the uniform random worst case of the scale test, 2.2 M trips over 500,000 cells) drops trips and counts them in `dropped`; a realistic skewed
    500k-mover city used 291,000 cells and dropped none (section 8).

## 6. Live checks (what was verified, what is open)

The first live run (below, section 7) verified items 1 to 10 and 13. Still to do in the standalone mod, see `OD_LIVE_TEST_REPORT.md` and `TODO_RELEASE.md`: frame cost with the recorder on at speed 3
on a big city (p99 against off), memory after many days, `est` with a 5-minute interval, and bus rows (`measure=pax`) against the transit load of the same lines.

1. Start, check `Logs/CS2Od.log`: "OD recorder system created". `Status()` shows `enabled=false`, `Days()` no days. A wrong `OdHost.DataRoot` shows as `disk.io_error`.
   Load a city: the log shows "OD recorder: city <name> (session key <32 hex>) bound", `ModsData/CS2Od/od/<key>/city.json` exists, `Status().city.key` equals the folder name, and the key is the same after saving under another
   name, renaming the city and reloading that save (the identity checks of 3.1 are the part that needs the game).
2. Switch the recorder on and run one cycle: `last_cycle.groups == 16`, `ticks` in the tens, `max_tick_ms` and `worst_tick_ms` <= 3, `errors == 0`, `last_error` null.
3. Typology: matrix `by=o_type` / `d_type`: the shares of `res_other`, `other` and `?` must be small (else the zone prefab names differ from the tokens in `OdTypology.cs`).
4. Zones: the district names equal the game's districts; `x` / `z` land inside the district; outside connections are `outside`; `cell_*` zones appear only outside every district.
5. Duplicates: run a cycle twice in a row: `counted_new` of the second must be near 0.
6. Day rollover: the day file appears, the old day is `closed=true`; with `keep_days=2` old files are deleted.
7. Save reload: the days are still listed, `idle_reason` is "waiting for the first cycle after a load", counts keep growing, no `errors`, settings kept.
8. Pause: enabled while paused, one cycle completes and no second one starts until the frame moves.

## 7. Live findings (2026-11-28, first run in the game, in the research repository's build)

* **Runs.** About 3.5 hours of play recorded six game days (43..49); a day file is about 200 KB, a cycle about 330-380 ms of summed work spread over about 130 ticks, worst tick 2.6-2.7 ms
  after the first cycle of a session (the first cycle after a load measured 11-19 ms: one-off set-up). Day totals of five complete days: 175-187k trips (spread 2 %).
* **Clock.** `hour` is the game's own clock (`TimeSystem.normalizedTime`); the frame-derived hour used by the Python tools is 8.23 h ahead on the lab's test save (see GAME_CLOCK.md).
* **Same-instant check against the census** (game paused at one moment, `transit_od_census_v2.slice_census` against one recorder cycle, frame 21,453,918):
  pedestrian 16,561 vs 16,525, car 2,489 vs 2,573, taxi 283 vs 283, truck 796 vs 797, bus 182 vs 183 (within 1-4 %).
* **Bug found and fixed: route-pending movers.** The first version skipped every mover whose `PathElement` buffer was empty (4,451 pedestrians in that cycle, 25 % of the pedestrian movers,
  mostly walkers whose route is not computed yet). They are now counted from `PathInformation` / `Target` and their own position (flag `Pending`), and a trip counted while pending is moved
  to its final cell (with its line and typologies) if the same identity is seen again with a route (`OdDay.PendingCounts`, day totals unchanged; tested in `tests/OdCore`).
  `od_status.last_cycle` now has `skipped_by_reason` (gone, class_not_wanted, carriage, rider_aboard, no_route) and `skipped_by_class`. Typical cycle after the fix: 7.4k riders aboard
  vehicles (correctly skipped: the vehicle carries them), 0.8k other classes (bicycle, service, train, ship, aircraft), about 70 without a route.
* **Known gap: transit line on rider trips.** Only about 5 % of recorded pedestrian trips carry a transit line, against about 23 % of pedestrian trips in the census (at one instant 3,782 walkers
  to a stop and 2,078 waiting at stops have a line). A walker is seen once, usually before its transit leg is known, and after boarding it is a rider aboard a vehicle (skipped by design).
  Use the game's own transit statistics for ridership per line; the zone, typology, class and purpose OD of the recorder is unaffected.
* **`est` / `coverage`.** For pedestrians (and any mover without `PathInformation.m_Duration`) `est` equals the count, so `coverage` reads 1.0 trivially. Do not read it as completeness.
* **Day files and save reloads (fixed in this repository, see section 3).** Loading a save (or restoring a checkpoint) used to reopen the day's file and count again from an empty identity set, so repeated loads of the same
  moment inflated that day (seen with day 42 here), and two cities shared the folder. Now the data is keyed by city and a restored older save starts its own timeline; not yet re-run in the game.

## 8. Scale test (game-free, `tests/OdCore/CityTests.cs` `ScaleTests`; runs with `python run_tests.py`, about 10 s)

A synthetic big city: **500,000 movers per cycle, 40 cycles in one game day** (a 36 game-minute interval), 12 % of the identities new per cycle (trips outlast the interval), 60 districts with a long-tailed trip
distribution, 5 modes, 8 purposes. It is the recorder core (`Observe`, identity set, cells, tables) driven by the recorder's own time slicing (a tick ends when 2.5 ms are used up, clock read every 4 movers). The ECS decode cannot run
without the game, so its cost is taken from the live run (about 11 microseconds per mover) and added to each mover's slice. Numbers of the last run:

| What | Result |
|---|---|
| Observed | 20 M `Observe` calls, 2,705,649 unique trips in the day, 291,110 cells, 0 dropped |
| Counting cost | 277 ns per mover in the model; 138 ms per cycle; with the live decode cost 5.6 s of work per cycle = about 2,235 ticks of 2.5 ms, inside the 6,554-frame interval (so a cycle finishes in 34 % of an interval) |
| Per-tick work | 89,400 ticks: median 2.51 ms, p99 2.54 ms, worst 2.7-2.9 ms outside GC pauses (budget 2.5 ms; the system's hard limit is 3 ms); no single `Observe` over the 2.5 ms budget, worst about 0.6 ms |
| Memory of the dedupe set | 32.0 MB for 2.7 M identities (12.4 bytes each; the `HashSet<long>` it replaced needs 55.2 MB, 21.4 bytes each, and kept its capacity after `Clear`) |
| Across days | a closed day releases its set: after 4 more days the closed days in memory hold 0 bytes of identities (before: up to 4 x 55 MB retained); the next day's cell table is pre-sized from the last |
| Day file | 2.4 MB for 291,110 cells (8.5 bytes per cell), gzip |
| Flush | game thread (copy of the cells) 1.8 ms; write (gzip, worker thread) about 420 ms |
| Load | start-up header scan 1 ms per city folder of this size; first read of the day 127 ms |
| GC | 138 gen0 and 1 gen2 collections during the 20 M calls, 162 ms paused in total; the pauses that hit a single call (about 5 ms) are the runtime's, reported separately |

What the scale test showed and what was changed because of it:

1. One `Dictionary` of 400,000 cells rehashed in a single call: a **10 ms stall** inside a tick at the day's growth steps. Fixed: the cell table is 32 dictionaries (a rehash is 1/32 as big, worst call 0.6 ms) and a day's table is
   pre-sized from the previous day.
2. The dedupe set was a `HashSet<long>`: 21 bytes per identity, one 50 ms-class resize at 4 M entries, and `Clear()` at the day rollover kept the full capacity (the last 4 days stayed in memory with it). Fixed: `OdIdSet`
   (sharded open addressing, 12 bytes per identity, 1/64-size growth steps), released at the day rollover, and capped at 8 M identities (`dropped` counts what a cap loses).
3. The snapshot a flush takes on the game thread went through an enumerator; it is a direct copy now (1.8 ms for 291 k cells instead of 4.3 ms).
4. With a uniform random trip distribution (every trip in a different cell, 2.2 M trips over 500,000 cells) the cell budget drops 81 % of the trips, counted in `dropped`. That is the designed bound (limit 12), not a leak: a
   realistic distribution fits (this test).

What it does not prove: the ECS decode of 500,000 movers (about 5.5 s per cycle by extrapolation) and the real GC behaviour of the game's runtime; both need the game.

