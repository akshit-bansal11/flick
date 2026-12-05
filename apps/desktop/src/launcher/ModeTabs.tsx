import { keyWords, shortcut } from "../shortcuts";
import type { LaunchMode } from "../types";
import { MODES } from "./reducer";

interface Props {
  modes: Exclude<LaunchMode, "none">[];
  mode: LaunchMode;
  onSelect: (mode: LaunchMode) => void;
}

/** More than six mode tabs overflow the 820 px bar: unselected tabs then show their prefix only. */
export const tabsCompact = (count: number): boolean => count > 6;

/** Mode tab strip: `all` plus one tab per enabled prefix; selecting a tab enters that mode. */
export function ModeTabs({ modes, mode, onSelect }: Props) {
  const chords = modes.map((m) => keyWords(shortcut(`go:${m}`).keys));
  const first = chords[0];
  const last = chords[chords.length - 1];
  const compact = tabsCompact(modes.length);
  return (
    <div className={compact ? "tabs tabs-compact" : "tabs"} role="tablist" aria-label="Modes">
      <button
        type="button"
        role="tab"
        aria-selected={mode === "none"}
        tabIndex={-1}
        className="tab"
        onMouseDown={(e) => e.preventDefault()}
        onClick={() => onSelect("none")}
      >
        all
      </button>
      {modes.map((m) => {
        const { prefix, label } = MODES[m];
        const name = label.toLowerCase();
        return (
          <button
            key={m}
            type="button"
            role="tab"
            aria-selected={m === mode}
            aria-label={`${prefix}${name}`}
            title={label}
            tabIndex={-1}
            className="tab"
            onMouseDown={(e) => e.preventDefault()}
            onClick={() => onSelect(m)}
          >
            <b>{prefix}</b>
            {(!compact || m === mode) && name}
          </button>
        );
      })}
      {first && last && (
        <span className="bar-note tabs-note">
          <em>{first}</em>
          {last !== first && (
            <>
              …<em>{last.split("+").pop()}</em>
            </>
          )}
        </span>
      )}
    </div>
  );
}
