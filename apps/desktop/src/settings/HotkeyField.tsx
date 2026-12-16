import { type KeyboardEvent, useState } from "react";
import { comboFromEvent } from "../firstrun/hotkeyRules";

interface Props {
  /** Name of the shortcut, for the button's accessible name. */
  label: string;
  /** Called with the captured combo, e.g. "Alt+Shift+T". Validation is the caller's job. */
  onCombo: (combo: string) => void;
  /** Allow unbinding: with a non-empty `value`, a Clear button (and Backspace/Delete) calls onCombo(""). */
  clearable?: boolean;
  /** The current combo; only used to decide whether Clear shows. */
  value?: string;
}

/** One button that records a key combination: click it, press the keys, Esc cancels. */
export function HotkeyField({ label, onCombo, clearable, value }: Props) {
  const [capturing, setCapturing] = useState(false);
  const canClear = clearable && !!value;
  const onKeyDown = (e: KeyboardEvent) => {
    if (!capturing) {
      if (canClear && (e.key === "Backspace" || e.key === "Delete")) {
        e.preventDefault();
        onCombo("");
      }
      return;
    }
    e.preventDefault();
    // The window handler must not see these as Esc / Ctrl+W / Ctrl+Tab.
    e.stopPropagation();
    if (e.key === "Escape") return setCapturing(false);
    const c = comboFromEvent(e);
    if (!c) return;
    setCapturing(false);
    onCombo(c);
  };
  // One element for both states, so focus stays on it when capture ends.
  return (
    <span className="hk">
      <button
        type="button"
        className="btn"
        aria-label={capturing ? undefined : `Change ${label}`}
        onClick={() => setCapturing(true)}
        onKeyDown={onKeyDown}
        onBlur={() => setCapturing(false)}
      >
        {capturing ? "Press keys… (Esc cancels)" : "Change"}
      </button>
      {canClear && (
        <button
          type="button"
          className="btn"
          aria-label={`Clear ${label} hotkey`}
          onClick={() => onCombo("")}
        >
          Clear
        </button>
      )}
    </span>
  );
}
