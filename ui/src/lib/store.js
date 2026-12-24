// The panel's state machine: filters, the latest answer of every read, one request in flight per binding, stale answers dropped. Framework free: React only
// subscribes to it. The host (the game's bindings, or the browser preview's fetch) is injected, so everything here runs under node --test.
import { cloneFilter, fillCompareDays, newFilter, sanitizeFilter, toQuery, VIEWS } from "./filters.js";
import { zoneCatalog, lineNames } from "./aggregate.js";
import { t } from "./i18n.js";

/**
 * host: {
 *   initial: { open, source, state },
 *   request(seq, kind, query)            kind: days | cities | matrix | spider | compare | status | recorder; query: flat object (the HTTP parameters)
 *   exportFile(seq, kind, stem, content) kind: csv | json
 *   setOpen(open), saveState(text), setDemo(on),
 *   on(event, fn) -> off                 events: reply(envelope {seq,kind,ms,source,body}), export(envelope), open(bool), source(string), city(string: the loaded city + timeline, changes on a load)
 * }
 */
export function createStore(host, opts = {}) {
  const timers = opts.timers || { set: (f, ms) => setTimeout(f, ms), clear: (t) => clearTimeout(t) };
  const debounceMs = opts.debounceMs ?? 220;
  const timeoutMs = opts.timeoutMs ?? 12000;
  let seqCounter = opts.seqStart || 0;
  const listeners = new Set();

  const empty = () => ({ loading: false, error: null, body: null, ms: null, seq: 0, purpose: "" });
  let state = {
    filter: restore(host.initial && host.initial.state),
    open: !!(host.initial && host.initial.open),
    source: (host.initial && host.initial.source) || "synthetic",
    days: empty(),
    cities: empty(),
    matrix: empty(),
    spider: empty(),
    compare: empty(),
    status: empty(),
    recorder: empty(),
    catalog: { zones: [], lines: [], loaded: false },
    exports: [],
    lastExport: null,
    sort: { table: { col: "value", dir: "desc" }, compare: { col: "delta", dir: "desc" } },
    queries: { matrix: null, spider: null, compare: null },
  };

  function restore(text) {
    if (!text) return newFilter();
    try {
      const o = JSON.parse(text);
      return sanitizeFilter(o && o.filter ? o.filter : o);
    } catch (e) {
      return newFilter();
    }
  }

  function set(patch) {
    state = { ...state, ...patch };
    for (const l of [...listeners]) l(state);
  }

  let lastDaysKey = null;
  let lastCity = host.initial && typeof host.initial.city === "string" ? host.initial.city : null;
  const lanes = {};
  const laneFor = (kind) => (lanes[kind] || (lanes[kind] = { inflight: null, queue: [], timer: null }));

  // ---------------------------------------------------------------------------------------------- requests
  // slot: the state key the answer goes to (matrix, spider, ...); purpose "catalog" answers go to state.catalog instead of state.matrix
  function send(kind, purpose, query) {
    const lane = laneFor(kind);
    if (lane.inflight) {
      // one waiting request per purpose, the newest wins; a catalog request is always served before the rest
      lane.queue = lane.queue.filter((q) => q.purpose !== purpose);
      if (purpose === "catalog") lane.queue.unshift({ purpose, query });
      else lane.queue.push({ purpose, query });
      return;
    }
    const seq = ++seqCounter;
    lane.inflight = { seq, purpose };
    lane.timer = timers.set(() => {
      if (lane.inflight && lane.inflight.seq === seq) {
        lane.inflight = null;
        slotFail(kind, purpose, t("Error.Timeout", { SECONDS: String(Math.round(timeoutMs / 1000)) }));
        flush(kind);
      }
    }, timeoutMs);
    if (purpose !== "catalog" && purpose !== "lines") set({ [slotOf(kind)]: { ...state[slotOf(kind)], loading: true, seq, purpose }, queries: { ...state.queries, [kind]: query } });
    try {
      host.request(seq, kind, query);
    } catch (e) {
      lane.inflight = null;
      timers.clear(lane.timer);
      slotFail(kind, purpose, t("Error.RequestFailed", { MESSAGE: String(e && e.message ? e.message : e) }));
    }
  }

  const slotOf = (kind) => kind;

  function slotFail(kind, purpose, message) {
    if (purpose === "catalog" || purpose === "lines") return;
    set({ [kind]: { ...state[kind], loading: false, error: message } });
  }

  function flush(kind) {
    const lane = laneFor(kind);
    if (lane.queue.length && !lane.inflight) {
      const q = lane.queue.shift();
      send(kind, q.purpose, q.query);
    }
  }

  function onReply(env) {
    if (!env || typeof env !== "object") return;
    const kind = env.kind;
    const lane = laneFor(kind);
    if (!lane.inflight || lane.inflight.seq !== env.seq) return; // stale or foreign
    const purpose = lane.inflight.purpose;
    lane.inflight = null;
    timers.clear(lane.timer);
    const body = env.body;
    const err = body && typeof body === "object" && typeof body.error === "string" ? body.error : null;
    if (purpose === "catalog") {
      if (!err) set({ catalog: { ...state.catalog, zones: zoneCatalog(body), loaded: true }, source: env.source || state.source });
      afterCatalog();
      send("matrix", "lines", { day: "all", top: 400, by: ["line"] });
    } else if (purpose === "lines") {
      if (!err) set({ catalog: { ...state.catalog, lines: lineNames(body) } });
    } else {
      set({ [kind]: { loading: false, error: err, body: err ? null : body, ms: env.ms, seq: env.seq, purpose }, source: env.source || state.source });
      if (!err) afterReply(kind);
    }
    flush(kind);
  }

  function afterReply(kind) {
    if (kind === "recorder") refreshActive();
    if (kind === "days") {
      const nums = daysOf(state.days.body);
      const f = fillCompareDays(state.filter, state.days.body && Array.isArray(state.days.body.days) ? state.days.body.days : nums);
      if (f.cmpA.from !== state.filter.cmpA.from) set({ filter: f });
      // the zone and line catalog is read again only when the list of recorded days changed (the status tab re-reads the days every few seconds)
      const key = nums.join(",");
      if (key !== lastDaysKey || !state.catalog.loaded) {
        lastDaysKey = key;
        requestCatalog();
      }
    }
    if (kind === "matrix" && !state.catalog.loaded && state.matrix.purpose === "table") {
      // the table's own answer lists zones too; use it until the full catalog arrives
      const z = zoneCatalog(state.matrix.body);
      if (z.length) set({ catalog: { ...state.catalog, zones: z, loaded: false } });
    }
  }

  function afterCatalog() {
    const names = state.catalog.zones.map((z) => z.zone);
    if (!state.filter.centre || !names.includes(state.filter.centre)) {
      const best = [...state.catalog.zones].sort((a, b) => b.out + b.in - (a.out + a.in))[0];
      if (best) {
        const f = cloneFilter(state.filter);
        f.centre = best.zone;
        set({ filter: f });
      }
    }
    refreshActive();
  }

  function daysOf(body) {
    return body && Array.isArray(body.days) ? body.days.map((d) => d.day).filter((d) => Number.isFinite(d)) : [];
  }

  function requestCatalog() {
    send("matrix", "catalog", { day: "all", top: 1, by: ["class"] });
  }

  // ---------------------------------------------------------------------------------------------- actions
  function refreshActive() {
    const f = state.filter;
    switch (f.view) {
      case "table":
        send("matrix", "table", toQuery(f, "matrix"));
        break;
      case "spider":
        if (f.centre) send("spider", "spider", toQuery(f, "spider", { radar: "centre" }));
        break;
      case "grid":
        // the zone grid reads the OD table's matrix with every row (the server's cap is 5000), then draws a small map per zone
        send("matrix", "grid", toQuery(f, "matrix", { top: 5000 }));
        break;
      case "radar":
        if (f.centre) send("spider", "radar", toQuery(f, "spider", { radar: "centre" }));
        break;
      case "compare":
        send("compare", "compare", toQuery(f, "compare"));
        break;
      case "recorder":
        send("status", "status", {});
        send("days", "days", {});
        send("cities", "cities", {});
        break;
      default:
        break;
    }
  }

  let debounce = null;
  function scheduleRefresh() {
    if (debounce !== null) timers.clear(debounce);
    debounce = timers.set(() => {
      debounce = null;
      refreshActive();
    }, debounceMs);
  }

  let persistTimer = null;
  function persist() {
    if (persistTimer !== null) timers.clear(persistTimer);
    persistTimer = timers.set(() => {
      persistTimer = null;
      try {
        host.saveState(JSON.stringify({ v: 1, filter: state.filter }));
      } catch (e) {
        /* the filters just are not remembered across a UI reload */
      }
    }, 500);
  }

  const store = {
    getState: () => state,
    subscribe(fn) {
      listeners.add(fn);
      return () => listeners.delete(fn);
    },

    /** Applies a partial filter and refreshes the active view after a short pause (so typing a number does not fire a read per key). */
    setFilter(patch) {
      const f = { ...cloneFilter(state.filter), ...patch };
      // one district in the either-end filter is also the centre: another centre would only show the trips between the two
      if (patch.anyZones && patch.anyZones.length === 1) f.centre = patch.anyZones[0];
      set({ filter: sanitizeFilter(f) });
      persist();
      scheduleRefresh();
    },

    resetFilter() {
      const keep = state.filter;
      const f = newFilter();
      f.view = keep.view;
      f.centre = keep.centre;
      f.cmpA = keep.cmpA;
      set({ filter: f });
      persist();
      scheduleRefresh();
    },

    setView(view) {
      if (!VIEWS.includes(view)) return;
      set({ filter: { ...state.filter, view } });
      persist();
      refreshActive();
    },

    setCentre(zone, view) {
      const f = cloneFilter(state.filter);
      f.centre = zone;
      if (f.anyZones.length === 1) f.anyZones = [zone]; // and the filter moves with the centre, so the road flow follows too
      if (view) f.view = view;
      set({ filter: f });
      persist();
      refreshActive();
    },

    setSort(which, col) {
      const cur = state.sort[which];
      const dir = cur.col === col ? (cur.dir === "desc" ? "asc" : "desc") : col === "origin" || col === "destination" || col === "dominant" ? "asc" : "desc";
      set({ sort: { ...state.sort, [which]: { col, dir } } });
    },

    refresh: () => refreshActive(),

    /** Called when the panel opens: loads the days and the zone catalog (once), then the active view. */
    onOpened() {
      if (!state.days.body && !state.days.loading) send("days", "days", {});
      else if (!state.catalog.loaded) requestCatalog();
      else refreshActive();
    },

    setOpen(open) {
      host.setOpen(open);
      set({ open });
      if (open) store.onOpened();
    },

    setRecorder(request) {
      send("recorder", "recorder", request);
    },

    setDemo(on) {
      host.setDemo(on);
    },

    /** Source changed (demo toggled, module started): everything is stale. */
    resetData() {
      lastDaysKey = null;
      set({ days: empty(), cities: empty(), matrix: empty(), spider: empty(), compare: empty(), status: empty(), catalog: { zones: [], lines: [], loaded: false } });
      if (state.open) store.onOpened();
    },

    exportFile(kind, stem, content) {
      const seq = ++seqCounter;
      set({ lastExport: { pending: true, kind, seq } });
      try {
        host.exportFile(seq, kind, stem, content);
      } catch (e) {
        set({ lastExport: { ok: false, error: String(e && e.message ? e.message : e), kind } });
      }
      return seq;
    },
  };

  // wire the host
  const offs = [];
  offs.push(host.on("reply", onReply));
  offs.push(
    host.on("export", (env) => {
      const b = env && env.body ? env.body : {};
      const rec = { ...b, kind: b.kind || "", at: Date.now() };
      set({ lastExport: rec, exports: b.ok ? [rec, ...state.exports].slice(0, 12) : state.exports });
    }),
  );
  offs.push(host.on("open", (open) => {
    if (open !== state.open) {
      set({ open });
      if (open) store.onOpened();
    }
  }));
  offs.push(host.on("source", (src) => {
    if (src && src !== state.source) {
      set({ source: src });
      store.resetData();
    }
  }));
  // another city (or timeline) was loaded: everything held is stale, read again when the panel is open
  offs.push(host.on("city", (key) => {
    if (typeof key !== "string" || key === lastCity) return;
    const known = lastCity !== null;
    lastCity = key;
    if (known) store.resetData();
  }));
  store.dispose = () => offs.forEach((o) => o && o());
  return store;
}
