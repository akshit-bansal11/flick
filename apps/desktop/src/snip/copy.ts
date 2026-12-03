// Error code to card copy (UX-03): what happened, then what to do. Codes without a line here show
// the shell's own message, which every command writes as copy.
import { APP_DISPLAY_NAME } from "../brand";
import type { SnipError } from "./types";

/** What the card's one button does. "provider" opens Settings > Providers. */
export type FixKind = "force" | "retry" | "again" | "provider";

export interface ErrorCopy {
  text: string;
  fix?: { kind: FixKind; label: string };
}

const BY_CODE: Record<string, ErrorCopy> = {
  no_text: {
    text: "No text found in this area. Try a larger area or higher zoom.",
    fix: { kind: "again", label: "Snip again" },
  },
  no_language: {
    text: "Windows has no text-recognition language. Add one in Settings > Time & language > Language & region.",
  },
  protected: {
    text: "This area captured as black, which protected video does. Pause it or use a screenshot.",
    fix: { kind: "force", label: "Send anyway" },
  },
  no_provider: {
    text: `Translate needs an AI provider. ${APP_DISPLAY_NAME} sends nothing until you add one.`,
    fix: { kind: "provider", label: "Set up a provider" },
  },
  offline: {
    text: "You're offline. The snip was not sent. Copy text still works offline.",
    fix: { kind: "retry", label: "Try again" },
  },
  secret_blocked: {
    text: "This text looks like a secret, so it was not sent. Snip a different area.",
    fix: { kind: "again", label: "Snip again" },
  },
  unchecked: {
    text: "The text in this area could not be read, so it was not checked for secrets. Send it only if it holds none.",
    fix: { kind: "force", label: "Send anyway" },
  },
  mode_disabled: {
    text: "Ask is off, so the snip was not attached. Turn on Ask in Settings, Prefixes, then snip again.",
  },
  permission: {
    text: `Windows blocked the screen capture. Check Settings > Privacy & security > Screen capture for ${APP_DISPLAY_NAME}.`,
  },
};

/** The copy for an error; an unknown code falls back to the shell's message. */
export const errorCopy = ({ code, message }: SnipError): ErrorCopy =>
  BY_CODE[code] ?? { text: message || "The snip did not finish. Try again." };
