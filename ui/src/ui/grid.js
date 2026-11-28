// The panel's "tables": flex rows. The game's UI engine (cohtml) does no table layout (an HTML <table> came out as one vertical list with every cell on its own line, see
// docs/COHTML_NOTES.md), so a table is a stack of flex rows. A column is { id, w?, grow?, num?, label?, sort? }: w = fixed width in rem, else it takes `grow` (default 1)
// parts of the free width; num = right aligned (text and header); sort = the id the header sets when clicked (sortable header). Same widths on every row, so the columns line up.
import { h } from "./jsx.js";
import { Chev } from "./widgets.js";

/** The inline style that gives a cell its column width. */
export function colStyle(c) {
  if (c.w) return { flex: "0 0 " + c.w + "rem", width: c.w + "rem" };
  return { flex: (c.grow || 1) + " 1 0", minWidth: 0 };
}

/** The header row. sort = { col, dir } of the table, onSort(col) when a sortable header is clicked. */
export function GridHead({ cols, sort, onSort }) {
  return (
    <div className="od-gr head">
      {cols.map((c) => {
        const sortable = !!(c.sort && onSort);
        const sorted = sortable && sort && sort.col === c.sort;
        return (
          <div key={c.id} className={"od-gc" + (c.num ? " num" : "") + (sortable ? " sortable" : "") + (sorted ? " sorted" : "")} style={colStyle(c)} onClick={sortable ? () => onSort(c.sort) : undefined}>
            <div className="od-gsort">
              <span>{c.label}</span>
              {sorted ? <Chev dir={sort.dir === "asc" ? "up" : "down"} /> : null}
            </div>
          </div>
        );
      })}
    </div>
  );
}

/** One row: `cells` is an array with one node per column, in the order of `cols`. A column with fx = true gets a flex cell (for a cell with several inline parts). */
export function GridRow({ cols, cells, className, title }) {
  return (
    <div className={"od-gr" + (className ? " " + className : "")} title={title}>
      {cols.map((c, i) => (
        <div key={c.id} className={"od-gc" + (c.num ? " num" : "") + (c.fx ? " fx" : "") + (c.cls ? " " + c.cls : "")} style={colStyle(c)}>
          {cells[i]}
        </div>
      ))}
    </div>
  );
}

export function Grid({ children }) {
  return <div className="od-gt">{children}</div>;
}
