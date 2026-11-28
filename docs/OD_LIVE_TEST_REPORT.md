# OD mod live test report (2026-11-28 11:58)

> Record of the first live run, kept verbatim from the research repository (commit af807a2). It was driven by that repository's HTTP bridge and `od_live_test.py`, which are NOT part of this repository (the standalone mod has no HTTP surface); its paths and names are the lab's (`CS2Bridge`). The manual items at the end are the owner checklist; the live checklists of this mod are in `OD_UI.md`, `OD_WORLD.md` and `OD_FLOW.md`.

Driven by `experiments/od_live_test.py` against the running game (frame 21681067). Result counts: INFO 2, MANUAL 12, PASS 39.
Screenshots: `D:\GitHub\cs2-auto-city\data\od_live_test\20261128-115056`.

| id | check | result | detail |
|---|---|---|---|
| 0.1 | bridge answers, city loaded | PASS | frame 21453917, speed 0 |
| 0.2 | simulation read carries the real game clock | PASS | tod 11.935 day 42 offset 8.23 |
| 0.3 | statistics_history: real clock in day/tod | PASS | clock=game tod=11.93 naive=20.16 |
| 0.3 | city_series_snapshot: real clock in day/tod | PASS | clock=game tod=11.93 naive=20.16 |
| 0.3 | access_index: real clock in day/tod | PASS | clock=game tod=11.93 naive=20.16 |
| S1 | log: OD recorder system created | PASS | CS2Od.log / CS2Bridge.log |
| S1b | od_days lists stored days, no io_error | PASS | 8 days, directory C:/Users/amdud/AppData/LocalLow/Colossal Order/Cities Skylines II\ModsData\CS2Bridge\od |
| S2 | cycle covers 16 groups, no errors | PASS | groups 16 ticks 115 ms 290.85 errors 0 |
| S2b | max tick of a settled cycle <= 3 ms | PASS | max_tick_ms 2.63 (worst since start 32.97: the first cycle after a load pays set-up) |
| S2c | summed work of a cycle | INFO | 282.63 ms over 112 ticks |
| S3 | recorder movers vs /state/paths matching (same moment) | PASS | pedestrian 17124/17733, car 2506/2596, taxi 284/284, truck 796/798, bus 183/182; worst deviation 3.5% |
| S4 | typology: unresolved or generic shares (day 48) | PASS | origin 14.5%, destination 0.3%; origin types {'other': 25349, 'res_high': 24512, 'transit_stop': 20628, 'commercial': 18824, 'outside': 16408, 'res_low': 12805} |
| S5 | zones: district names equal the game's, outside present | PASS | kinds {'other': 1, 'district': 14, 'cell': 145, 'outside': 1}; game districts not in the day 0 ([]) |
| S7 | second cycle counts (almost) nothing new (allowing for the frames that passed) | PASS | counted_new 679 of 21773 movers (3.1%, allowed 3.1% for a gap of 306 frames), duplicates 21094 |
| S8 | pedestrian trips with a transit line | PASS | 4.3% of pedestrian trips carry a line (census ~23 %: known gap, see OD_STORE.md 8); 25 line names, not in the transit snapshot: [] |
| S9 | day files: closed days stored, one open day | PASS | 8 days, 5 closed (day rollover seen in the 2026-11-28 multi-day run; retention is covered by the C# test) |
| S12 | memory and disk per day | INFO | dedupe_set 24266, cells 34792, disk {'directory': 'C:/Users/amdud/AppData/LocalLow/Colossal Order/Cities Skylines II\\ModsData\\CS2Bridge\\od', 'days': 8, 'writes': 1, 'last_write_ms': 202, 'last_write_bytes': 191625, 'write_in_flight': False} |
| S13 | paused game: run_now completes one cycle and no second | PASS | cycles 5 -> 6 |
| S16 | od_recorder_set rejects bad class | PASS | POST /action/od_recorder_set -> HTTP 400: {"error":"classes: unknown c |
| S16 | od_recorder_set rejects bad interval | PASS | POST /action/od_recorder_set -> HTTP 400: {"error":"interval_game_minu |
| S16 | od_recorder_set rejects clear without confirm | PASS | POST /action/od_recorder_set -> HTTP 400: {"error":"clear_day deletes  |
| W2 | arcs centre mode draws arcs, rings, no failures | PASS | 20 arcs, 459 segments; rings 13; fetch 21.31 ms build 6.15 ms; failures 0 |
| W2b | arcs status carries the legend data | PASS | modes ['pedestrian', 'car', 'bus'] min 131 max 4786 |
| W6 | arcs all-pairs mode, at most 150 arcs | PASS | 136 arcs, 1962 segments; dropped_by_cap 0 |
| W7 | arcs reject width_pct 900 | PASS | POST /action/od_overlay_set -> HTTP 400: {"error":"od_overlay_set: wid |
| W7 | arcs reject mode circle | PASS | POST /action/od_overlay_set -> HTTP 400: {"error":"od_overlay_set: mod |
| W7 | arcs reject drape wet | PASS | POST /action/od_overlay_set -> HTTP 400: {"error":"od_overlay_set: dra |
| W7b | arcs accept width 50/300 %, opacity 30/100 %, markers off/on, projected/lifted | PASS | settings applied one by one |
| W4 | direction both: partners with flows in both directions exist (arcs bow to opposite sides) | PASS | 9 partner zones in both lists |
| F3 | road flow shows after the recorder cycles fill the window | PASS | The window is filling (4 of 6 cycles).; drawn 1592 pieces |
| F9 | road flow cost lines | PASS | hook last/worst 5.11/12.08 ms, render build 2.31 (worst 2.75), merge step worst 2.27, faults 0/0 |
| F15 | unresolved lanes small against path elements | PASS | unresolved 157 of 1227 elements (12.8%) |
| F9b | recorder worst tick of the last cycle with the flow hook on <= 3 ms | PASS | last 2.69 ms (worst since start 32.97) |
| F16 | overlay action rejects window 99 | PASS | POST /action/od_overlay_set -> HTTP 400: {"error":"od_overlay_set: win |
| F16 | overlay action rejects decay 0.1 | PASS | POST /action/od_overlay_set -> HTTP 400: {"error":"od_overlay_set: dec |
| F16 | overlay action rejects layer roads | PASS | POST /action/od_overlay_set -> HTTP 400: {"error":"od_overlay_set: lay |
| P11 | frame cost: recorder, 150 arcs, road flow (sim fps vs baseline) | PASS | sim frames per wall second at speed 3: baseline 104.1/102.2, recorder 107.1 (104%), +150 arcs 93.3 (90%), +road flow 101.3 (98%); the simulation is the bottleneck here, render cost shows as camera fps (MANUAL: p99 frame time) |
| S10 | save reload: days kept, settings kept, no errors, counting resumes | PASS | enabled True, days 8->8, idle_reason 'cycle in progress', cycles 25, arcs ok |
| F12 | save reload: arcs switch stays as set, no failures | PASS | arcs ok 20 arcs, 459 segments; flow state off |
| L1 | logs: no OD / overlay / Burst errors or warnings | PASS | clean |
| L2 | UI module registered by the game | PASS | Modding.log |
| U1 | Open the panel (button at the top left or Ctrl+Shift+O): all six tabs render, nothing clipped, the filter column scrolls | MANUAL |  |
| U2 | Filters: origin type Res high + destination type Commercial + mode Car: table, spider and radar follow; Swap origin/destination works; Export CSV/JSON writes a file (path shown) | MANUAL |  |
| U3 | World tab: Show arcs / Show road flow switches, mode, centre zone, width and opacity take effect at once | MANUAL |  |
| U4 | Text in the panel does not wrap oddly (the text-node merge is untested in the game) | MANUAL |  |
| U5 | Hotkey Ctrl+Shift+O does not clash with another mod | MANUAL |  |
| W3 | Zoom out and in with arcs on: readable at map zoom, thin at street zoom, nothing draws behind the camera | MANUAL |  |
| W8 | Fly low over a hill under an arc: the arc stays above ground (no clipping or floating); try Projected style over roads and buildings | MANUAL |  |
| W11 | Photo mode / hide UI: note whether the overlays and the legend hide | MANUAL |  |
| F11 | Road flow on a bridge and an underpass: ribbons on the deck, not under it; try projected / y_lift if they z-fight | MANUAL |  |
| F10 | Bulldoze a road that carries a ribbon: its ribbon disappears within about 150 frames, no error (changes the city: scratch only) | MANUAL |  |
| P11b | p99 frame time with 150 arcs / 3,000 road curves on vs off (a frame-time overlay such as the game's own dev UI) | MANUAL |  |
| V1 | Review the screenshots in D:\GitHub\cs2-auto-city\data\od_live_test\20261128-115056: arcs_centre_cedar_brook.png, arcs_all_pairs.png, road_flow_car_res_to_commercial.png, arcs_and_flow_with_legend.png | MANUAL |  |
