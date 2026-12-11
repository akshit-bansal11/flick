import { useState } from "react";
import * as api from "./api";
import { SettingRow } from "./Row";
import { errorText } from "./types";
import { useSwapFocus } from "./useSwapFocus";

/** Clipboard history row: ask, confirm, then delete every saved entry (pinned ones too). Takes no props. */
export function ClearClipboard() {
  const [confirming, setConfirming] = useState(false);
  const [cleared, setCleared] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const swap = useSwapFocus(confirming);

  const clear = async () => {
    try {
      await api.clipboardClear();
      setError(null);
      setCleared(true);
    } catch (e) {
      setError(errorText(e));
    }
    swap.arm();
    setConfirming(false);
  };

  return (
    <SettingRow
      label="Clipboard history"
      description={
        cleared ? "Clipboard history cleared." : "Deletes every saved entry, pinned ones too."
      }
      body={
        error && (
          <div className="s-error" role="alert">
            {error}
          </div>
        )
      }
    >
      {confirming ? (
        <span className="s-add">
          <button
            type="button"
            className="btn danger"
            ref={swap.whenOn}
            onClick={() => void clear()}
          >
            Confirm clear
          </button>
          <button
            type="button"
            className="btn"
            onClick={() => {
              swap.arm();
              setConfirming(false);
            }}
          >
            Cancel
          </button>
        </span>
      ) : (
        <button
          type="button"
          className="btn danger"
          ref={swap.whenOff}
          onClick={() => {
            setCleared(false);
            swap.arm();
            setConfirming(true);
          }}
        >
          Clear clipboard history
        </button>
      )}
    </SettingRow>
  );
}
