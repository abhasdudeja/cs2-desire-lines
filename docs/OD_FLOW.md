# Road-flow overlay: the OD filter drawn on the actual roads

> Origin: this document was written in the research repository this mod was extracted from (commit af807a2, tag `od-fork-point`). Paths, names and commands are updated for this repository; where a passage still talks about the lab (its HTTP bridge, Python tools or saves) it is kept as history and is marked as such.

Written 2026-11-28 with the game closed. **The DLL builds (0 errors, the Burst draw job compiled), the game-free core is tested (690 checks), the front end builds and its 17 flow tests pass; nothing here has run in the game.**
Section 7 is the live test, section 8 how to judge the result, section 4 says what is verified from where and what is inferred.

The overlay answers "which streets carry THIS demand": switch it on, pick the trips (the OD panel's own filter, or the section's own copy: origin type `res_high` to destination `commercial`, mode, purpose, origin or
destination zone, time slice) and the roads those trips use are drawn **on the map**, coloured, thickened and made more opaque by how many of the trips use each road piece, one ribbon per direction. A legend (weakest / median /
strongest and the colour ramp) is in the section. It is the "level 2" of the OD panel (`OD_UI.md`): level 1 is the zone-to-zone desire lines.

```
mod:   recorder cycle (OD_STORE.md)  --each mover with a route-->  hook (IOdPathObserver, null check when off)
         --> OdFlowCollector: filter match, dedupe per window, PathElement lanes -> road pieces  --> OdFlowTracker (rolling window, ranked view)
         --> OdFlowRenderSystem (Rendering phase, before the game's OverlayRenderSystem): one Burst job draws up to 3,000 curves per frame
UI:    FlowSection.js  <-- binding CS2OdFlow/status (JSON: state, legend, window, cost)      --> triggers SetSettings / SetFilter / EnableRecorder / RunNow / Clear
```

## 1. Use

1. Open the OD panel's world tab (after the merge, section 10), "Road flow on the map", press **Show road flow on the map**. The overlay is OFF at every start and costs one null check per mover while off.
2. The overlay is fed by the OD recorder. If it is off the section says so and offers **Switch the OD recorder on** (that also asks for a cycle now).
3. **Which trips**: *Follow the OD panel* (the filters of the OD table: types, zones, mode, purpose, time; the day is ignored, the overlay is live) or *Own filter*. A filter change restarts the window and asks the recorder for a cycle
   now, so the first picture comes after one cycle (seconds), the window fills over the next cycles.
4. **Window**: the last N recorder cycles (a cycle = one pass over every mover, every `interval_game_minutes`, 20 by default, so 6 cycles = 2 game hours) with optional fading of older cycles (decay 1 = a plain count of
   distinct trips, 0.85 / 0.6 = recent cycles count more). **Look**: width of the strongest ribbon, opacity, colour scale (automatic = the strongest road, or fixed), square-root or linear steps, hide below a value, draw at most
   500-3,000 roads. **Counting details**: lanes inside junctions (fills the gaps at intersections), riders along their transit line's road, projected style.
5. A time slice outside the clock's current slice does not age the window: the overlay shows the last window that was inside the slice ("LAST WINDOW") and fills again when the slice comes round.

## 2. Files

| Part | Path | Notes |
|---|---|---|
| Hook | `src/CS2Od/Od/OdRecorderSystem.FlowHook.cs`, five hook calls in `OdRecorderSystem.cs` (abort, reload, cycle begin, tick, cycle end), one in `OdRecorderSystem.Decode.cs` | `IOdPathObserver` + `OdRecorderSystem.PathObserver` (static, null = off). The recorder knows only the interface; it never installs one |
| Core, game-free | `src/CS2Od/Flow/OdFlowTracker.cs OdFlowKey.cs OdFlowRamp.cs OdFlowTripFilter.cs OdFlowSettings.cs OdFlowLegend.cs` | compiled and run on their own by `tests/OdFlow` |
| Game side | `OdFlowCollector.cs` (the observer), `OdFlowRenderSystem.cs`, `OdFlowUiSystem.cs` (group `CS2OdFlow`), `OdFlowHost.cs` (shared static state, status JSON), `OdFlowRegistration.cs` | one `// ODFLOW begin/end` block in `Mod.cs`, one in `CS2Od.csproj` (a `Unity.Burst` reference) |
| Front end | `ui/src/ui/FlowSection.js` (+ `flowStyles.js`), `src/lib/flowModel.js`, `flowStore.js`, `src/host/flowHost.js`, preview `src/previewFlow.js` + `preview/flow.html` | pure logic is tested under `node --test`; the section is a component, not a tab |
| Tests | `tests/OdFlow` (690 checks), `tests/test_od_flow.py` (15: wiring, safety, dotnet, parity), `ui/test/flow.test.js` (17), `tests/parity/od_flow_model.py` (Python mirror) | |

## 3. Design

* **No stored routes, so a tracker.** The recorder does not keep paths. The hook sits inside `DecodeAndCount`, after the trip candidate is decoded and counted, and offers `(trip, class, mover, PathElement buffer)` to the observer, in the same loop and
  **under the same wall-clock budget** (the recorder's budget, 2 ms per tick by default, checked every 4 movers): work done in the hook makes the cycle take more ticks, never a longer tick. Pending movers (no path yet) are not offered.
* **Filter.** `OdFlowTripFilter` applies the OD filter (the very `OdFilter` the reads use: slice range, class, purpose names and groups, origin / destination / either-end typologies with the `res` group, zones, line substring) to ONE
  decoded trip. OdFilter itself tests stored cells (ids into per-day tables), so this adapter repeats those rules on the strings; `tests/OdFlow` proves the adapter's match count equals the sum of `n` over the cells the store's
  own filter passes, for 28 filters over 3,000 trips recorded in 8 cycles in 8 different time slices, and `tests/test_od_flow.py` cross-checks it with the Python model for 20 filters x 12 slices.
* **Dedupe.** `BeginTrip(id)` is false when the trip identity (the recorder's hash of mover, purpose and destination) was counted in a cycle still in the window; a trip longer than the window is counted again once its first cycle has left it.
  For per-cycle classes (bus, tram, train, subway, ferry ...) the recorder's identity includes the cycle number, so the overlay shows vehicle *runs* per window for them (and `measure=pax` weights them by passengers aboard).
* **Path to road pieces.** `PathElement.m_Target` is a lane. Its `Owner` is the road **edge** (an edge lane: key = the edge, direction from `EdgeLane.m_EdgeDelta` and the element's `m_TargetDelta`) or a **node** (an intersection's own lane: key = the
  lane, drawn on the lane's curve; optional). A lane is accepted by the mover's class: car lanes for car / taxi / truck / bus / service, pedestrian lanes for walkers (so a pedestrian-only street is counted for walkers only), track lanes for
  tram / train / subway, car or pedestrian lanes for bicycles; parking and connection lanes are not roads and are skipped. `Action` elements are skipped. A piece counts **once per trip** (a per-trip stamp, no set); a car lane and a sidewalk of the same
  edge are different pieces, so are the two directions. At most `max_path_elements` (800) elements are walked per trip; longer paths are cut and counted in `truncated_trips`.
  **Riders** (opt-in): a pedestrian's path holds `Game.Routes.Segment` elements; with the option on, the segment's own `PathElement` lanes are walked too (the road its bus line runs on).
* **Where on the road.** For each edge lane the collector measures the sideways offset of the lane's middle from the edge's centre line at the lane's mid edge position (to the right of the edge's start-to-end direction), and the tracker keeps
  the value-weighted mean per piece. The renderer shifts the edge's Bezier by that offset (the technique of BetterTransitView's shared-lane offset: `right = cross(up, tangent)`, end handles use the end tangents). It never assumes a driving side or a road width:
  the offset is read from the lanes themselves, so the two directions of a road, and the sidewalks, land where their lanes are.
* **Rolling window.** `OdFlowTracker`: one accumulator per closed cycle (at most 2 x `MaxEdges` pieces while open, trimmed to `MaxEdges` = 20,000 when closed), the last `Window` kept, value = sum over cycles of `decay^age` x (weight sum of the trips of that cycle
  that used the piece), ranked strongest first, weakest dropped past `MaxEdges`. Weight is 1 per trip (`measure=trips`), the recorder's expansion weight 1/p (`est`) or the passengers aboard (`pax`). A cycle outside the filter's slice is not opened and does not age the window.
  Closing a cycle only queues the merge (`EndCycle(true)`); the render system runs it in slices of 6,000 dictionary operations per frame (`Step`), and readers keep the previous view until the new one is swapped in.
* **Rendering.** `OdFlowRenderSystem` (a `SystemBase` registered `UpdateBefore<OdFlowRenderSystem, OverlayRenderSystem>` in `SystemUpdatePhase.Rendering`). The game's `OverlayRenderSystem.OnUpdate` copies its buffer to the GPU and **clears it every frame**, so curves are
  re-submitted every frame: they live in one persistent `NativeArray<FlowSeg>` (capacity 3,000) rebuilt only when the tracker's view, the settings or the camera zoom step change (or every 150 frames, to follow edited roads); per frame the system only completes the
  previous job and schedules a `[BurstCompile] IJob` that calls `Buffer.DrawCurve(color, bezier, width, round)` for each segment (or the `Projected` overload), then `AddBufferWriter(handle)`. Weakest first, so the strongest ribbons are on top. Width scales with the camera zoom
  in 8 steps (BetterTransitView's numbers), so the ribbons stay visible from far away. Curves are lifted by `y_lift` (0.3 m) against z-fighting.
* **Colour ramp** (`OdFlowRamp`): value / scale maximum, square root by default (road flows have a heavy tail; linear would leave most roads invisible), then blue (`#3b6fd8`), cyan, yellow, orange, red (`#e0201b`); opacity runs from 45 % to 100 % of the setting and width from 30 % to 100 %, so the
  picture does not rest on hue alone. The legend block carries min / median / max, the scale in use and five stops (`t`, value, colour, width, alpha), so the front end draws exactly what the game draws.
* **Safety.** Default OFF. The hook is one static null check when off. The recorder wraps every observer call in try / catch and uninstalls the observer after 8 faults (`ObserverDisabledReason`); the render system counts faults and switches drawing off after 5
  (`RenderDisabledReason`); both show in the status as FAULT and clear when the user switches the overlay on again. Read-only: `ComponentLookup` / `BufferLookup` reads only (a test forbids every write API and `EntityManager` in the collector). The draw path allocates nothing
  per frame (a test checks the method for collections, arrays, strings and closures). One observer only: if a second feature wants the hook it needs a multiplexer.

## 4. Verified and inferred

**Verified** (decompiled sources, `data/decomp_game`, `Game.dll` 1.6.x, and the installed mods):

| Fact | Source |
|---|---|
| `OverlayRenderSystem.Buffer.DrawCurve(Color, Bezier4x3, float width, float2 roundness)` and `(Color outline, Color fill, float outlineWidth, StyleFlags, Bezier4x3, float, float2)`; `GetBuffer(out JobHandle)`; `AddBufferWriter(JobHandle)` | `Game.Rendering/OverlayRenderSystem.cs` lines 233-255, 602-638 |
| The overlay buffer is copied and cleared every frame in `OnUpdate` | same file, `OnUpdate` (data `.Clear()` after `SetData`) |
| The game registers `OverlayRenderSystem` last among the Rendering overlay writers (`EffectRangeRenderSystem`, `GuideLinesSystem` ... before it) and those write through `GetBuffer` + a Burst job + `AddBufferWriter` | `Game.Common/SystemOrder.cs` 677-688, `Game.Rendering/EffectRangeRenderSystem.cs` |
| A mod does the same from a `[BurstCompile] IJob` / `IJobChunk` with the `Buffer` as a job field, `UpdateAt<...>(Rendering)`, `m_CameraUpdateSystem.zoom`, lane `Curve` through `ComponentLookup<Curve>`, lateral offset `cross(up, tangent)` | decompiled `BetterTransitView.dll` (`SimpleOverlayRendererSystem`, `RenderTransitLineOverlayJob`), `MOD_STUDY.md` |
| `PathElement { m_Target, m_TargetDelta, m_Flags }`; the buffer is not trimmed while the mover advances (`PathOwner.m_ElementIndex`), `PathElement[0]` stays the trip start | `Game.Pathfind/PathElement.cs`, `ROAD_USAGE.md` section 1 |
| A lane's `Owner` is the edge (edge lanes: `CreateEdgeLane` sets `component.m_Owner = owner`, the edge's entity) or the node; `EdgeLane.m_EdgeDelta`; a lane against the edge has its Bezier inverted and `m_EdgeDelta` swapped (`Invert`) | `Game.Net/LaneSystem.cs` 657, 3130-3137, 4077, 4100 |
| `CarLane`, `PedestrianLane`, `TrackLane` are components of the lane entities | `Game.Net/*.cs` |
| The Burst compile of the draw job (including the call into `OverlayRenderSystem.Buffer.DrawCurve`) | the build's post-processor output: `CS2Od_win_x86_64.pdb` / `_linux_x86_64.so` list `OdFlowRenderSystem.DrawJob.Execute` |
| The recorder decodes every mover once per cycle, under a budget, and its identity dedupe | `OD_STORE.md` sections 2, 8 (live) |

**Inferred / unverified in the game:**

1. That `UpdateBefore<OdFlowRenderSystem, OverlayRenderSystem>(Rendering)` orders the way it reads (it compiles; BetterTransitView registers `UpdateAt` and its buffer is shown one frame late, which would be harmless here too).
2. That absolute (non-projected) quads at the lane curve's height, lifted 0.3 m, do not z-fight with the road mesh, and that bridges and tunnels look right; the `projected` option is the fallback. `roundness = (0, 1)` is copied from BetterTransitView.
3. The zoom scaling constants (`zoom` 1,600..10,000, factor up to 6) are BetterTransitView's range, not measured for these ribbons.
4. That a lane whose `Owner` is a node but is also a road (`Junctions`) behaves as described; the unresolved-lane counter in the status shows how many lanes were skipped.
5. The per-element cost of the lookups (below): estimated, not measured. The numbers in section 5 are the game-free core on a development machine.
6. That left-hand-traffic maps place ribbons correctly: nothing assumes a side, the offsets come from the lane geometry, but it was not looked at.

## 5. Cost and budget

* **Off**: one static field read per decoded mover, nothing else. No allocation.
* **Hook, per matching trip** (measured, game-free core: 6,000 trips x 150 pieces per cycle): `Add` 66-128 ns per piece (one dictionary update), so about 10-19 us for a 150-piece path; 6,000 matching trips per cycle = 60-115 ms of core work, spread over the cycle's
  ~130 ticks. Lane resolution adds, per **distinct lane** of the cycle, about 7 lookups (Owner, CarLane / PedestrianLane / TrackLane, Edge / Node, EdgeLane, two Curves; ESTIMATE 0.2-0.4 us) and per element one dictionary hit; lanes are cached per cycle. A typical filter
  (res_high to commercial, car) matches a few hundred trips per cycle: well under 10 ms per cycle. All of it runs **inside the recorder's budgeted loop**, so no tick exceeds `budget_ms`; a heavy filter only makes a cycle span more ticks. The status reports `hook_ms_last_cycle`,
  `hook_ms_worst_cycle`, trips offered / matched, path elements, truncated paths.
* **Closing a cycle** (the merge of up to 6 cycles x 20,000 pieces into one ranked view): 22-24 ms whole at the cap, so it is not done in the recorder's tick: the render system runs it in slices of 6,000 operations per frame (worst slice 3.3 ms, the final rank-and-swap; about 9 ms in total over ~14 frames, once per
  recorder interval). A typical filtered window (a few thousand pieces) is a few ms in total.
* **Rendering**: the segment rebuild (up to 3,000 `Exists` + `TryGetComponent<Curve>` + a bezier offset) happens only when the view, settings or zoom step change, ESTIMATE under 1 ms (status `render_build_ms`). Per frame: one job completion check, one `GetBuffer`, one job schedule; the Burst job does
  3,000 x `DrawCurve` (each builds a 4x4 matrix and its inverse), ESTIMATE 0.3-1 ms on a worker thread, completed by `OverlayRenderSystem` at the start of its update. Unmeasured live: this is the number to check first (section 7, item 9).
* **Memory** (at the cap): per cycle <= 40,000 entries x ~50 B (arrays + dictionary) = 2 MB, x 7 = 14 MB, the identity table <= 180,000 x 24 B = 4 MB; typical filters use a small fraction. A reload or a filter change frees the window.

## 6. Limits (by design)

1. **Sightings, not a census.** A trip is seen by a recorder cycle only while under way; a trip shorter than the interval can be missed (see `est` and `coverage` in `OD_STORE.md`). The window total is the number of **distinct trips that were seen** using a piece, decayed if the decay is below 1.
   The recorder default 20 game minutes sees most car trips; walks and short trips are under-counted unless `interval_game_minutes` is small (the `est` measure expands by the recorder's 1/p weight).
2. **Window = the last N in-slice cycles.** Not a calendar period; with a time slice chosen, a window can span several days (the last 2 game hours of that slice). Decay below 1 breaks the "value = number of trips" reading (the legend says so only through the setting).
3. **Dedupe is per window**: a trip longer than the window counts again. A trip rerouted keeps its identity (origin is not part of it) but its new path is not counted (the first sighting's path is).
4. **The path is the pathfinder's plan** at the sighting: the part already driven is counted too (the buffer is not trimmed), a reroute after the sighting is not seen.
5. **Pedestrians**: only group leaders have paths (the mover query skips members); sidewalk pieces are drawn at the sidewalk lane's offset; crossings are junction lanes (option). **Transit**: a rider aboard a vehicle is skipped by the recorder; a walker's transit leg is counted only with the `riders` option (the segment's lanes); only ~5 % of recorded
   pedestrian trips carry a line (`OD_STORE.md` section 8), so rider flows are low-biased. Bus / tram vehicles count per run.
6. Only the classes the recorder decodes (default pedestrian, car, bus, taxi, truck; the recorder's classes setting); trains / ships / aircraft have no road pieces.
7. At most 3,000 curves are drawn (the strongest) and 20,000 pieces tracked; a whole-city, all-trips filter hits both. Ribbons are flat quads at lane height: not occluded correctly under overpasses in every view.
8. One observer on the recorder hook; one overlay, one filter at a time.
9. **Out of scope, documented as future**: a second source for *completed history*: per-day edge counts per OD pair, written by the same hook into the day files (a `(cell key, edge piece) -> n` family, top-K per pair to bound the size), so the overlay could show yesterday's morning peak. It needs a size study
   (150 pieces x 180,000 trips per day is far past the 400,000-cell cap of a day) and is not started.

## 7. Live test checklist (game open, a city loaded, DLL and `CS2Od.mjs` deployed, after the merge of the world tab)

| # | Do | Expect |
|---|---|---|
| 1 | Start, check `Logs/CS2Od.log` | `CS2Od road flow: UI system created (bindings group CS2OdFlow)`; no `road flow` warnings; `Logs/Modding.log` shows no Burst error for `OdFlowRenderSystem.DrawJob` |
| 2 | Open the section (OD panel, world tab) | state OFF, button "Show road flow on the map", no ribbons, `status` binding present (no console errors) |
| 3 | With the OD recorder OFF, press the button | state RECORDER OFF and the button "Switch the OD recorder on"; press it: WAITING, then SHOWING within one cycle (seconds) |
| 4 | Follow the panel; in the OD table set origin type Res high, destination type Commercial, mode Car | after about a second the legend restarts; ribbons appear on the roads those trips use, strongest on the arterials, one ribbon per direction on each carriageway, junction lanes fill the corners (try the junction option) |
| 5 | Zoom out and in | ribbons stay visible far out (wider), thin and neat close up; pause the game: ribbons stay and the legend stays |
| 6 | Window 1, then 6, decay none: watch `Window: n of N cycles, T trips` | the view changes at each recorder cycle, not in between; the window fills one cycle at a time |
| 7 | Time slice: pick a slice that is not the clock's | OUTSIDE SLICE (nothing before), or LAST WINDOW after one has been recorded; no ageing |
| 8 | Own filter: choose a destination zone (Cedar Brook) and mode Pedestrian | sidewalk ribbons on the streets leading into the district |
| 9 | Frame cost: p99 frame time at 3x speed on the big city, overlay off against on with 3,000 curves and an all-trips filter; `od_status.worst_tick_ms` and the section's cost line (`hook_ms_last_cycle`, `render_build_ms`, `merge_step_ms_worst`) | `worst_tick_ms` stays <= 3 (the budget); `hook_ms` and the merge step as in section 5; no visible hitch every 20 s. **If the draw job costs more than ~1 ms, lower "Draw at most"** |
| 10 | Bulldoze a road that carries a ribbon | its ribbon disappears within 150 frames; no error |
| 11 | Look at a bridge, an underpass and a left-hand-traffic map if you have one | ribbons on the deck (not under it) and on the correct side; if they z-fight or float, try `projected` or `y_lift`, and report |
| 12 | Load another save | the window empties (state WAITING), no errors, the overlay stays on or off as left; the recorder resumes with its own reload rules |
| 13 | Riders option with a bus line chosen (`line` filter, mode Pedestrian) | the road the line runs on lights up, low counts (section 6, item 5) |
| 14 | Leave it on for an hour of play | memory stable, no growing `observer_faults` / `render_faults`, state SHOWING |
| 15 | `unresolved_lanes_this_cycle` in the status | small relative to `elements_last_cycle` (parking / connection lanes only); if large, a lane kind is missing |

## 8. How the owner judges correctness

* **Trips in the window against the OD panel.** Set the window to the number of cycles of one time slice (6 for a 2-hour slice at 20 minutes), the slice to that slice, decay "None". When the slice's cycles are done, the section's *trips in the window* (`window.trips_in_view`) must be about the
  OD table's total for the same filters, latest day, same slice (both count unique trips by the recorder's identity; the table dedupes per day, the window per window).
* **A district's inflow equals its trips.** Pick a district with ONE access road (or look at the cordon of a few roads): filter destination zone = that district, origin zone = anything else, mode Car, decay none. The inbound ribbon values on the access roads, added up, equal the OD table's
  trips with that destination zone from other zones, for the same slice and window (a trip entering and leaving twice counts twice). The same for outflow with the origin zone. A district with several access roads: the sum over the cordon.
* **One trip, one ribbon.** Window 1 and a filter that matches a handful of trips (a rare line, a small zone pair, a night slice): every ribbon should be one continuous route from an origin building's street to a destination's, values 1-3.
* **Conservation along a route.** On a road with no side streets, the value is the same on consecutive pieces; at a junction the values of the pieces leaving equal the one arriving (minus trips that end there).
* **Directions.** The two ribbons of a road should differ: a commuter flow is strong in one direction in the morning slice and the other in the evening.
* **Counts are sightings**: compare with the recorder's `coverage` first; for pedestrian-heavy filters expect low counts for short walks.

## 9. Status binding (`CS2OdFlow/status`, JSON)

`state` (`off no_city recorder_off waiting outside_slice frozen showing faulted`), `message`, `version`, `config_version`, `settings` (`enabled window decay max_edges max_curves max_path_elements junctions riders width_m opacity y_lift projected scale_max scale_mode min_value follow`),
`filter_text`, `filter` (the JSON the filter was set from), `filter_error`, `measure`, `recorder_enabled`, `cycle_in_progress`, `clock_slice`, `clock_in_slice`, `window` (`size in_view decay trips_in_view last_cycle_trips last_cycle_slice cycles_skipped_out_of_slice`),
`legend` (`measure min median max total scale_max scale_mode auto_scale pieces drawn stops[{t value color width_m alpha}]`), `cost` (`hook_ms_last_cycle hook_ms_worst_cycle offered_last_cycle matched_last_cycle elements_last_cycle truncated_trips_last_cycle unresolved_lanes_this_cycle
render_build_ms render_build_ms_worst merge_step_ms_worst merge_pending trips_counted trips_deduped pieces_overflow pieces_dropped_weak id_set cycles cycles_aborted observer_faults render_faults`), `last_error`.
Triggers: `SetSettings(json)`, `SetFilter(json)` (a flat object with the keys of the OD reads; `day` and the table options are ignored), `EnableRecorder()`, `RunNow()`, `Clear()`. A bad value never throws: it shows as `last_error` / `filter_error`, and a settings request is applied whole or not at all.

## 10. The road-flow section in the World tab

`ui/src/ui/WorldView.js` pushes `flowSection = { id: "flow", title: "Road flow", order: 50, Component }` onto `worldSections`; `Component` takes `{ st }` (the panel's store state: its `filter` for
follow mode and `catalog.zones` for the zone lists) and optionally `{ flow }`. `FlowSection` is a plain component: `h(FlowSection, { st })`. It is also reachable alone in the browser preview
(`node build.mjs --preview`, then any static server in `ui/`, for example `python -m http.server 5179`, and `http://127.0.0.1:5179/preview/flow.html?state=showing`; states `off recorder_off waiting
outside_slice frozen faulted no_city`). `build.mjs --preview` has a second entry for it; the generated `preview/flow_preview.js` is git-ignored.

## 11. Build and test

```
dotnet build src/CS2Od -c Release -v q -p:LocalModsPath=<scratch>      # never the live Mods folder
dotnet run -c Release --project tests/OdFlow/OdFlow.csproj          # the core: "FLOW OK n" (+ the cost numbers)
python run_tests.py
cd ui && npm ci && npm test && node build.mjs && node build.mjs --preview
```
