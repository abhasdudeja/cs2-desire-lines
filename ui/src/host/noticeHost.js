// Hosts of the first-run notice: the game's bindings (group CS2OdNotice, C# side src/CS2Od/Ui/OdNoticeUiSystem.cs) and a stub for the browser preview.
import { NOTICE_GROUP } from "../lib/notice.js";

/** api: the game's cs2/api module (injected so a test can pass a fake). */
export function createNoticeGameHost(api) {
  const pending = api.bindValue(NOTICE_GROUP, "pending", false);
  const info = api.bindValue(NOTICE_GROUP, "info", "");
  const handlers = {};
  const emit = (ev, v) => {
    for (const f of handlers[ev] || []) {
      try {
        f(v);
      } catch (e) {
        console.error("[CS2Od notice] handler for " + ev + " failed", e);
      }
    }
  };
  const subs = [pending.subscribe((v) => emit("pending", v)), info.subscribe((v) => emit("info", v))];
  const valueOf = (binding, sub) => (sub && sub.value !== undefined ? sub.value : binding.value);
  return {
    initial: { pending: !!valueOf(pending, subs[0]), info: valueOf(info, subs[1]) || "" },
    dismiss: () => api.trigger(NOTICE_GROUP, "Dismiss"),
    openOptions: () => api.trigger(NOTICE_GROUP, "OpenOptions"),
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

/** The browser preview: the notice is pending until dismissed (this page load only); ?notice=0 hides it for scripted screenshots of the rest. */
export function createNoticePreviewHost(show = true) {
  const handlers = {};
  const emit = (ev, v) => (handlers[ev] || []).forEach((f) => f(v));
  return {
    initial: { pending: show, info: JSON.stringify({ enabled: true, interval_min: 20, budget_ms: 2, folder: "C:/Users/you/AppData/LocalLow/Colossal Order/Cities Skylines II/ModsData/CS2Od/od" }) },
    dismiss: () => emit("pending", false),
    openOptions: () => {},
    on(event, fn) {
      (handlers[event] = handlers[event] || []).push(fn);
      return () => {
        handlers[event] = (handlers[event] || []).filter((f) => f !== fn);
      };
    },
  };
}
