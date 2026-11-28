// The few styles the road-flow section adds to the panel's sheet (styles.js is not touched): a second <style> element, injected once. Same rules as styles.js: rem units, flexbox only.
export const FLOW_CSS = `
.fl-root{font-size:13rem;line-height:1.3;color:#e8edf7;font-family:inherit;pointer-events:auto;padding:2rem 2rem 10rem 2rem}
.fl-root *{box-sizing:border-box}
.fl-head{display:flex;flex-direction:row;align-items:center;flex-wrap:wrap;margin-bottom:6rem}
.fl-title{font-size:15rem;font-weight:600;color:#fff;margin-right:10rem}
.fl-badge{display:block;padding:2rem 9rem;border-radius:9rem;font-size:11rem;font-weight:700;letter-spacing:.5rem;background:rgba(255,255,255,.14);color:#dfe6f4}
.fl-badge.ok{background:#46b97a;color:#07210f}
.fl-badge.warn{background:#f0a23a;color:#1b1b1b}
.fl-badge.err{background:#d9453a;color:#fff}
.fl-badge.info{background:#5aa9ff;color:#06182e}
.fl-cols{display:flex;flex-direction:row;align-items:flex-start}
.fl-col{flex:1 1 0;min-width:0;margin-right:18rem}
.fl-col:last-child{margin-right:0}
.fl-follow{padding:7rem 10rem;border-radius:6rem;background:rgba(90,169,255,.12);border:1rem solid rgba(90,169,255,.35);color:#dfe6f4;font-size:12.5rem}
.fl-follow b{color:#fff;font-weight:600}
.fl-legend{margin-top:10rem;padding:10rem 12rem;border-radius:7rem;background:rgba(255,255,255,.06);border:1rem solid rgba(255,255,255,.12)}
.fl-bar{height:14rem;border-radius:4rem;border:1rem solid rgba(255,255,255,.25);margin:4rem 0 3rem 0}
.fl-ticks{position:relative;height:30rem;margin-bottom:2rem}
.fl-tick{position:absolute;top:0;transform:translateX(-50%);text-align:center;font-size:11rem;color:#c3cde0;white-space:nowrap}
.fl-tick i{display:block;width:1rem;height:5rem;margin:0 auto 1rem auto;background:rgba(255,255,255,.5)}
.fl-tick.first{transform:none;text-align:left}
.fl-tick.first i{margin:0 0 1rem 0}
.fl-tick.last{transform:translateX(-100%);text-align:right}
.fl-tick.last i{margin:0 0 1rem auto}
.fl-nums{display:flex;flex-direction:row;flex-wrap:wrap}
.fl-num{margin-right:16rem;font-size:12rem;color:#9fb0cc}
.fl-num b{color:#fff;font-weight:600;font-size:13.5rem}
.fl-cost{margin-top:6rem;font-size:11rem;color:#8d9bb8}
.fl-width{display:flex;flex-direction:row;align-items:center;margin-top:3rem}
.fl-w{background:#c3cde0;margin-right:10rem;border-radius:2rem;flex:0 0 auto}
.fl-err{color:#ff8c82;font-size:12rem;margin-top:4rem}
`;

let injected = false;
export function injectFlowCss() {
  if (injected || typeof document === "undefined") return;
  try {
    const el = document.createElement("style");
    el.id = "cs2od-flow-css";
    el.textContent = FLOW_CSS;
    (document.head || document.documentElement).appendChild(el);
    injected = true;
  } catch (e) {
    /* without the sheet the section is unstyled but still works */
  }
}
