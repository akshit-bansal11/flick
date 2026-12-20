import type { Ref } from "react";
import { keyWords, shortcut } from "../shortcuts";
import type { LaunchMode } from "../types";
import { type Entered, MODES } from "./reducer";

/** Placeholder of the plain bar: what the main prefixes do, `/ files · > commands`. */
const plainPlaceholder = (modes: readonly Entered[]): string => {
  const named = modes.flatMap((m) => (MODES[m].word ? `${MODES[m].prefix} ${MODES[m].word}` : []));
  return named.length > 0 ? `Search, or type ${named.join(" · ")}` : "Search";
};

/** A shortcut as the bar shows it in words: `ctrl+,`. */
const chord = (id: string) => keyWords(shortcut(id).keys);

interface Props {
  mode: LaunchMode;
  /** Modes the bar offers now; the plain placeholder names the main ones. */
  modes: readonly Entered[];
  value: string;
  /** Id of the list the input controls, and the highlighted descendant in it. */
  listId: string;
  activeId: string | undefined;
  onChange: (text: string) => void;
  inputRef: Ref<HTMLInputElement>;
}

export function InputBar({ mode, modes, value, listId, activeId, onChange, inputRef }: Props) {
  const def = mode === "none" ? null : MODES[mode];
  return (
    <div className="inputbar">
      <span className="prompt" data-testid="prompt" aria-hidden="true">
        {def ? def.prefix : "›"}
      </span>
      <input
        ref={inputRef}
        className="input"
        type="text"
        role="combobox"
        aria-label={def ? `${def.label} search` : "Search"}
        aria-autocomplete="list"
        aria-expanded={activeId !== undefined}
        aria-controls={listId}
        aria-activedescendant={activeId}
        autoComplete="off"
        spellCheck={false}
        placeholder={def ? def.placeholder : plainPlaceholder(modes)}
        value={value}
        onChange={(e) => onChange(e.target.value)}
      />
      {mode === "none" ? (
        <span className="bar-note">
          <em>{chord("openSettings")}</em> settings
        </span>
      ) : (
        value !== "" && (
          <span className="bar-note">
            <em>{chord("back")}</em> clear
          </span>
        )
      )}
    </div>
  );
}
