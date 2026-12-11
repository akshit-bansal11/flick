import { useState } from "react";
import { useSwapFocus } from "./useSwapFocus";

interface Props {
  /** What goes, for the button names: "webhook ci" gives "Remove webhook ci". */
  what: string;
  /** Visible text of the first button. */
  text: string;
  onConfirm: () => unknown;
}

/** A Remove button that asks once more: Confirm remove or Keep. Nothing goes on the first press. */
export function ConfirmRemove({ what, text, onConfirm }: Props) {
  const [confirming, setConfirming] = useState(false);
  const swap = useSwapFocus(confirming);
  const flip = (on: boolean) => {
    swap.arm();
    setConfirming(on);
  };
  return confirming ? (
    <>
      <button
        type="button"
        className="btn danger"
        ref={swap.whenOn}
        aria-label={`Confirm remove ${what}`}
        onClick={async () => {
          await onConfirm();
          flip(false);
        }}
      >
        Confirm remove
      </button>
      <button type="button" className="btn" aria-label={`Keep ${what}`} onClick={() => flip(false)}>
        Keep
      </button>
    </>
  ) : (
    <button
      type="button"
      className="btn danger"
      ref={swap.whenOff}
      aria-label={`Remove ${what}`}
      onClick={() => flip(true)}
    >
      {text}
    </button>
  );
}
