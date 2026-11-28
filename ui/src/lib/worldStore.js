// State of the World tab (in-world OD arcs) and the sync that keeps the C# side told about the panel's current filters. Framework free: the host (the game's
// CS2OdWorld bindings, or the preview's stub) is injected, the panel store is only read, so everything here runs under node --test.
import { worldQueries, queriesSignature, parseStatus, clampPct } from "./world.js";

/**
 * host: {
 *   initial: { enabled, mode, widthPct, opacityPct, markers, drape, status(text) },
 *   setEnabled(bool), setMode(text), setWidthPct(int), setOpacityPct(int), setMarkers(bool), setDrape(text), setQueries(spiderText, matrixText), resetGuard(),
 *   on(event, fn) -> off        events: enabled, mode, widthPct, opacityPct, markers, drape (new value), status (text)
 * }
 * panelStore: the OD panel's store (getState().filter, subscribe); optional (null: no sync, a test of the switches only).
 */
export function createWorldStore(host, panelStore, opts = {}) {
  const timers = opts.timers || { set: (f, ms) => setTimeout(f, ms), clear: (t) => clearTimeout(t) };
  const debounceMs = opts.debounceMs ?? 250;
  const listeners = new Set();
  const init = host.initial || {};
  let state = {
    available: true,
    enabled: !!init.enabled,
    mode: init.mode === "pairs" ? "pairs" : "centre",
    widthPct: clampPct(init.widthPct, 25, 400, 100),
    opacityPct: clampPct(init.opacityPct, 10, 100, 80),
    markers: init.markers !== false,
    drape: init.drape === "projected" ? "projected" : "lifted",
    status: parseStatus(init.status),
  };

  function set(patch) {
    state = { ...state, ...patch };
    for (const l of [...listeners]) l(state);
  }

  let lastSig = null;
  let timer = null;
  let pushes = 0;

  function push(force) {
    timer = null;
    if (!panelStore) return;
    const filter = panelStore.getState().filter;
    const q = worldQueries(filter);
    const sig = queriesSignature(q);
    if (!force && sig === lastSig) return;
    lastSig = sig;
    pushes++;
    try {
      host.setQueries(JSON.stringify(q.spider), JSON.stringify(q.matrix));
    } catch (e) {
      /* the arcs simply keep the previous queries */
    }
  }

  function schedule() {
    if (!state.enabled) return; // nothing is read while the arcs are off; switching on pushes at once
    if (timer !== null) timers.clear(timer);
    timer = timers.set(() => push(false), debounceMs);
  }

  const world = {
    getState: () => state,
    subscribe(fn) {
      listeners.add(fn);
      return () => listeners.delete(fn);
    },
    pushCount: () => pushes,

    setEnabled(on) {
      const v = !!on;
      set({ enabled: v });
      if (v) push(true); // the C# side needs the queries before its first read
      host.setEnabled(v);
    },
    setMode(mode) {
      const v = mode === "pairs" ? "pairs" : "centre";
      set({ mode: v });
      host.setMode(v);
      if (state.enabled) push(true);
    },
    setWidthPct(p) {
      const v = clampPct(p, 25, 400, 100);
      set({ widthPct: v });
      host.setWidthPct(v);
    },
    setOpacityPct(p) {
      const v = clampPct(p, 10, 100, 80);
      set({ opacityPct: v });
      host.setOpacityPct(v);
    },
    setMarkers(on) {
      set({ markers: !!on });
      host.setMarkers(!!on);
    },
    setDrape(d) {
      const v = d === "projected" ? "projected" : "lifted";
      set({ drape: v });
      host.setDrape(v);
    },
    resetGuard() {
      host.resetGuard();
    },
    /** Sends the panel's current queries now (the World tab calls it when it opens). */
    syncNow() {
      push(true);
    },
  };

  const offs = [];
  offs.push(host.on("enabled", (v) => set({ enabled: !!v })));
  offs.push(host.on("mode", (v) => set({ mode: v === "pairs" ? "pairs" : "centre" })));
  offs.push(host.on("widthPct", (v) => set({ widthPct: clampPct(v, 25, 400, 100) })));
  offs.push(host.on("opacityPct", (v) => set({ opacityPct: clampPct(v, 10, 100, 80) })));
  offs.push(host.on("markers", (v) => set({ markers: !!v })));
  offs.push(host.on("drape", (v) => set({ drape: v === "projected" ? "projected" : "lifted" })));
  offs.push(host.on("status", (text) => set({ status: parseStatus(text) })));
  if (panelStore) offs.push(panelStore.subscribe(() => schedule()));
  if (state.enabled) schedule(); // restored "on" after a UI reload: tell the C# side what the panel shows now
  world.dispose = () => {
    if (timer !== null) timers.clear(timer);
    offs.forEach((o) => o && o());
  };
  return world;
}
