// The in-game host: the bindings of OdUiSystem (C#) behind the store's host interface. Pattern from the installed mods (BetterTransitView, InfoLoom):
// window["cs2/api"].bindValue(group, name, fallback) -> binding with subscribe(); trigger(group, name, ...args) calls a TriggerBinding.
export const GROUP = "CS2Od";

function parse(text) {
  if (typeof text !== "string" || text.length === 0) return null;
  try {
    return JSON.parse(text);
  } catch (e) {
    return null;
  }
}

/** api: the game's cs2/api module (injected so a test can pass a fake). */
export function createGameHost(api) {
  const bind = (name, fallback) => api.bindValue(GROUP, name, fallback);
  const b = {
    panelOpen: bind("panelOpen", false),
    source: bind("source", "synthetic"),
    state: bind("state", ""),
    city: bind("city", ""),
    days: bind("days", ""),
    cities: bind("cities", ""),
    matrix: bind("matrix", ""),
    spider: bind("spider", ""),
    compare: bind("compare", ""),
    status: bind("status", ""),
    recorder: bind("recorder", ""),
    exportResult: bind("exportResult", ""),
  };
  const handlers = {};
  const subs = [];
  const emit = (ev, v) => {
    for (const f of handlers[ev] || []) {
      try {
        f(v);
      } catch (e) {
        console.error("[CS2Od] handler for " + ev + " failed", e);
      }
    }
  };
  const valueOf = (binding, sub) => (sub && sub.value !== undefined ? sub.value : binding.value);
  const watch = (binding, cb) => {
    const sub = binding.subscribe((v) => cb(v));
    subs.push(sub);
    return valueOf(binding, sub);
  };

  const initial = { open: false, source: "synthetic", state: "", city: "" };
  initial.open = !!watch(b.panelOpen, (v) => emit("open", !!v));
  initial.source = watch(b.source, (v) => emit("source", v)) || "synthetic";
  initial.state = watch(b.state, () => {}) || "";
  initial.city = watch(b.city, (v) => emit("city", v || "")) || "";
  for (const kind of ["days", "cities", "matrix", "spider", "compare", "status", "recorder"]) {
    watch(b[kind], (v) => {
      const env = parse(v);
      if (env && env.kind) emit("reply", env);
    });
  }
  watch(b.exportResult, (v) => {
    const env = parse(v);
    if (env) emit("export", env);
  });

  return {
    initial,
    request(seq, kind, query) {
      api.trigger(GROUP, "Request", seq, kind, JSON.stringify(query || {}));
    },
    exportFile(seq, kind, stem, content) {
      api.trigger(GROUP, "Export", seq, kind, stem, content);
    },
    setOpen(open) {
      api.trigger(GROUP, "SetOpen", !!open);
    },
    saveState(text) {
      api.trigger(GROUP, "SaveState", text);
    },
    setDemo(on) {
      api.trigger(GROUP, "SetDemo", !!on);
    },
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
