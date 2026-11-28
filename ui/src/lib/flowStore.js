// The state machine of the road-flow section (framework free, tested with a fake host): the filter source (follow the OD panel's filter, or the section's own copy), the
// debounced filter send, the settings sends, and the latest status the game published. The host is injected:
//
//   host: {
//     initial: { status: string },                  JSON text of the status binding at start
//     setSettings(obj), setFilter(obj),             triggers (SetSettings / SetFilter, JSON text on the wire)
//     enableRecorder(), runNow(), clear(),
//     on("status", fn) -> off                       fn(text) on every change of the status binding
//   }
import { clampSetting, defaultOwn, ownFlowQuery, panelFlowQuery, parseStatus, queryKey, sanitizeOwn, viewStatus } from "./flowModel.js";

export function createFlowStore(host, opts = {}) {
  const timers = opts.timers || { set: (f, ms) => setTimeout(f, ms), clear: (t) => clearTimeout(t) };
  const debounceMs = opts.debounceMs ?? 300;
  const listeners = new Set();
  let state = {
    status: parseStatus(host.initial && host.initial.status),
    mode: "follow", // "follow" the OD panel's filter | "own"
    own: defaultOwn(),
    panelQuery: null, // the OD panel's filter as the overlay's query, as last seen
    sentKey: null, // queryKey of the filter last sent to the game
    error: null, // a refusal of a request made here (never thrown)
  };
  let timer = null;
  let disposed = false;

  const set = (patch) => {
    state = { ...state, ...patch };
    for (const l of [...listeners]) l(state);
  };

  const offStatus = host.on("status", (text) => {
    if (disposed) return;
    const s = parseStatus(text);
    if (s) set({ status: s });
  });

  function currentQuery() {
    if (state.mode === "own") return ownFlowQuery(state.own);
    return state.panelQuery || {};
  }

  /** Sends the current filter now when it differs from the last one sent. Returns true when something was sent. */
  function flush() {
    if (timer !== null) {
      timers.clear(timer);
      timer = null;
    }
    if (disposed) return false;
    const q = currentQuery();
    const key = queryKey(q);
    if (key === state.sentKey) return false;
    host.setFilter(q);
    set({ sentKey: key });
    return true;
  }

  function schedule() {
    if (timer !== null) timers.clear(timer);
    timer = timers.set(() => {
      timer = null;
      flush();
    }, debounceMs);
  }

  const api = {
    getState: () => state,
    view: () => viewStatus(state.status),
    subscribe(fn) {
      listeners.add(fn);
      return () => listeners.delete(fn);
    },

    /** The OD panel's filter changed (or the section mounted): remember it, and send it when the overlay follows the panel. */
    followPanel(panelFilter) {
      const q = panelFlowQuery(panelFilter);
      const changed = queryKey(q) !== queryKey(state.panelQuery || {}) || state.panelQuery === null;
      state = { ...state, panelQuery: q };
      if (changed && state.mode === "follow") {
        set({});
        schedule();
      }
    },

    setMode(mode) {
      if (mode !== "follow" && mode !== "own") return;
      if (mode === state.mode) return;
      set({ mode });
      host.setSettings({ follow: mode === "follow" });
      schedule();
    },

    /** patch of the own filter (same field names as the panel's filter model). */
    setOwn(patch) {
      set({ own: sanitizeOwn({ ...state.own, ...patch }) });
      if (state.mode === "own") schedule();
    },

    /** The master switch. Switching on also makes sure the filter is there before the first cycle. */
    setEnabled(on) {
      if (on) flush();
      host.setSettings({ enabled: !!on });
      if (!on) set({ error: null });
    },

    /** One or more settings (the C# names: window, decay, width_m, opacity, scale_max, scale_mode, min_value, max_curves, junctions, riders, projected). Values are clamped here, validated there. */
    patchSettings(patch) {
      const clean = {};
      for (const [k, v] of Object.entries(patch || {})) clean[k] = clampSetting(k, v);
      host.setSettings(clean);
    },

    enableRecorder() {
      flush();
      host.enableRecorder();
    },
    runNow() {
      host.runNow();
    },
    clear() {
      host.clear();
    },

    /** Called when the section appears: send the filter if the overlay is already on (a UI reload keeps the game side running). */
    onMounted() {
      const s = state.status;
      if (s && s.settings && s.settings.enabled) schedule();
    },

    flush,
    dispose() {
      disposed = true;
      if (timer !== null) timers.clear(timer);
      offStatus && offStatus();
      listeners.clear();
    },
  };
  return api;
}
