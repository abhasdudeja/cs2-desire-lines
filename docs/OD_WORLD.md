# OD desire lines in the city (zone-to-zone arcs, "level 1")

> Origin: this document was written in the research repository this mod was extracted from (commit af807a2, tag `od-fork-point`). Paths, names and commands are updated for this repository; where a passage still talks about the lab (its HTTP bridge, Python tools or saves) it is kept as history and is marked as such.

Written 2026-11-28 with the game closed. The C# compiles (`dotnet build src/CS2Od -c Release`, 0 errors), the game-free core passes its self test (`tests/OdWorld`, 266 checks),
the JS tests pass (53, 13 of them new) and the bundle builds. When this was written nothing had drawn a pixel in the game; section 4 lists what was unverified, `OD_LIVE_TEST_REPORT.md` the first live run, and section 8 is the live test.

The OD panel (`OD_UI.md`) shows origin-destination flows in a window. This adds a **World** tab to that panel with a switch that draws the panel's CURRENT view as desire lines on the
3D map: an arc from the centre zone's centroid to each partner zone's centroid (mode "centre zone", the panel's spider read) or from every origin to every destination of the
largest pairs under the panel's filters (mode "all pairs", the panel's matrix read). Width follows the trips, colour the dominant mode (the panel's palette), opacity the share,
the two directions of a pair bow to opposite sides, an arrowhead and a thicker last segment mark the destination, and a ring at each zone centroid is sized by the zone's total.
**Off by default; while off nothing is read and nothing is drawn.**

## 1. Files

| Part | Path | Notes |
|---|---|---|
| Value types, settings | `src/CS2Od/World/OdWorldTypes.cs` | `V3`, `Bez`, `Rgba`, the mode palette (same hex as `MODE_COLORS` in `format.js`, a node test compares), `OdWorldSettings` (switches + tuning knobs), scene and arc types. Game-free. |
| Scene parser | `OdWorldScene.cs` | `OdArcSceneParser.FromSpider / FromMatrix`: the real `od_spider` / `od_matrix` bodies to zone nodes and directed flows (class-split matrix rows are summed per ordered pair, the largest class is the pair's mode). Never throws. Game-free. |
| Geometry core | `OdWorldGeometry.cs` | `Build` (cap 150 arcs, bow, segments, terrain heights, rings; cached), `Emit` (width, opacity, zoom, culling, budget, arrowheads, to an `IOdOverlaySink`), `OdFailureGuard`. Game-free. |
| Controller + holder | `OdWorldController.cs` | `OdWorldHolder.Controller`: settings, the panel's pushed queries, refresh policy (read every 8 s or at once on a change), states, status JSON. Game-free. |
| Rendering system | `OdWorldArcSystem.cs` | `OdWorldArcSystem : GameSystemBase` (partial) at `SystemUpdatePhase.Rendering`, ordered before the game's `OverlayRenderSystem`; the `OverlaySink` adapter; `OdWorldDataSource`. The only file with overlay / terrain / camera calls. |
| UI system | `OdWorldUiSystem.cs` | `UISystemBase`, bindings group `CS2OdWorld` (section 3). |
| Registration | `OdWorldRegistration.cs`, registration in `Mod.cs` | each step in try / catch: a failure costs the arcs, never the mod. `OdUiSystem.DemoForced` is a 1-line getter the arcs read. |
| Front end | `ui/src/ui/WorldView.js` (tab, `ArcsSection`, `worldSections`), `src/lib/world.js` (queries, status texts), `src/lib/worldStore.js` (state + sync), `src/host/worldHost.js` (game bindings + preview stub) | hooks in `App.js` (3 one-liners), `filters.js` (`VIEWS`), `index.js`, `preview.js`, all inside `WORLD` markers |
| Tests | `tests/OdWorld/` (game-free C#), `tests/test_od_world.py` (runs it + static layout / API checks), `ui/test/world.test.js` | |

## 2. How it works

```
 panel store (filters)  --worldQueries()-->  worldStore  --trigger SetQueries(spiderJson, matrixJson)-->  OdWorldUiSystem --> OdWorldHolder.Controller
                                                                                                                                    |
 every frame (Rendering phase, before OverlayRenderSystem):  OdWorldArcSystem.OnUpdate                                              |
     Controller.Tick(now, real OD data, terrain sampler)  <--------------------------------------------------------------------------+
        |  every 8 s or when the queries / mode change:  IOdUiData.Spider(query) or .Matrix(query)  (the same code as the panel)
        |  -> OdArcSceneParser -> OdWorldGeometry.Build (terrain sampled; cached; rebuilt after 30 s for terraforming)
        v
     OdWorldGeometry.Emit(set, settings, camera, OverlaySink)  ->  OverlayRenderSystem.Buffer.DrawCurve / DrawLine / DrawCircle (main thread, written every frame)
```

* **The panel's view, not a copy of it.** `worldStore.js` subscribes to the panel's store and, while the arcs are ON, pushes `worldQueries(filter)` (debounced 250 ms, only real changes):
  the panel's own `toQuery(f, "spider")` (radar off) and `toQuery(f, "matrix")` (no extra dimensions, intra-zone off, top 150). So filters (days, time slices, modes, purposes, typologies,
  line, minimum trips, direction, partner count, centre zone) apply to the arcs exactly as to the table and spider; there is no second filter or query implementation. The panel does not
  have to show the World tab: the arcs follow the filters from whichever tab you are on. The queries are kept in C# statics, so a UI reload loses nothing.
* **The reads** go through `IOdUiData` of the real source (`OdUiDataReal`), i.e. `OdService.Spider / Matrix`, on the main thread, at most every 8 s (the recorder keeps adding trips) or
  immediately after a change. The demo city is never drawn (its coordinates are not the player's map): the status says so.
* **Geometry.** Each flow is a cubic Bezier from centroid to centroid bulging sideways by 16 % of its length (min 14 m, max 30 % of the length) to the RIGHT of the travel direction, so
  A to B and B to A sit on opposite sides. The cubic is cut into 4..24 exact sub-curves (de Casteljau, 80-200 m long depending on the number of arcs) and each sub-curve's four control
  points get `terrain height + 3 m + arch` (arch = sin-shaped, 1.5 % of the length, max 40 m, so long arcs clear hills). Neighbouring segments share their joint height.
* **Width / opacity / colour.** `width = clamp(maxWidth * value/maxValue, minWidth, maxWidth) * widthScale` (3..28 m before the scale), multiplied per segment by the camera-distance zoom
  `clamp(distance / 500 m, 1, 10)` so lines keep a constant on-screen width from the whole-map view. Opacity = the opacity setting scaled from 35 % (smallest flow) to 100 % (largest) by
  `sqrt(value/maxValue)`. Colour = the panel's mode colour of the pair's dominant mode.
* **Arrowhead.** Two barbs (about 30 degrees) back from the destination tip along the arc's tangent, plus the last segment drawn 1.35 x wider; the first segment has a rounded start cap.
* **Level of detail and culling.** At most `min(MaxCurves, 150)` arcs (largest flows first), a budget of 2400 segments per frame (arcs are dropped from the small end), segment length grows with the
  number of arcs, "projected" style uses 1.5 x longer segments, segments behind the camera (outside a 154-degree cone around its forward axis, widened by the segment's bounding sphere) or
  beyond 16 km are not emitted.
* **Safety.** The whole frame body is in try / catch; `OdFailureGuard` counts failures: 5 in a row or 20 in total switch the feature off (`Settings.Enabled = false`, state `disabled`, the
  reason is shown in the World tab with a "Reset error guard" button), so a bad overlay can never break the frame. The system returns before touching anything while the switch is off, outside
  `GameMode.Game`, or while a game is loading. It is read-only towards the game (a test greps the source for write APIs and for any port).

## 3. Bindings (group `CS2OdWorld`)

| Name | Direction | Type | Meaning |
|---|---|---|---|
| `enabled` | C# to JS | bool | arcs on / off (default off; the guard can flip it) |
| `mode` | C# to JS | string | `centre` or `pairs` |
| `widthPct`, `opacityPct` | C# to JS | int | 25..400 and 10..100 |
| `markers` | C# to JS | bool | rings at the zone centres |
| `drape` | C# to JS | string | `lifted` (absolute curves at sampled terrain height) or `projected` (the game's decal style) |
| `status` | C# to JS | string | JSON `{state: off/waiting/ok/empty/error/demo/disabled, message, mode, centre, arcs, segments, rings, dropped_by_cap, fetch_ms, build_ms, fetches, builds, failures, disabled, last_failure}` |
| `SetEnabled(bool)`, `SetMode(string)`, `SetWidthPct(int)`, `SetOpacityPct(int)`, `SetMarkers(bool)`, `SetDrape(string)`, `ResetGuard()` | JS to C# | trigger | every value is clamped by `OdWorldSettings.Sanitize` |
| `SetQueries(string spiderJson, string matrixJson)` | JS to C# | trigger | the panel's current queries (flat objects, the keys of the OD reads) |

## 4. API facts: verified vs not

**Verified (read, not guessed):**

| Fact | Source |
|---|---|
| `OverlayRenderSystem.GetBuffer(out JobHandle dependencies)` returns a `Buffer` struct over persistent `NativeList`s; `AddBufferWriter(JobHandle)` | decompiled game: `(decompiled game) Game.Rendering/OverlayRenderSystem.cs` (`GetBuffer` ~line 602, `AddBufferWriter` ~635) |
| `Buffer.DrawCurve(Color, Bezier4x3, float width)`, `DrawCurve(Color, Bezier4x3, float, float2 roundness)`, `DrawCurve(Color outline, Color fill, float outlineWidth, StyleFlags, Bezier4x3, float, float2)`, `DrawLine(Color, Line3.Segment, float, bool cameraFacing = false)`, `DrawCircle(Color outline, Color fill, float outlineWidth, StyleFlags, float2 direction, float3 position, float diameter)`, `DrawDashedCurve`, `DrawCustomMesh(..., CustomMeshType.Arrow ...)`; `StyleFlags { Grid, Projected, DepthFadeBelow }` | same file, `struct Buffer` |
| The curve lists are **cleared every frame** in `OnUpdate` (after uploading), so a writer must write every frame; `OnUpdate` first completes `m_BufferWriters` | same file, `OnUpdate` |
| A non-projected curve is a quad in 3D at the control points' own heights; a `Projected` one is a depth box over `heightScaleOffset` (drapes on whatever is below) | same file, `FitQuad` / `FitBox`, `GetBuffer` (`positionY`, `scaleY`) |
| `OverlayRenderSystem` runs at `SystemUpdatePhase.Rendering`; `UpdateSystem.UpdateBefore<System, Other>(phase)` registers System before Other | `(decompiled game) Game.Common/SystemOrder.cs` line 688; `Game/UpdateSystem.cs` lines 173-176 |
| Installed mods draw exactly this way: `UpdateAt<...>((SystemUpdatePhase)14)` (14 = Rendering), `GetBuffer(ref JobHandle)`, jobs holding the Buffer, `DrawCurve(color, bezier, width, new float2(0f, 1f))`, `DrawLine`, `DrawCircle`, `AddBufferWriter`, width scaled by `CameraUpdateSystem.zoom`, camera from `activeCamera` or `Camera.main` | BetterTransitView 1.x decompiled with ilspycmd from `.cache/Mods/pdx_mods/139595_14/BetterTransitView.dll` (`SimpleOverlayRendererSystem`, `RenderTransitLineOverlayJob`, `Mod.OnLoad`); NetworkTools: `data/modrefs/network_tools` (`NT_ToolOverlayRenderSystem`, `NetworkToolsMod.cs`) |
| Main-thread drawing: LineTool calls `GetOrCreateSystemManaged<OverlayRenderSystem>().GetBuffer(ref h)` and draws `DrawCircle(color, fill, 0.3f, 0, float2(0,1), pos, 16f)` (a ring: outline width + fill), `DrawLine(color, Segment, width, false)`, `DrawCurve(color, curve, width)` from its own `OnUpdate` | LineTool decompiled with ilspycmd from `.cache/Mods/pdx_mods/75816_39/LineTool.dll` (`LineToolSystem`, `LineBase`, `ElbowBase`) |
| Roundness `float2` is (start, end) cap: the game draws a curve's two halves with `(1,0)` and `(0,1)` | `GuideLinesSystem.cs` lines 675-676 (reading; the exact look is unverified) |
| `new Bezier4x3(a, b, c, d)` and `new Line3.Segment(a, b)` | `LaneSystem.cs`, `BuildingLotRenderSystem.cs` |
| `TerrainSystem.GetHeightData(bool waitForPending)`, `TerrainUtils.SampleHeight(ref TerrainHeightData, float3)` returns the world height; `TerrainHeightData.isCreated` | `(decompiled game) Game.Simulation/TerrainSystem.cs` ~2608, `TerrainUtils.cs` 81; already used by this mod (`BridgeSystem.BatchC3.cs`, `BridgeSystem.DistrictCreate.cs`) |
| The Unity.Entities source generator needs system classes to be `partial` (CS0101 otherwise) | observed in this build |
| `ValueBinding<int/bool/string>`, `TriggerBinding`, `TriggerBinding<bool/int/string>`, `TriggerBinding<string,string>` compile and are the types `OdUiSystem` and other mods use | build + `OdUiSystem.cs` |
| Zone x / z from the OD reads are map metres (x east, z north), i.e. world x / z | `OD_STORE.md` section 4b (`centre.x/z`, `bearing_deg`) |

**Not verified (needs the game):**

1. That the `Rendering`-phase system runs before `OverlayRenderSystem` in the same frame (if not, the arcs lag one frame, which is invisible; the registration falls back to a plain `UpdateAt`).
2. How a 2-3 km curve looks in `Projected` style (a single `FitBox` for a long oriented box) and how the rounded-end flags look; whether `Lifted` segments of 80-200 m hug hills well enough (3 m offset).
3. Whether the ring (`DrawCircle` with a faint fill and an outline width of 4.5 % of the diameter) reads as a ring, and its colour in the lit scene (the overlay shader may tone-map).
4. Writing the `Buffer` on the main thread is what the installed LineTool does every frame (`GetBuffer`, then `DrawCircle` / `DrawLine` / `DrawCurve` from its tool `OnUpdate`; decompiled from `pdx_mods/75816_39/LineTool.dll`), but that mod never completes the writers' handle first and we do (`writers.Complete()`), so it is the safer variant; still untested here. If a safety exception shows up, the guard switches the arcs off after 5 frames and says why.
5. `OverlayRenderSystem` hides overlays while `RenderingSystem.hideOverlay` is set (photo mode UI hidden); not tested.
6. Cost: the OD read (`fetch_ms`, shown in the tab) on a large store, and the per-frame emit cost at 2400 segments.
7. The width / zoom constants (3-28 m at 500 m, up to x10) are guesses for readability at city and map zoom.

## 5. Tuning knobs (`OdWorldSettings`, code constants; the owner-facing ones are in the World tab)

| Knob | Default | Effect |
|---|---|---|
| `WidthPct` (tab) | 100 | 25..400 % of the width below |
| `OpacityPct` (tab) | 80 | 10..100 |
| `Markers` (tab), `Drape` (tab: Lifted / Projected), `Mode` (tab) | on, lifted, centre | |
| `MaxCurves` | 150 | arcs; hard cap 150 (`OdWorldLimits.HardCapCurves`) |
| `MaxSegmentsDrawn` | 2400 | per-frame segment budget, small arcs are dropped first |
| `MinWidthM`, `MaxWidthM` | 3, 28 | width of the smallest / largest flow at the reference distance |
| `MinOpacityFactor` | 0.35 | the smallest flow's share of the opacity setting |
| `BowFraction`, `MinBowM`, `MaxBowFraction` | 0.16, 14 m, 0.30 | sideways bulge |
| `HeightOffsetM`, `ArchFraction`, `ArchMaxM` | 3 m, 0.015, 40 m | lift above the terrain |
| `MinArcLengthM` | 40 | shorter pairs are not drawn |
| `RefDistanceM`, `ZoomMax` | 500 m, 10 | constant-screen-width scaling |
| `MaxViewDistanceM`, `CullCosAngle` | 16000 m, 0.22 | view culling |
| `RingMinM`, `RingMaxM` | 60, 220 m | marker diameters |
| `RefreshSeconds`, `TerrainRefreshSeconds` | 8, 30 | OD re-read and height resample |
| `OdFailureGuard.MaxConsecutive / MaxTotal` | 5 / 20 | self switch-off |

## 6. Performance budget

* Switch off: one boolean test per frame in the rendering system, one version compare per frame in the UI system.
* Switch on, steady state: `Emit` loops over at most 150 arcs x 24 segments (typically 20-60 arcs, 100-800 segments) and calls `DrawCurve` per segment plus 2 `DrawLine` per arc and one `DrawCircle`
  per ring; target well under 1 ms per frame on the main thread, hard bound 2400 curves + 300 lines + 150 rings.
* Every 8 s: one OD read (`Spider` with radar off, or `Matrix` top 150), the same code as the panel's reads (the panel shows its `ms`; the tab shows `read` and `build` ms) and one `Build`
  (up to 150 x 24 x 4 = 14,400 terrain samples, a few ms).
* The status binding changes only when the controller's status version changes (not every frame).

## 7. Tests

```
dotnet run -c Release --project tests/OdWorld/OdWorld.csproj     # ODWORLD OK 266: Bezier split, bow sides, cap, LOD, heights, width, opacity, zoom, culling, emit budget, parser on the OD module's real replies, controller states and refresh timing, guard
python -m unittest tests.test_od_world                              # the above + layout / API-surface / read-only / wiring checks
cd ui && npm test                                            # world.test.js: queries, store sync, host triggers vs the C# names, rendered tab, worldSections
dotnet build src/CS2Od -c Release -v q -p:LocalModsPath=<scratch>      # the DLL (never the live Mods folder)
```

## 8. LIVE TEST CHECKLIST (game open, a city loaded, recorder on with at least one recorded day)

Build: `npm run build` in `ui`, then `dotnet build src/CS2Od -c Release` (deploys), restart the game, load the city. `Logs/CS2Od.log` must show
`CS2Od world arcs: UI system created (bindings group CS2OdWorld)` and `... rendering system created`.

| # | Do | Expect |
|---|---|---|
| 1 | Open the OD panel, click the new **World** tab | switch "Show arcs in the city", status "Off", mode / centre / width / opacity controls |
| 2 | Pick a centre zone (a big district), click **Show arcs in the city** | status "Drawing: N arcs"; arcs run from that district's centre to its partners, coloured by mode, thicker for bigger flows, arrowheads at the destinations, ring markers at the centres |
| 3 | Zoom the camera all the way out and back in | lines stay readable at the map zoom, thin at street zoom; none pop in and out badly; nothing draws behind the camera |
| 4 | Direction Out / In / Both | with Both, A to B and B to A sit on opposite sides of the straight line |
| 5 | Change a filter on the left (mode = Bus, a time slice, a purpose) while on the World tab and on the Table tab | arcs follow within a second or two (the OD read runs at once on a change) |
| 6 | Mode "All pairs" | up to 150 arcs for the largest pairs; status shows the count and "smaller flows left out" |
| 7 | Width 50 % / 300 %, opacity 30 % / 100 %, rings off, style Projected | each takes effect at once; note how Projected looks on hills / over roads and buildings |
| 8 | Fly low over a hill under an arc | the arc stays above the ground (3 m + arch); report any clipping or floating |
| 9 | Toggle the arcs off, then on again; close the panel | off: nothing drawn and nothing read (status Off); closing the panel keeps the arcs |
| 10 | Frame time with 150 arcs on | compare fps with the arcs off; the tab shows read / build ms |
| 11 | Photo mode / hide UI | note whether the arcs hide with the other overlays |
| 12 | "Demo data" (advanced option) on in Options | status "Needs recorded data", nothing drawn |
| 13 | Load another save | the arcs switch stays as set, redraws after the first read |

If nothing is drawn although the status says "Drawing": look at `Logs/CS2Od.log` for `OD world arcs` warnings (the guard logs the exception that switched it off); unverified items 1, 2 and 4 in section 4 are the
likely causes. If the status says "Switched off after repeated errors", the last exception is in the log and in the status JSON (`last_failure`).
