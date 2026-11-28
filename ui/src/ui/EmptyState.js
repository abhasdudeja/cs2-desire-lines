// The panel's empty state: shown instead of the table / spider / radar / compare views while there is nothing recorded to show (no city running, or no trip recorded yet).
// The synthetic demo city is never used for this (it is only reachable through the hidden "Demo data" option, and in the browser preview).
import { h } from "./jsx.js";
import { Btn, Message } from "./widgets.js";

/** Why the data views have nothing to show: null (there is data, or it has not been read yet) or { kind: "unavailable" | "none", detail }. Pure. */
export function emptyReason(st) {
  if (!st || st.source === "synthetic") return null;
  const d = st.days;
  if (!d) return null;
  if (d.error && !d.body) return { kind: "unavailable", detail: String(d.error) };
  if (d.body && Array.isArray(d.body.days) && d.body.days.length === 0) return { kind: "none", detail: "" };
  return null;
}

export default function EmptyState({ reason, store }) {
  if (reason.kind === "unavailable") {
    return (
      <Message kind="warn" title="No recorded data yet">
        The recorder is not running, so there is nothing to show. It starts with a loaded city. {reason.detail ? "(" + reason.detail + ")" : ""}
      </Message>
    );
  }
  return (
    <Message title="No trips recorded yet">
      <div>The recorder counts trips between districts every few game minutes while a city is running. The first numbers appear after its first cycle; let the game run for a little while, then press Refresh.</div>
      <div style={{ marginTop: "6rem" }}>If nothing shows up, check that recording is switched on (Recorder tab, or Options, Mods, OD Analyzer).</div>
      <div style={{ marginTop: "8rem" }}>
        <Btn small onClick={() => store.setView("recorder")}>Open the Recorder tab</Btn>
      </div>
    </Message>
  );
}
