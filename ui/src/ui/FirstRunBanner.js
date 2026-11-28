// The first-run notice at the top of the panel: what the mod records, what it costs, how to turn it off. Shown until the player dismisses it; the game remembers the
// dismissal (OdNoticeUiSystem -> od_settings.json). Drawn with inline styles only so it adds nothing to the shared stylesheet.
import { h, useState, useEffect } from "./jsx.js";
import { Btn } from "./widgets.js";
import { noticeFacts } from "../lib/notice.js";
import { t } from "./i18nUi.js";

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
      <div style={{ fontSize: "14.5rem", fontWeight: 600, color: "#fff", marginBottom: "4rem" }}>{t("Banner.Welcome")}</div>
      <div>
        {t(f.enabled ? "Banner.Recording.On" : "Banner.Recording.Off", { INTERVAL: String(f.interval) })}
      </div>
      <div style={{ marginTop: "4rem" }}>
        {t("Banner.Privacy", { FOLDER: f.folder ? " (" + f.folder + ")" : "", BUDGET: String(f.budget) })}
      </div>
      <div style={{ marginTop: "4rem" }}>
        {t("Banner.TurnOff")}
      </div>
      <div className="od-row" style={{ marginTop: "8rem" }}>
        <Btn primary onClick={() => notice.dismiss()}>{t("Banner.GotIt")}</Btn>
        {f.enabled ? (
          <Btn
            onClick={() => {
              store.setRecorder({ enabled: false });
              notice.dismiss();
            }}
            title={t("Banner.TurnOffNowTip")}
          >
            {t("Banner.TurnOffNow")}
          </Btn>
        ) : null}
        <Btn onClick={() => notice.openOptions()}>{t("Banner.OpenOptions")}</Btn>
      </div>
    </div>
  );
}
