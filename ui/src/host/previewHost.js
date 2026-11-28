// The browser preview's host: same interface as the game host, answered by the OdUiHost web server (tools/OdUiHost) over fetch. The server runs the real
// OD query code over the synthetic city, so the preview shows exactly what the panel gets from the C# side.

async function post(path, body) {
  const res = await fetch("/api/" + path, { method: "POST", headers: { "Content-Type": "application/json" }, body: body === undefined ? "" : typeof body === "string" ? body : JSON.stringify(body) });
  return res.text();
}

const PATH = { days: "days", cities: "cities", matrix: "matrix", spider: "spider", compare: "compare", status: "status", recorder: "recorder" };

export function createPreviewHost({ latencyMs = 0 } = {}) {
  const handlers = {};
  const emit = (ev, v) => (handlers[ev] || []).forEach((f) => f(v));
  let open = true;
  let saved = "";
  try {
    saved = window.localStorage.getItem("od_preview_state") || "";
  } catch (e) {
    saved = "";
  }
  const host = {
    initial: { open, source: "synthetic", state: saved },
    request(seq, kind, query) {
      const t0 = performance.now();
      const run = async () => {
        let body;
        try {
          const text = await post(PATH[kind], kind === "days" || kind === "status" || kind === "cities" ? "" : JSON.stringify(query || {}));
          body = JSON.parse(text);
        } catch (e) {
          body = { error: "preview server unreachable: " + e.message, kind: "internal" };
        }
        emit("reply", { seq, kind, ms: Math.round((performance.now() - t0) * 10) / 10, source: "synthetic", body });
      };
      setTimeout(run, latencyMs);
    },
    exportFile(seq, kind, stem, content) {
      post("export", { kind, stem, content }).then((text) => emit("export", { seq, kind: "export", body: JSON.parse(text) }));
    },
    setOpen(o) {
      open = !!o;
      emit("open", open);
    },
    saveState(text) {
      try {
        window.localStorage.setItem("od_preview_state", text);
      } catch (e) {
        /* the preview just forgets */
      }
    },
    setDemo() {},
    on(event, fn) {
      (handlers[event] = handlers[event] || []).push(fn);
      return () => {
        handlers[event] = (handlers[event] || []).filter((f) => f !== fn);
      };
    },
  };
  return host;
}
