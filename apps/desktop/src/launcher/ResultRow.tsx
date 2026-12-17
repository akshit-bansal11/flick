import { Keycaps } from "../Keycaps";
import type { Item } from "../types";
import { highlight } from "./highlight";
import { payloadField, rowKind } from "./kinds";

interface Props {
  item: Item;
  id: string;
  index: number;
  /** Rows in the whole result list, for the screen-reader position. */
  setSize: number;
  selected: boolean;
  query: string;
  onActivate: (index: number, mods: { ctrl: boolean; shift: boolean }) => void;
}

/** The hotkey a snip row's payload names; empty when unbound or not a snip row. */
function hotkeyOf(item: Item): string {
  const h = item.source === "snip" ? payloadField(item, "hotkey") : null;
  return typeof h === "string" ? h : "";
}

const KIND_GLYPH: Partial<Record<Item["kind"], string>> = {
  window: "▭",
  snippet: "¶",
  clip: "⎘",
};

/** Leading glyph of a window, snippet, clip or symbol row; a symbol row shows its character. */
function glyphOf(item: Item): string {
  if (item.kind !== "symbol") return KIND_GLYPH[item.kind] ?? "";
  const v = payloadField(item, "value");
  return typeof v === "string" ? v : "";
}

export function ResultRow({ item, id, index, setSize, selected, query, onActivate }: Props) {
  const hotkey = hotkeyOf(item);
  const glyph = glyphOf(item);
  return (
    <div
      id={id}
      role="option"
      tabIndex={-1}
      aria-selected={selected}
      aria-setsize={setSize}
      aria-posinset={index + 1}
      className={selected ? "row sel" : "row"}
      onMouseDown={(e) => {
        e.preventDefault();
        onActivate(index, { ctrl: e.ctrlKey, shift: e.shiftKey });
      }}
    >
      <span className="row-mark" aria-hidden="true">
        {selected && "›"}
      </span>
      {glyph && (
        <span className="row-glyph" aria-hidden="true">
          {glyph}
        </span>
      )}
      <span className="row-title">
        {highlight(item.title, query).map((s) =>
          s.hit ? <mark key={s.at}>{s.text}</mark> : <span key={s.at}>{s.text}</span>,
        )}
      </span>
      {item.source !== "ui" && (
        <span className="row-meta" aria-hidden="true">
          {hotkey ? <Keycaps caps={[hotkey]} decorative /> : rowKind(item)}
        </span>
      )}
    </div>
  );
}
