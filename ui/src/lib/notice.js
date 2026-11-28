// The first-run notice's state machine (framework free, tested with a fake host): is the notice still to be shown, and what numbers does it quote.
// The host (the game's bindings of OdNoticeUiSystem, or the browser preview's stub) is injected.

export const NOTICE_GROUP = "CS2OdNotice";

/** What the banner says, as plain data (the component only draws it; a test checks the facts). info: { enabled, interval_min, budget_ms, folder } from the C# side. */
export function noticeFacts(info) {
  const i = info && typeof info === "object" ? info : {};
  const interval = Number.isFinite(i.interval_min) && i.interval_min > 0 ? Math.round(i.interval_min) : 20;
  const budget = Number.isFinite(i.budget_ms) && i.budget_ms > 0 ? Math.round(i.budget_ms * 10) / 10 : 2;
  return {
    enabled: i.enabled !== false,
    interval,
    budget,
    folder: typeof i.folder === "string" ? i.folder : "",
  };
}

/** host: { initial: { pending, info }, on(event, fn) -> off  (events: pending(bool), info(string|object)), dismiss(), openOptions(), dispose?() } */
export function createNoticeStore(host) {
  const listeners = new Set();
  const parse = (v) => {
    if (v && typeof v === "object") return v;
    if (typeof v !== "string" || !v) return null;
    try {
      return JSON.parse(v);
    } catch (e) {
      return null;
    }
  };
  let state = { pending: !!(host.initial && host.initial.pending), info: parse(host.initial && host.initial.info) };
  const set = (patch) => {
    state = { ...state, ...patch };
    for (const l of [...listeners]) l(state);
  };
  const offs = [];
  offs.push(host.on("pending", (v) => set({ pending: !!v })));
  offs.push(host.on("info", (v) => set({ info: parse(v) })));
  return {
    getState: () => state,
    subscribe(fn) {
      listeners.add(fn);
      return () => listeners.delete(fn);
    },
    /** The player read it: the banner goes away and the game remembers (od_settings.json). */
    dismiss() {
      set({ pending: false });
      host.dismiss();
    },
    openOptions() {
      host.openOptions();
    },
    dispose() {
      offs.forEach((o) => o && o());
      if (host.dispose) host.dispose();
    },
  };
}
