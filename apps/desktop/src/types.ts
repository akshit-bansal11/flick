// Mirrors crates/launcher-core/src/types.rs (serde camelCase).

// `search` takes source ids with the mode: "apps", "files", "features", or one feature id
// (math syscmd web media ports capture nlfind links frecency explain devutils winsettings recent
// windows snippets clipboard emoji).
export type Mode =
  | "command"
  | "find"
  | "query"
  | "calc"
  | "windows"
  | "snippets"
  | "clipboard"
  | "emoji";

/** UI mode: "none" is the prefix-hint state; the others map onto a wire `Mode` and its sources. */
export type LaunchMode =
  | "none"
  | "find"
  | "commands"
  | "calc"
  | "query"
  | "translate"
  | "windows"
  | "snippets"
  | "clipboard"
  | "emoji";

export type ItemKind =
  | "app"
  | "command"
  | "file"
  | "folder"
  | "result"
  | "process"
  | "media"
  | "capture"
  | "choice"
  | "window"
  | "snippet"
  | "clip"
  | "symbol";

export type IconRef =
  | { type: "file"; value: string }
  | { type: "dataUrl"; value: string }
  | { type: "glyph"; value: string };

export type ActionKind =
  | { type: "primary" }
  | { type: "admin" }
  | { type: "location" }
  | { type: "copyPath" }
  | { type: "copyResult" }
  | { type: "kill" }
  | { type: "custom"; value: string };

export interface Item {
  id: string;
  kind: ItemKind;
  title: string;
  subtitle: string;
  icon: IconRef | null;
  score: number;
  source: string;
  actions: ActionKind[];
  payload: unknown;
}

export type Outcome =
  | { type: "done" }
  | { type: "hideLauncher" }
  | { type: "copied" }
  | { type: "needsConfirm"; token: string; expiresMs: number }
  | { type: "paste"; text: string; caretBack: number }
  | { type: "showItems"; items: Item[] };

/** `auto` (the model default) or an effort level such as `low` or `high`. */
export type Effort = string;

export const EFFORT_AUTO = "auto";

/** What the one-time Snipslate migration did; provider titles only, never a key value. */
export interface MigrationNotice {
  provider: string | null;
  keys: string[];
  settings: boolean;
  notes: string[];
}

export interface SearchResponse {
  seq: number;
  items: Item[];
  group: string | null;
}

export interface CommandError {
  code: string;
  message: string;
}

export interface AskRequest {
  text: string;
  attachment?: string;
  /** True when the bar shows a snip; only then does Rust send the snip it holds. */
  snip?: boolean;
  effort: Effort;
  thinkingMode?: string;
}

/** One selectable provider + model, from `list_thinking_modes`. */
export interface ThinkingMode {
  id: string;
  providerId: string;
  providerLabel: string;
  model: string;
  local: boolean;
  /** Effort levels this model supports, low to max; empty when it has none. */
  efforts: string[];
}

/** Reply to `home_items`: recent picks and pinned item ids. */
export interface HomeView {
  items: Item[];
  pins: string[];
}

export interface ThinkingModes {
  modes: ThinkingMode[];
  selected: string | null;
  /** Stored effort: `auto` or a level. */
  effort: string;
}

export type AskEvent =
  | { type: "started"; provider: string; model: string; reasoning?: boolean }
  | { type: "fallback"; from: string; to: string; reason: string }
  /** Images were dropped: this provider's model does not read them. */
  | { type: "textonly"; provider: string }
  | { type: "thinking" }
  | { type: "delta"; text: string }
  | { type: "done"; provider: string }
  | { type: "error"; code: string; message: string };

export interface ShownPayload {
  shownId: number;
  reason: string;
}

/** `explain://captured` payload; `preview` is at most 2,000 characters. */
export interface ExplainCaptured {
  preview: string;
  length: number;
  source_app: string;
  blocked: boolean;
  reason?: string | null;
}

/** `ask://attachment` payload: a snip held in Rust; `preview` is OCR text (at most 2,000 characters), empty when blocked. */
export interface AskAttachment {
  width: number;
  height: number;
  lines: number;
  preview: string;
  blocked: boolean;
  reason?: string | null;
  /** OCR failed, so the snip was not checked for secrets. */
  unchecked: boolean;
}
