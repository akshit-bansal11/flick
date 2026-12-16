import { shortcut } from "../shortcuts";
import type { MigrationNotice as Notice } from "../types";

/** The body lines for what moved, in the order the user cares about. */
export function migrationLines(n: Notice): string[] {
  return [
    ...(n.keys.length > 0 ? [`Keys copied: ${n.keys.join(", ")}.`] : []),
    ...(n.settings ? ["Your Snip hotkeys and language came across."] : []),
    ...n.notes,
    "Snipslate's own keys were left in place.",
  ];
}

interface Props {
  notice: Notice;
  /** Sends the Esc chord to the reducer, which dismisses the notice. */
  press: (chord: string) => void;
}

/** One-time notice that Snipslate settings moved to Flick; Esc or the button dismisses it. */
export function MigrationNotice({ notice, press }: Props) {
  return (
    <div role="status" className="migrate-notice">
      <p className="migrate-title">Snipslate settings moved to Flick.</p>
      {migrationLines(notice).map((line) => (
        <p key={line} className="migrate-line">
          {line}
        </p>
      ))}
      <button
        type="button"
        className="migrate-dismiss"
        onMouseDown={(e) => e.preventDefault()}
        onClick={() => press(shortcut("back").keys)}
      >
        Dismiss
      </button>
    </div>
  );
}
