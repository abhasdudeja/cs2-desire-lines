// Entry of the UI module "CS2Od" (CS2Od.mjs). The game loads every .mjs next to a mod's DLL, reads the Id from the banner comment and calls the default export
// with its module registry; registry.append("GameTopLeft", Component) mounts a component in the in-game top-left toolbar area (the way InfoLoom, BetterTransitView and
// Find It add their buttons). Everything is created lazily on first render, so a missing binding can only blank this component, never the game's UI.
import { h } from "./ui/jsx.js";
import { createStore } from "./lib/store.js";
import { createGameHost } from "./host/gameHost.js";
import { createRoot } from "./ui/App.js";
// NOTICE begin: the first-run notice (banner at the top of the panel)
import { createNoticeStore } from "./lib/notice.js";
import { createNoticeGameHost } from "./host/noticeHost.js";
// NOTICE end
// LEGEND begin: the in-world legend card (shown while an OD overlay is on)
import { OverlayLegend } from "./ui/OverlayLegend.js";
// LEGEND end
// WORLD begin
import { createWorldStore } from "./lib/worldStore.js";
import { createWorldGameHost } from "./host/worldHost.js";
// WORLD end

let Root = null;
let failure = null;
let storeRef = null; // LEGEND: the panel's store (its .world is the arcs overlay), for the legend card

function build() {
  const api = window["cs2/api"];
  const ui = window["cs2/ui"] || null;
  const host = createGameHost(api);
  const store = createStore(host, { seqStart: (Date.now() % 1000000) * 1000 });
  // WORLD begin: the World tab's store (in-world arcs). A failure here only costs that tab.
  try {
    store.world = createWorldStore(createWorldGameHost(api), store);
  } catch (e) {
    console.error("[CS2Od] the World tab is unavailable", e);
  }
  // WORLD end
  // NOTICE begin: the first-run banner's store. A failure here only costs the banner.
  try {
    store.notice = createNoticeStore(createNoticeGameHost(api));
  } catch (e) {
    console.error("[CS2Od] the first-run notice is unavailable", e);
  }
  // NOTICE end
  storeRef = store;
  Root = createRoot(store, ui);
}

// a render error inside the panel must not unmount the game's own UI
class Boundary extends window.React.Component {
  constructor(props) {
    super(props);
    this.state = { error: null };
  }
  static getDerivedStateFromError(error) {
    return { error };
  }
  componentDidCatch(error) {
    console.error("[CS2Od] panel error", error);
  }
  render() {
    if (this.state.error) return null;
    return this.props.children;
  }
}

function OdPanelMount() {
  if (!Root && !failure) {
    try {
      build();
    } catch (e) {
      failure = e;
      console.error("[CS2Od] could not start the OD panel", e);
    }
  }
  if (!Root) return null;
  return h(Boundary, null, h(Root, null));
}

// LEGEND begin: a second component of the same module: the colour legend of the overlays, drawn on the game screen while one of them is on
function OdLegendMount() {
  if (!Root && !failure) {
    try {
      build();
    } catch (e) {
      failure = e;
    }
  }
  if (!storeRef) return null;
  return h(Boundary, null, h(OverlayLegend, { world: storeRef.world || null }));
}
// LEGEND end

const register = (moduleRegistry) => {
  moduleRegistry.append("GameTopLeft", OdPanelMount);
  moduleRegistry.append("GameTopLeft", OdLegendMount); // LEGEND
};

export const hasCSS = false;
export default register;
