// Entry of the browser preview bundle (preview/preview.js): the same panel on the preview host (OdUiHost web server), mounted by ReactDOM.
import { h } from "./ui/jsx.js";
import { createStore } from "./lib/store.js";
import { createPreviewHost } from "./host/previewHost.js";
import { createRoot } from "./ui/App.js";
import { createNoticeStore } from "./lib/notice.js";
import { createNoticePreviewHost } from "./host/noticeHost.js";
import { applyLocaleParam } from "./lib/i18nAll.js";
// WORLD begin
import { createWorldStore } from "./lib/worldStore.js";
import { createWorldPreviewHost } from "./host/worldHost.js";
// WORLD end

const params = new URLSearchParams(window.location.search);
applyLocaleParam(window.location.search); // ?locale=fr-FR | pseudo (every text wrapped and lengthened: [!! ... !!]) | en-US
const host = createPreviewHost({ latencyMs: Number(params.get("latency") || 0) });
if (params.get("fresh")) {
  try { window.localStorage.removeItem("od_preview_state"); } catch (e) { /* ignore */ }
  host.initial.state = "";
}
const store = createStore(host, { seqStart: 100 });
window.__odStore = store; // for the screenshots and for poking in the console
if (params.get("view")) { try { store.setView(params.get("view")); } catch (e) { /* unknown view: keep the default */ } } // ?view=table|spider|radar|compare|recorder|world, for scripted screenshots
// WORLD begin: the World tab on a stub host (no game to draw into)
store.world = createWorldStore(createWorldPreviewHost(), store);
// WORLD end
store.notice = createNoticeStore(createNoticePreviewHost(params.get("notice") !== "0")); // the first-run banner (?notice=0 hides it)
const Root = createRoot(store, null);
const rootEl = document.getElementById("root");
window.ReactDOM.createRoot(rootEl).render(h(Root, null));
if (host.initial.open) store.onOpened();
