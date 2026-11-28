// The in-game host of the road-flow section: the bindings of OdFlowUiSystem (C#, group CS2OdFlow) behind the flow store's host interface. Same pattern as gameHost.js:
// window["cs2/api"].bindValue(group, name, fallback) -> binding with subscribe(); trigger(group, name, ...args) calls a TriggerBinding.
export const FLOW_GROUP = "CS2OdFlow";

/** api: the game's cs2/api module (injected so a test can pass a fake). */
export function createFlowGameHost(api) {
  const status = api.bindValue(FLOW_GROUP, "status", "");
  const handlers = [];
  const subs = [];
  const sub = status.subscribe((v) => {
    for (const f of handlers) {
      try {
        f(v);
      } catch (e) {
        console.error("[CS2Od flow] status handler failed", e);
      }
    }
  });
  subs.push(sub);
  const initial = sub && sub.value !== undefined ? sub.value : status.value;
  const trig = (name, ...args) => api.trigger(FLOW_GROUP, name, ...args);
  return {
    initial: { status: typeof initial === "string" ? initial : "" },
    setSettings: (obj) => trig("SetSettings", JSON.stringify(obj || {})),
    setFilter: (obj) => trig("SetFilter", JSON.stringify(obj || {})),
    enableRecorder: () => trig("EnableRecorder"),
    runNow: () => trig("RunNow"),
    clear: () => trig("Clear"),
    on(event, fn) {
      if (event !== "status") return () => {};
      handlers.push(fn);
      return () => {
        const i = handlers.indexOf(fn);
        if (i >= 0) handlers.splice(i, 1);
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
