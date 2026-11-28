// The first-run notice at the top of the panel: what the mod records, what it costs, how to turn it off. Shown until the player dismisses it; the game remembers the
// dismissal (OdNoticeUiSystem -> od_settings.json). Drawn with inline styles only so it adds nothing to the shared stylesheet.
import { h, useState, useEffect } from "./jsx.js";
import { Btn } from "./widgets.js";
import { noticeFacts } from "../lib/notice.js";

function useNotice(notice) {
  const [st, setSt] = useState(notice ? notice.getState() : { pending: false, info: null });
  useEffect(() => {
    if (!notice) return undefined;
    const off = notice.subscribe(setSt);
    setSt(notice.getState());
    return off;
  }, [notice]);
  return st;
}

export default function FirstRunBanner({ store }) {
  const notice = store.notice || null;
  const st = useNotice(notice);
  if (!notice || !st.pending) return null;
  const f = noticeFacts(st.info);
  return (
    <div style={{ margin: "8rem 6rem 0 6rem", padding: "10rem 14rem", borderRadius: "7rem", background: "rgba(90,169,255,.14)", border: "1rem solid #5aa9ff", color: "#e8edf7", fontSize: "13rem" }}>
      <div style={{ fontSize: "14.5rem", fontWeight: 600, color: "#fff", marginBottom: "4rem" }}>Welcome to OD Analyzer</div>
      <div>
        {f.enabled
          ? "This mod is recording where your citizens travel. Every " + f.interval + " game minutes it counts the trips between districts (how many, by what mode and purpose)."
          : "This mod can record where your citizens travel, but the recorder is switched off at the moment. When it is on, every " + f.interval + " game minutes it counts the trips between districts."}
      </div>
      <div style={{ marginTop: "4rem" }}>
        {"Only totals are kept, on this PC" + (f.folder ? " (" + f.folder + ")" : "") + ". Nothing leaves your computer and nothing is written into your save. Recording costs about " + f.budget + " ms per simulation tick at most."}
      </div>
      <div style={{ marginTop: "4rem" }}>
        {"To turn it off: press the button below, use the Recorder tab, or open Options, Mods, OD Analyzer."}
      </div>
      <div className="od-row" style={{ marginTop: "8rem" }}>
        <Btn primary onClick={() => notice.dismiss()}>Got it</Btn>
        {f.enabled ? (
          <Btn
            onClick={() => {
              store.setRecorder({ enabled: false });
              notice.dismiss();
            }}
            title="Switch the recorder off now (you can switch it on again in the Recorder tab or the options)"
          >
            Turn recording off
          </Btn>
        ) : null}
        <Btn onClick={() => notice.openOptions()}>Open the options</Btn>
      </div>
    </div>
  );
}
