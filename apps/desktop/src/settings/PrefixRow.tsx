import { useState } from "react";
import { type Entered, MODES } from "../launcher/reducer";
import { SettingRow } from "./Row";
import { errorText } from "./types";

interface Props {
  mode: Entered;
  /** The user's own prefix; absent while the mode has its default. */
  changed: string | undefined;
  /** Saves a prefix, "" for the default. Rejects with the reason it cannot be used. */
  onSave: (mode: Entered, prefix: string) => Promise<void>;
}

/** The symbol that enters one mode: typed over, saved on Enter or on leaving the field. */
export function PrefixRow({ mode, changed, onSave }: Props) {
  const { label, prefix } = MODES[mode];
  const [draft, setDraft] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);

  const save = async (next: string) => {
    if (next === prefix) {
      setDraft(null);
      setError(null);
      return;
    }
    try {
      await onSave(mode, next);
      setDraft(null);
      setError(null);
    } catch (e) {
      setError(errorText(e));
    }
  };

  return (
    <SettingRow
      label="Prefix"
      description="One or two symbols. Two modes cannot share one."
      body={
        error && (
          <p className="s-error" role="alert">
            {error}
          </p>
        )
      }
    >
      <input
        className="s-input s-mono f-prefix"
        type="text"
        maxLength={2}
        autoComplete="off"
        spellCheck={false}
        aria-label={`Prefix for ${label}`}
        aria-invalid={error !== null}
        value={draft ?? prefix}
        onChange={(e) => setDraft(e.target.value)}
        onFocus={(e) => e.target.select()}
        onBlur={() => draft !== null && void save(draft.trim())}
        onKeyDown={(e) => {
          if (e.key === "Enter") e.currentTarget.blur();
        }}
      />
      {changed && (
        <button
          type="button"
          className="btn"
          aria-label={`Reset prefix for ${label}`}
          onClick={() => void save("")}
        >
          Reset
        </button>
      )}
    </SettingRow>
  );
}
