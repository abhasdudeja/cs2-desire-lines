// The frame of an SVG chart (spider, radar). Shapes are inline SVG (other installed mods draw inline SVG paths and polygons in the game's UI, so those are known to work), but the TEXT is
// not drawn with <text>: nothing shows that the game's UI engine renders SVG text, so every label is an absolutely positioned HTML div over the SVG (see docs/COHTML_NOTES.md).
// The box has a FIXED size in rem and the SVG uses a viewBox of the same numbers: one user unit is one rem, so a label at (x, y) is `left: x rem; top: y rem`, no percentages and
// no aspect-ratio tricks. The panel is 1180 rem wide at every resolution (the game scales rem with the screen height), so a fixed size fits.
import { h } from "./jsx.js";

const LABEL_BOX = 200; // width of the box a centred / right aligned label sits in (a label never gets near this long)
const LINE_H = 14;

/** `w` x `ht` rem box holding `children` (the SVG shapes) and `labels` (the HTML text). */
export function ChartBox({ w, ht, children, labels }) {
  return (
    <div className="od-svgbox" style={{ width: w + "rem", height: ht + "rem" }}>
      <svg className="od-svg" viewBox={"0 0 " + w + " " + ht} style={{ width: w + "rem", height: ht + "rem" }}>
        {children}
      </svg>
      {labels}
    </div>
  );
}

/**
 * One text label at (x, y) of the chart (y = the text baseline, like SVG text). anchor = start | middle | end, as for SVG text.
 * cls: extra classes (b = bold, dim = small grey). Handlers make the label clickable / hoverable (the text is above the shapes, so it must forward the events).
 */
export function Lab({ x, y, anchor = "start", text, cls, onClick, onEnter, onLeave, title }) {
  const top = Math.round((y - 11) * 10) / 10;
  let left = x;
  if (anchor === "middle") left = x - LABEL_BOX / 2;
  else if (anchor === "end") left = x - LABEL_BOX;
  return (
    <div className={"od-lab " + anchor + (cls ? " " + cls : "") + (onClick ? " click" : "")} style={{ left: Math.round(left * 10) / 10 + "rem", top: top + "rem", width: LABEL_BOX + "rem", height: LINE_H + "rem" }}>
      <span onClick={onClick} onMouseEnter={onEnter} onMouseLeave={onLeave} title={title}>{text}</span>
    </div>
  );
}
