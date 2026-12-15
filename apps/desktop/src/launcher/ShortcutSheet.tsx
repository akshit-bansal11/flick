import { Keycaps } from "../Keycaps";
import { capsOf, groups, WHEN_TEXT } from "../shortcuts";
import type { LaunchMode } from "../types";

const TITLE_ID = "shortcut-sheet-title";

interface Props {
  /** Modes live now; a `go:<mode>` row for any other mode is left out. Absent lists them all. */
  modes?: Exclude<LaunchMode, "none">[];
}

/** Every shortcut, grouped by scope. Covers the launcher body; Esc closes it. */
export function ShortcutSheet({ modes }: Props) {
  return (
    <section className="sheet" role="dialog" aria-modal="false" aria-labelledby={TITLE_ID}>
      <h2 id={TITLE_ID} className="sheet-title">
        Keyboard shortcuts
      </h2>
      {groups()
        .filter((g) => g.scope !== "tour")
        .map((g) => ({ ...g, items: g.items.filter((s) => shown(s.id, modes)) }))
        .map((g) => (
          <div key={g.scope} className="sheet-group">
            <h3 className="sheet-scope">{g.label}</h3>
            <dl className="sheet-list">
              {g.items.map((s) => (
                <div key={s.id} className="sheet-row">
                  <dt>
                    {s.label}
                    {s.when && <span className="sheet-when"> ({WHEN_TEXT[s.when]})</span>}
                  </dt>
                  <dd>
                    <Keycaps caps={capsOf(s.keys)} />
                  </dd>
                </div>
              ))}
            </dl>
          </div>
        ))}
    </section>
  );
}

/** False for a `go:<mode>` row whose mode is not offered now. */
const shown = (id: string, modes: Props["modes"]): boolean =>
  !modes || !id.startsWith("go:") || id === "go:none" || modes.some((m) => id === `go:${m}`);
