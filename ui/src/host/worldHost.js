// The in-game host of the World tab: the bindings of OdWorldUiSystem (C#, group CS2OdWorld) behind the world store's host interface, and a stub for the browser preview.
// Same pattern as gameHost.js: window["cs2/api"].bindValue(group, name, fallback) + subscribe(), trigger(group, name, ...args).
import { WORLD_GROUP } from "../lib/world.js";

/** api: the game's cs2/api module (injected so a test can pass a fake). */
export function createWorldGameHost(api) {
  const bind = (name, fallback) => api.bindValue(WORLD_GROUP, name, fallback);
  const b = {
    enabled: bind("enabled", false),
    mode: bind("mode", "centre"),
    widthPct: bind("widthPct", 100),
    opacityPct: bind("opacityPct", 80),
    markers: bind("markers", true),
    drape: bind("drape", "lifted"),
    status: bind("status", ""),
  };
  const handlers = {};
  const subs = [];
  const emit = (ev, v) => {
    for (const f of handlers[ev] || []) {
      try {
        f(v);
      } catch (e) {
        console.error("[CS2Od world] handler for " + ev + " failed", e);
      }
    }
  };
  const initial = {};
  for (const key of Object.keys(b)) {
    const sub = b[key].subscribe((v) => emit(key, v));
    subs.push(sub);
    initial[key] = sub && sub.value !== undefined ? sub.value : b[key].value;
  }
  const trig = (name, ...args) => api.trigger(WORLD_GROUP, name, ...args);
  return {
    initial,
    setEnabled: (v) => trig("SetEnabled", !!v),
    setMode: (v) => trig("SetMode", String(v)),
    setWidthPct: (v) => trig("SetWidthPct", Math.round(v)),
    setOpacityPct: (v) => trig("SetOpacityPct", Math.round(v)),
    setMarkers: (v) => trig("SetMarkers", !!v),
    setDrape: (v) => trig("SetDrape", String(v)),
    setQueries: (spider, matrix) => trig("SetQueries", spider, matrix),
    resetGuard: () => trig("ResetGuard"),
    on(event, fn) {
      (handlers[event] = handlers[event] || []).push(fn);
      return () => {
        handlers[event] = (handlers[event] || []).filter((f) => f !== fn);
      };
    },
    dispose() {
      for (const s of subs) {
        try {
          s && s.dispose && s.dispose();
        } catch (e) {
          /* ignore */
        }
      }
    },
  };
}

/** Browser preview: no game behind it, the switches just echo and the status says so. */
export function createWorldPreviewHost() {
  const handlers = {};
  const emit = (ev, v) => (handlers[ev] || []).forEach((f) => f(v));
  const status = (state, message) => JSON.stringify({ state, message, mode: "centre", arcs: 0, segments: 0, rings: 0, fetch_ms: 0, build_ms: 0 });
  return {
    initial: { enabled: false, mode: "centre", widthPct: 100, opacityPct: 80, markers: true, drape: "lifted", status: status("off", "") },
    setEnabled(v) {
      emit("enabled", v);
      emit("status", status(v ? "demo" : "off", v ? "preview: there is no game to draw into" : ""));
    },
    setMode: (v) => emit("mode", v),
    setWidthPct: (v) => emit("widthPct", v),
    setOpacityPct: (v) => emit("opacityPct", v),
    setMarkers: (v) => emit("markers", v),
    setDrape: (v) => emit("drape", v),
    setQueries() {},
    resetGuard() {},
    on(event, fn) {
      (handlers[event] = handlers[event] || []).push(fn);
      return () => {
        handlers[event] = (handlers[event] || []).filter((f) => f !== fn);
      };
    },
  };
}
