import { effectiveEffort, nextEffort, selectedMode } from "../query/effort";
import { filterThemes, slotOf } from "../settings/themePicker";
import type { AppearancePatch } from "../settings/types";
import { idFor, type KeyInput } from "../shortcuts";
import type { Translation } from "../snip/types";
import type { ThemeView } from "../theme";
import {
  type AskEvent,
  EFFORT_AUTO,
  type Effort,
  type Item,
  type ItemKind,
  type LaunchMode,
  type MigrationNotice,
  type Mode,
  type Outcome,
  type ThinkingMode,
} from "../types";
import { isPinnable, THEME_SOURCE, themeRow } from "./kinds";

export type { KeyInput };

/** How long the "Copied" confirmation stays up. */
export const COPIED_MS = 1200;

/** Text captured by Explain this, shown before it is sent. */
export interface Attachment {
  preview: string;
  length: number;
  sourceApp: string;
  blocked: boolean;
  reason: string | null;
}

/** Question used when the user sends an attachment without typing one. */
export const DEFAULT_QUESTION = "Explain this";

export interface QueryState {
  status: "idle" | "streaming" | "done" | "error";
  text: string;
  provider: string | null;
  effort: Effort;
  error: string | null;
  errorCode: string | null;
  thinking: boolean;
  model: string | null;
  /** False once a started event says the provider has no reasoning control. */
  reasoning: boolean;
}

/** One rendering of a translation: Natural (Enter again) or Literal (Ctrl+Shift+C). */
export type TranslatePart = "natural" | "literal";

/** Translate (`?=`): one request per Enter, never per keystroke. */
export interface TranslateState {
  status: "idle" | "busy" | "done" | "error";
  /** Id of the latest request; replies with another token are stale. Kept across show and hide. */
  token: number;
  /** The text sent. */
  text: string;
  result: Translation | null;
  error: string | null;
  errorCode: string | null;
  /** The rendering the last copy took, for its Copied check. */
  copiedPart: TranslatePart | null;
}

const freshTranslate = (token: number): TranslateState => ({
  status: "idle",
  token,
  text: "",
  result: null,
  error: null,
  errorCode: null,
  copiedPart: null,
});

/** The `> theme` quick pick: the list loads once, previews only repaint (no IPC per arrow). */
export interface ThemePickState {
  /** Every theme from list_themes; null until the quick pick of this show asks for it. */
  list: ThemeView[] | null;
  loading: boolean;
  /** Id of the saved theme in use; null when Rust did not resolve one. */
  activeId: string | null;
  /** Id of the theme the launcher is painted with; differs from `activeId` while previewing. */
  painted: string | null;
  /** Id of the selected row last handled, so one selection previews once. */
  seen: string | null;
}

const freshTheme = (activeId: string | null): ThemePickState => ({
  list: null,
  loading: false,
  activeId,
  painted: activeId,
  seen: null,
});

export interface State {
  mode: LaunchMode;
  /** Live source ids from launcher://shown; null until reported, then every prefix is offered. */
  enabledSources: string[] | null;
  /** Title of the first web shortcut (launcher://shown); null when the web feature is off. */
  webTitle: string | null;
  /** True from a search effect until its results arrive; the empty state waits for it. */
  pending: boolean;
  /**
   * The Enter-like key pressed while `pending`: the rows on screen belong to earlier text, so it
   * runs on the results of the current search instead. Null when none; dropped when the text
   * changes or search fails. Mouse activation never queues: the user clicked a visible row.
   */
  enterQueued: Intent | null;
  input: string;
  seq: number;
  /** Id of the current ask; events carrying another token are stale and ignored. */
  askToken: number;
  items: Item[];
  /** Recent picks for the blank `all` tab (`home_items`); kept across show and hide. */
  home: Item[];
  /** Whether `home` has loaded once; until then the empty tab shows nothing, not the welcome. */
  homeReady: boolean;
  /** Ids of pinned items (`home_items`, `toggle_pin`); kept across show and hide. */
  pins: string[];
  selected: number;
  query: QueryState;
  /** Thinking modes (provider + model) Ctrl+T cycles through; `selected` is null until chosen. */
  thinkingModes: { modes: ThinkingMode[]; selected: string | null };
  pendingConfirm: { commandId: string; token: string } | null;
  /** True once an arrow key moved the selection; only then does Delete end a process row. */
  armed: boolean;
  /** True while the shortcut sheet covers the body. */
  sheet: boolean;
  /** True for ~1.2 s after a copy action, for the "Copied" confirmation. */
  copied: boolean;
  /** True for the same window after a copy that failed, for "Copy failed". */
  copyFailed: boolean;
  visible: boolean;
  attachment: Attachment | null;
  /** One muted line under the bar, for example "No text selected". */
  notice: string | null;
  /** The one-time Snipslate migration notice, until dismissed. Survives show and hide. */
  migration: MigrationNotice | null;
  /** True once a migration notice arrived, so a second arrival (event plus command) is ignored. */
  migrationSeen: boolean;
  /** Modes whose one-time prefix hint was shown before; null until loaded, then no hint shows. */
  hinted: readonly Entered[] | null;
  /** The mode whose one-time hint is on screen. */
  firstHint: Entered | null;
  theme: ThemePickState;
  translate: TranslateState;
}

export type Event =
  | { type: "key"; key: KeyInput }
  | { type: "activate"; index: number; ctrl?: boolean; shift?: boolean }
  | { type: "text"; text: string }
  | { type: "results"; seq: number; items: Item[] }
  | { type: "searchFailed"; seq: number }
  | { type: "ask"; token: number; event: AskEvent }
  | { type: "translated"; token: number; result: Translation }
  | { type: "translateFailed"; token: number; code: string; message: string }
  | { type: "copyTranslation"; part: TranslatePart }
  | { type: "outcome"; commandId: string; outcome: Outcome }
  | { type: "actionFailed"; message: string }
  | { type: "thinkingModes"; modes: ThinkingMode[]; selected: string | null; effort: string }
  | { type: "tab"; mode: LaunchMode }
  | { type: "homeLoaded"; items: Item[]; pins: string[] }
  | { type: "themesLoaded"; themes: ThemeView[] }
  /** The saved theme in use changed (show, or an apply landed); null when unresolved. */
  | { type: "appearance"; activeId: string | null }
  | { type: "enabledSources"; sources: string[]; webTitle: string | null }
  | { type: "captured"; attachment: Attachment | null }
  | { type: "removeAttachment" }
  | { type: "copyDone"; ok: boolean }
  | { type: "copiedDone" }
  /** Prefix hints shown in earlier sessions. */
  | { type: "hintsLoaded"; modes: readonly Entered[] }
  | { type: "migration"; notice: MigrationNotice | null }
  | { type: "shown" }
  | { type: "hidden" };

export type Effect =
  | {
      type: "search";
      seq: number;
      mode: Mode;
      text: string;
      sources: readonly string[];
      limit?: number;
    }
  | { type: "launch"; itemId: string; admin: boolean }
  /** A feature-defined action on a row (`item_action`): "close" a window, "delete" a clip. */
  | { type: "act"; itemId: string; action: string }
  | { type: "confirm"; commandId: string; token: string; kill: boolean }
  | { type: "kill"; itemId: string }
  | { type: "reveal"; itemId: string }
  | { type: "copyPath"; itemId: string }
  | { type: "copyText"; text: string }
  | { type: "clearCopied"; afterMs: number }
  | {
      type: "ask";
      token: number;
      text: string;
      attachment?: string;
      effort: Effort;
      thinkingMode?: string;
    }
  | { type: "cancelAsk"; token: number }
  | { type: "translate"; token: number; text: string }
  | { type: "cancelTranslate" }
  | { type: "loadThinkingModes" }
  | { type: "loadHome" }
  | { type: "togglePin"; itemId: string }
  | { type: "loadThemes" }
  | { type: "previewTheme"; theme: ThemeView }
  | { type: "revertTheme" }
  | { type: "applyTheme"; patch: AppearancePatch }
  | { type: "webSearch"; text: string }
  | { type: "setThinkingMode"; id: string }
  | { type: "setEffort"; level: string }
  | { type: "saveHinted"; modes: readonly Entered[] }
  | { type: "hide" }
  | { type: "openSettings"; section: string };

export interface Result {
  state: State;
  effects: Effect[];
}

/** A mode reachable by a prefix: how it is typed, shown and searched. The one prefix table. */
export interface ModeDef {
  /** The default until `applyPrefixes` puts the user's own in its place. */
  prefix: string;
  label: string;
  placeholder: string;
  /** Hint-panel description. */
  desc: string;
  /** What the prefix does, shown after it the first time it is typed. */
  hint: string;
  /** Word beside the prefix in the empty bar. Not every mode has one: the bar is too short. */
  word?: string;
  /** Wire mode sent to Rust `search`; query and translate never search. */
  wire: Mode;
  /** Source ids sent to `search`; empty for query and translate, which never search. */
  sources: readonly string[];
  /** Live source ids (launcher://shown); the prefix is offered while one is live. */
  needs: readonly string[];
  /** Rows `search` may return (Rust clamps it to 16); absent means the Rust default. */
  limit?: number;
}

/** Key order is hint order and Ctrl+N order. */
export const MODES: Record<Exclude<LaunchMode, "none">, ModeDef> = {
  find: {
    prefix: "/",
    label: "Open",
    placeholder: "Open an app, file or folder",
    desc: "apps, programs, recent files, files and folders",
    hint: "finds apps, files and folders",
    word: "files",
    wire: "find",
    sources: ["apps", "files", "nlfind", "recent"],
    needs: ["apps"],
  },
  commands: {
    prefix: ">",
    label: "Commands",
    placeholder: "Run a command or web shortcut",
    desc: "system, Windows settings, web shortcuts, media, ports, capture and any program",
    hint: "runs commands, and any program you type",
    word: "commands",
    wire: "command",
    sources: ["syscmd", "web", "media", "ports", "capture", "links", "winsettings", "run"],
    needs: ["syscmd", "web", "media", "ports", "capture", "winsettings", "run"],
  },
  calc: {
    prefix: "=",
    label: "Calc",
    placeholder: "Math, units, currency or time zones",
    desc: "math, units, currency, time zones and developer tools",
    hint: "does math and converts units, currency and time zones",
    word: "math",
    wire: "calc",
    sources: ["math", "devutils"],
    needs: ["math", "devutils"],
  },
  query: {
    prefix: "?",
    label: "Ask",
    placeholder: "Ask anything",
    desc: "your AI providers",
    hint: "asks your AI provider",
    word: "ask",
    wire: "query",
    sources: [],
    needs: ["ask"],
  },
  translate: {
    prefix: "?=",
    label: "Translate",
    placeholder: "Text to translate",
    desc: "text into your language, with your AI providers",
    hint: "translates what you type",
    wire: "query",
    sources: [],
    needs: ["translate"],
  },
  windows: {
    prefix: "@",
    label: "Windows",
    placeholder: "Switch to an open window",
    desc: "open windows",
    hint: "searches open windows",
    word: "windows",
    wire: "windows",
    sources: ["windows"],
    needs: ["windows"],
  },
  snippets: {
    prefix: ";",
    label: "Snippets",
    placeholder: "Paste a saved snippet",
    desc: "saved text snippets",
    hint: "pastes a saved snippet",
    wire: "snippets",
    sources: ["snippets"],
    needs: ["snippets"],
  },
  clipboard: {
    prefix: "<",
    label: "Clipboard",
    placeholder: "Paste from clipboard history",
    desc: "clipboard history",
    hint: "pastes from your clipboard history",
    wire: "clipboard",
    sources: ["clipboard"],
    needs: ["clipboard"],
  },
  emoji: {
    prefix: ":",
    label: "Emoji",
    placeholder: "Find an emoji or symbol",
    desc: "emojis and symbols",
    hint: "finds emojis and symbols",
    wire: "emoji",
    sources: ["emoji"],
    needs: ["emoji"],
    limit: 16,
  },
};

export type Entered = Exclude<LaunchMode, "none">;
const ENTERED = Object.keys(MODES) as Entered[];
const DEFAULT_PREFIXES = ENTERED.map((m) => MODES[m].prefix);

/** Puts the user's prefixes (mode id to symbol, checked by Rust) in `MODES`, defaults elsewhere. */
export function applyPrefixes(map: Record<string, string>): void {
  ENTERED.forEach((m, i) => {
    MODES[m].prefix = map[m] || (DEFAULT_PREFIXES[i] ?? MODES[m].prefix);
  });
}

/** True for the id of a mode a prefix enters. */
export const isEntered = (id: string): id is Entered => id in MODES;

/** The mode among `modes` whose prefix starts `text`; the longest prefix wins (`?=` over `?`). */
const modeOf = (text: string, modes: readonly Entered[]): Entered | undefined => {
  const hits = modes.filter((m) => text.startsWith(MODES[m].prefix));
  return hits.sort((a, b) => MODES[b].prefix.length - MODES[a].prefix.length)[0];
};

/** Ask and Translate: typed text is a message, sent on Enter, never searched. */
export const isConversational = (mode: LaunchMode): boolean =>
  mode === "query" || mode === "translate";

/** Modes the user can enter now, in hint-panel order: those with a live source in `needs`. */
export const availableModes = (enabled: string[] | null): Entered[] =>
  ENTERED.filter((m) => enabled === null || MODES[m].needs.some((n) => enabled.includes(n)));

/** Plain text typed with no prefix: apps plus every feature that answers the command wire. */
export const PLAIN_SEARCH = {
  wire: "command" as const,
  sources: ["apps", "features"] as const,
};

export const initialState = (
  enabledSources: string[] | null = null,
  webTitle: string | null = null,
): State => ({
  mode: "none",
  enabledSources,
  webTitle,
  pending: false,
  enterQueued: null,
  input: "",
  seq: 0,
  askToken: 0,
  items: [],
  home: [],
  homeReady: false,
  pins: [],
  selected: 0,
  query: {
    status: "idle",
    text: "",
    provider: null,
    effort: EFFORT_AUTO,
    error: null,
    errorCode: null,
    thinking: false,
    model: null,
    reasoning: true,
  },
  thinkingModes: { modes: [], selected: null },
  pendingConfirm: null,
  armed: false,
  sheet: false,
  copied: false,
  copyFailed: false,
  visible: false,
  attachment: null,
  notice: null,
  migration: null,
  migrationSeen: false,
  hinted: null,
  firstHint: null,
  theme: freshTheme(null),
  translate: freshTranslate(0),
});

const out = (state: State, ...effects: Effect[]): Result => ({ state, effects });

/** The blank `all` tab: none mode, nothing typed. It lists `home` instead of searching. */
const isHome = (s: State): boolean => s.mode === "none" && s.input.trim() === "";

/** Set mode and input; every mode but query searches (none only for non-blank text). */
function search(s: State, mode: LaunchMode, input: string): Result {
  const next: State = {
    ...s,
    mode,
    input,
    selected: 0,
    pendingConfirm: null,
    armed: false,
    pending: false,
    enterQueued: null,
  };
  if (isConversational(mode)) return out({ ...next, items: [] });
  if (isHome(next)) {
    const state = { ...next, items: next.home };
    return isHome(s) ? out(state) : out(state, { type: "loadHome" });
  }
  const themeText = themeQuery(next);
  if (themeText !== null) return pickThemes(s, next, themeText);
  const def: Pick<ModeDef, "wire" | "sources" | "limit"> =
    mode === "none" ? PLAIN_SEARCH : MODES[mode];
  const { wire, sources, limit } = def;
  const seq = s.seq + 1;
  // Plain text shows the fallback rows at once, under the previous results until new ones land.
  const kept = s.mode === "none" && !isHome(s) ? s.items.filter((i) => i.source !== "ui") : [];
  const items = mode === "none" ? [...kept, ...fallbackRows(next)] : next.items;
  return out(
    { ...next, items, seq, pending: true },
    { type: "search", seq, mode: wire, text: input, sources, limit },
  );
}

/** Text after `theme` when the input opens the quick pick (Commands tab), else null. */
function themeQuery(s: State): string | null {
  if (s.mode !== "commands") return null;
  const m = /^theme(?:\s+(.*))?$/i.exec(s.input.trimStart());
  return m ? (m[1] ?? "").trim() : null;
}

/** Rows of the quick pick: themes matching `text`, the saved one tagged current. */
function themeRows(s: State, text: string): Item[] {
  return filterThemes(s.theme.list ?? [], text, "all").map((t) => ({
    id: `theme:${t.id}`,
    kind: "choice",
    title: t.name,
    subtitle: "",
    icon: null,
    score: 0,
    source: THEME_SOURCE,
    actions: [{ type: "primary" }],
    payload: { theme: t, current: t.id === s.theme.activeId },
  }));
}

const currentAt = (items: Item[]): number =>
  Math.max(
    0,
    items.findIndex((i) => themeRow(i)?.current),
  );

/** Shows the quick pick's rows instead of searching; asks for the theme list once. */
function pickThemes(prev: State, next: State, text: string): Result {
  const items = themeRows(next, text);
  // Opening lands on the saved theme; filtering lands on the first match.
  const selected = themeQuery(prev) === null ? currentAt(items) : 0;
  const load = next.theme.list === null && !next.theme.loading;
  const effects: Effect[] = load ? [{ type: "loadThemes" }] : [];
  const theme = load ? { ...next.theme, loading: true } : next.theme;
  // seq moves on so results of earlier keystrokes (t, th...) are dropped.
  return { state: { ...next, theme, items, selected, seq: prev.seq + 1 }, effects };
}

/** Enter or click applies a theme and its scheme; Ctrl+Enter saves its variant slot only. */
function applyThemeRow(s: State, t: ThemeView, withScheme: boolean): Result {
  const scheme = withScheme ? { scheme: t.dark ? ("dark" as const) : ("light" as const) } : {};
  const patch: AppearancePatch =
    slotOf(t) === "darkTheme" ? { darkTheme: t.id, ...scheme } : { lightTheme: t.id, ...scheme };
  return out({ ...s, theme: { ...s.theme, painted: t.id } }, { type: "applyTheme", patch });
}

/** Rust cancels a translation in flight; its late reply is dropped by token or status. */
const stopTranslate = (s: State): Effect[] =>
  s.translate.status === "busy" ? [{ type: "cancelTranslate" }] : [];

function switchMode(s: State, mode: LaunchMode, input: string): Result {
  const cancel: Effect[] =
    s.query.status === "streaming" ? [{ type: "cancelAsk", token: s.askToken }] : [];
  const cleared: State = {
    ...s,
    items: [],
    attachment: null,
    notice: null,
    firstHint: null,
    translate: freshTranslate(s.translate.token),
    query: {
      ...s.query,
      status: "idle",
      text: "",
      provider: null,
      error: null,
      errorCode: null,
      thinking: false,
      model: null,
    },
  };
  const r = search(cleared, mode, input);
  const load: Effect[] = mode === "query" ? [{ type: "loadThinkingModes" }] : [];
  return {
    state: r.state,
    effects: [...cancel, ...stopTranslate(s), ...r.effects, ...load],
  };
}

/** A two-character prefix mode (`?=`), else undefined. */
const twoChar = (m: Entered | undefined): Entered | undefined =>
  m && MODES[m].prefix.length === 2 ? m : undefined;

/** The mode a text change enters by its prefix, and the text after the prefix. */
function prefixed(s: State, text: string): { mode: Entered; rest: string } | undefined {
  const modes = availableModes(s.enabledSources);
  if (s.input === "") {
    // `?` entered Ask; `=` typed next completes `?=`.
    const cur = s.mode === "none" ? undefined : MODES[s.mode].prefix;
    const held = cur === undefined ? undefined : twoChar(modeOf(cur + text, modes));
    if (held && held !== s.mode) return { mode: held, rest: text.slice(1) };
    // A prefix counts as the first characters into an empty field, typed or pasted.
    const m = modeOf(text, modes);
    return m && { mode: m, rest: text.slice(MODES[m].prefix.length) };
  }
  // With Ask off `?` stays text; `=` typed next still completes `?=`.
  const m = s.mode === "none" && s.input.length === 1 ? twoChar(modeOf(text, modes)) : undefined;
  return m && { mode: m, rest: text.slice(MODES[m].prefix.length) };
}

/** Shows what a prefix does the first time it is typed. */
function hintOnce(r: Result, mode: Entered): Result {
  const { hinted } = r.state;
  if (hinted === null || hinted.includes(mode)) return r;
  const modes = [...hinted, mode];
  return {
    state: { ...r.state, hinted: modes, firstHint: mode },
    effects: [...r.effects, { type: "saveHinted", modes }],
  };
}

function textChange(s: State, text: string): Result {
  const target = prefixed(s, text);
  if (target) return hintOnce(switchMode(s, target.mode, target.rest), target.mode);
  if (isConversational(s.mode)) return out({ ...s, input: text, armed: false, notice: null });
  return search({ ...s, notice: null }, s.mode, text);
}

function move(s: State, delta: number): Result {
  const n = s.items.length;
  if (n === 0) return out(s);
  return out({ ...s, selected: (s.selected + delta + n) % n, armed: true });
}

/** Translate's Enter: sends the text once; Enter again on the shown result copies Natural. */
function enterTranslate(s: State): Result {
  const text = s.input.trim();
  const t = s.translate;
  if (!text || (t.status === "busy" && t.text === text)) return out(s);
  if (t.status === "done" && t.text === text) return copyTranslation(s, "natural");
  const token = t.token + 1;
  return out(
    { ...s, notice: null, translate: { ...freshTranslate(token), status: "busy", text } },
    { type: "translate", token, text },
  );
}

/** Copies one rendering of the shown translation. */
function copyTranslation(s: State, part: TranslatePart): Result {
  const r = s.translate.result;
  if (!r) return out(s);
  const text = part === "natural" ? r.conversational : r.strict;
  const next: State = { ...s, translate: { ...s.translate, copiedPart: part } };
  return copied(next, { type: "copyText", text });
}

/** True when a translate reply answers the request in flight. */
const liveTranslate = (s: State, token: number): boolean =>
  s.translate.status === "busy" && token === s.translate.token;

function enter(s: State): Result {
  if (s.mode === "translate") return enterTranslate(s);
  if (s.mode === "query") {
    const att = s.attachment;
    // Blocked text is never sent; the Rust ask path refuses it as well.
    if (att?.blocked) return out(s);
    const text = s.input.trim() || (att ? DEFAULT_QUESTION : "");
    if (!text) return out(s);
    const token = s.askToken + 1;
    const cancel: Effect[] =
      s.query.status === "streaming" ? [{ type: "cancelAsk", token: s.askToken }] : [];
    return out(
      {
        ...s,
        askToken: token,
        armed: false,
        notice: null,
        query: {
          ...s.query,
          status: "streaming",
          text: "",
          provider: null,
          error: null,
          errorCode: null,
          thinking: false,
          model: null,
        },
      },
      ...cancel,
      {
        type: "ask",
        token,
        text,
        attachment: att?.preview,
        effort: effectiveEffort(
          selectedMode(s.thinkingModes.modes, s.thinkingModes.selected)?.efforts ?? [],
          s.query.effort,
        ),
        thinkingMode: s.thinkingModes.selected ?? undefined,
      },
    );
  }
  // The rows still belong to earlier text: run Enter on this search's results instead.
  if (s.pending) return out({ ...s, enterQueued: "open" });
  return openSelected(s, "open");
}

const uiRow = (id: string, title: string, glyph: string): Item => ({
  id,
  kind: "command",
  title,
  subtitle: "",
  icon: { type: "glyph", value: glyph },
  score: 0,
  source: "ui",
  actions: [{ type: "primary" }],
  payload: null,
});

/** C6 rows appended after plain-text results: Find, Web (when a web shortcut exists) and Ask. */
function fallbackRows(s: State): Item[] {
  const text = s.input.trim();
  const sel = s.thinkingModes.modes.find((m) => m.id === s.thinkingModes.selected);
  const ai = sel ? `${sel.providerLabel} · ${sel.model}` : "your AI";
  const rows: Item[] = [];
  if (availableModes(s.enabledSources).includes("find")) {
    rows.push(uiRow("ui:find", `Find files named “${text}”`, MODES.find.prefix));
  }
  if (s.webTitle !== null) {
    rows.push(uiRow("ui:web", `Search ${s.webTitle} for “${text}”`, "↗"));
  }
  if (s.enabledSources === null || s.enabledSources.includes("ask")) {
    rows.push(uiRow("ui:ask", `Ask ${ai}: “${text}”`, MODES.query.prefix));
  }
  return rows;
}

/** Enter on a fallback row; Ctrl+Enter and Ctrl+Shift+Enter do nothing there. */
function openFallback(s: State, id: string): Result {
  switch (id) {
    case "ui:find":
      return switchMode(s, "find", s.input);
    case "ui:web":
      return out(s, { type: "webSearch", text: s.input.trim() });
    case "ui:ask": {
      const entered = switchMode(s, "query", s.input);
      const sent = enter(entered.state);
      return { state: sent.state, effects: [...entered.effects, ...sent.effects] };
    }
    default:
      return out(s);
  }
}

type Intent = "open" | "location" | "admin";

/** Enter on the selected row, shared by keyboard and mouse activation. */
function openSelected(s: State, intent: Intent): Result {
  const item = s.items[s.selected];
  if (!item) return out(s);
  const pick = themeRow(item);
  if (pick) return intent === "admin" ? out(s) : applyThemeRow(s, pick.theme, intent === "open");
  if (item.source === "ui") return intent === "open" ? openFallback(s, item.id) : out(s);
  if (intent === "admin") {
    // Rust lists Admin only for apps and exe/msi programs off removable drives.
    if (!item.actions.some((a) => a.type === "admin")) return out(s);
    return out(s, { type: "launch", itemId: item.id, admin: true });
  }
  if (intent === "location") {
    // Rust lists Location only for apps and files; commands, math and links have none.
    if (!item.actions.some((a) => a.type === "location")) return out(s);
    return out(s, { type: "reveal", itemId: item.id });
  }
  const pending = s.pendingConfirm;
  if (pending && pending.commandId === item.id) {
    return out(
      { ...s, pendingConfirm: null },
      {
        type: "confirm",
        commandId: item.id,
        token: pending.token,
        kill: item.kind === "process",
      },
    );
  }
  // Symbol, clip and snippet rows paste on Enter (Rust returns Paste); their copy is Ctrl+Shift+C.
  const value = PASTE_KINDS.has(item.kind) ? null : resultValue(item);
  if (value !== null) return copied(s, { type: "copyText", text: value });
  return out(s, { type: "launch", itemId: item.id, admin: false });
}

function onEscape(s: State): Result {
  if (s.migration) return out({ ...s, migration: null });
  if (s.translate.status === "busy") {
    return out({ ...s, translate: freshTranslate(s.translate.token) }, ...stopTranslate(s));
  }
  if (s.query.status === "streaming") {
    return out(
      { ...s, query: { ...s.query, status: "idle" } },
      { type: "cancelAsk", token: s.askToken },
    );
  }
  // First Esc in the quick pick puts the saved look back; the next one clears the input.
  if (themeQuery(s) !== null && s.theme.painted !== s.theme.activeId) {
    return out({ ...s, theme: { ...s.theme, painted: s.theme.activeId } }, { type: "revertTheme" });
  }
  if (s.input !== "") return textChange(s, "");
  return out(s, { type: "hide" });
}

/** Select the next thinking mode (wraps); persisted through setThinkingMode. */
function cycleThinking(s: State): Result {
  const { modes, selected } = s.thinkingModes;
  if (modes.length < 2) return out(s);
  const at = Math.max(
    0,
    modes.findIndex((m) => m.id === selected),
  );
  const next = modes[(at + 1) % modes.length];
  if (!next) return out(s);
  return out(
    { ...s, thinkingModes: { modes, selected: next.id } },
    { type: "setThinkingMode", id: next.id },
  );
}

/** The copy itself; "Copied" shows only once the shell reports it landed (`copyDone`). */
const copied = (s: State, copy: Effect): Result => out(s, copy);

const PASTE_KINDS: ReadonlySet<ItemKind> = new Set(["symbol", "clip", "snippet"]);

/** Text a Commands result copies (`payload.value` when it has a copy action), else null. */
function resultValue(item: Item | undefined): string | null {
  if (!item?.actions.some((a) => a.type === "copyResult")) return null;
  const v = (item.payload as { value?: unknown } | null)?.value;
  return typeof v === "string" ? v : null;
}

/** Select a tab (`none` is all), carrying typed text; a disabled or the current tab does nothing. */
function goMode(s: State, mode: LaunchMode): Result {
  if (mode === s.mode) return out(s);
  if (mode !== "none" && !availableModes(s.enabledSources).includes(mode)) return out(s);
  return switchMode(s, mode, s.input);
}

/** Ctrl+Tab and Ctrl+Shift+Tab: the next or previous tab, `all` first, wrapping. */
function cycleTab(s: State, delta: number): Result {
  const tabs: LaunchMode[] = ["none", ...availableModes(s.enabledSources)];
  const at = Math.max(0, tabs.indexOf(s.mode));
  const next = tabs[(at + delta + tabs.length) % tabs.length];
  return next ? goMode(s, next) : out(s);
}

function key(s: State, k: KeyInput): Result {
  const id = idFor(s.mode, k);
  // Any key the table does not handle (Left, Right, Home, End...) ends "arrowed to a result".
  if (!id) return s.armed ? out({ ...s, armed: false }) : out(s);
  if (s.sheet) {
    // The sheet covers the body: only its toggles and Esc act.
    return id === "sheet" || id === "sheetAlt" || id === "back"
      ? out({ ...s, sheet: false })
      : out(s);
  }
  // While `pending` the rows belong to earlier text: no shortcut may act on them.
  const item = s.pending ? undefined : s.items[s.selected];
  switch (id) {
    case "sheet":
    case "sheetAlt":
      return out({ ...s, sheet: true });
    case "down":
      return move(s, 1);
    case "up":
      return move(s, -1);
    case "open":
    case "ask":
    case "focus":
    case "paste":
    case "translate":
      return enter(s);
    // While `pending` the rows belong to earlier text: act on this search's results instead.
    case "location":
      return s.pending ? out({ ...s, enterQueued: "location" }) : openSelected(s, "location");
    case "admin":
      return s.pending ? out({ ...s, enterQueued: "admin" }) : openSelected(s, "admin");
    case "themeSlot":
      return themeRow(item) ? openSelected(s, "location") : out(s);
    case "tabNext":
      return cycleTab(s, 1);
    case "tabPrev":
      return cycleTab(s, -1);
    case "model":
      return cycleThinking(s);
    case "back":
      return onEscape(s);
    case "kill":
      // Only after an arrow moved the selection; until then Delete edits text.
      return s.armed && item?.kind === "process"
        ? out(s, { type: "kill", itemId: item.id })
        : out(s);
    case "leave":
      // Empty input inside a mode: step back out to the all tab.
      return s.input === "" && s.mode !== "none" ? goMode(s, "none") : out(s);
    case "closeWindow":
      return item?.kind === "window"
        ? out(s, { type: "act", itemId: item.id, action: "close" })
        : out(s);
    case "forgetClip":
      // Like kill: only after an arrow moved the selection; until then Delete edits text.
      return s.armed && item?.kind === "clip"
        ? out(s, { type: "act", itemId: item.id, action: "delete" })
        : out(s);
    case "copyAlt": {
      if (s.mode === "translate") return copyTranslation(s, "literal");
      const value = resultValue(item);
      return value === null ? out(s) : copied(s, { type: "copyText", text: value });
    }
    case "copyPath":
      return item?.id.startsWith("file:")
        ? copied(s, { type: "copyPath", itemId: item.id })
        : out(s);
    case "copyAnswer":
      return s.query.text === "" ? out(s) : copied(s, { type: "copyText", text: s.query.text });
    case "removeAttachment":
      return s.attachment ? out({ ...s, attachment: null, notice: null }) : out(s);
    case "effort": {
      const { modes, selected } = s.thinkingModes;
      const level = nextEffort(selectedMode(modes, selected)?.efforts ?? [], s.query.effort);
      if (level === null) return out(s);
      return out({ ...s, query: { ...s.query, effort: level } }, { type: "setEffort", level });
    }
    case "openSettings":
      return out(s, { type: "openSettings", section: "general" });
    case "pin":
      return item && isPinnable(item) ? out(s, { type: "togglePin", itemId: item.id }) : out(s);
    default: {
      const target = ENTERED.find((m) => id === `go:${m}`);
      return target ? goMode(s, target) : out(s);
    }
  }
}

function ask(s: State, token: number, e: AskEvent): Result {
  const q = s.query;
  if (q.status !== "streaming" || token !== s.askToken) return out(s);
  switch (e.type) {
    case "started":
      return out({
        ...s,
        query: { ...q, provider: e.provider, model: e.model, reasoning: e.reasoning ?? true },
      });
    case "fallback":
      return out({ ...s, query: { ...q, provider: e.to } });
    case "thinking":
      return out({ ...s, query: { ...q, thinking: true } });
    case "delta":
      return out({ ...s, query: { ...q, thinking: false, text: q.text + e.text } });
    case "done":
      return out({ ...s, query: { ...q, status: "done", provider: e.provider } });
    case "error": {
      const errored: State = {
        ...s,
        query: { ...q, status: "error", error: e.message, errorCode: e.code, thinking: false },
      };
      return e.code === "no_provider" || e.code === "query_disabled"
        ? out(errored, { type: "openSettings", section: "providers" })
        : out(errored);
    }
  }
}

function outcome(s: State, commandId: string, o: Outcome): Result {
  return outcomeOf({ ...s, notice: null }, commandId, o);
}

/**
 * `hideLauncher` falls to the default: Rust already hid the bar when it answered (commands/launch.rs
 * hide_after). Hiding again here would close the next bar the user opens, because the hidden page
 * handles the answer only when the next show resumes it.
 */
function outcomeOf(s: State, commandId: string, o: Outcome): Result {
  switch (o.type) {
    case "needsConfirm":
      return out({ ...s, pendingConfirm: { commandId, token: o.token } });
    case "showItems":
      return out({ ...s, items: o.items, selected: 0, pendingConfirm: null, armed: false });
    default:
      return out({ ...s, pendingConfirm: null });
  }
}

/**
 * Keeps the painted theme in step with the quick pick: a newly selected row previews once, and
 * leaving the quick pick with an unsaved look puts the saved theme back.
 */
function settleTheme(r: Result): Result {
  const { state: s } = r;
  const t = s.theme;
  if (themeQuery(s) === null) {
    if (t.painted === t.activeId && t.seen === null) return r;
    const effects: Effect[] =
      t.painted === t.activeId ? r.effects : [...r.effects, { type: "revertTheme" }];
    return { state: { ...s, theme: { ...t, painted: t.activeId, seen: null } }, effects };
  }
  const theme = themeRow(s.items[s.selected])?.theme;
  if (!theme || theme.id === t.seen) return r;
  if (theme.id === t.painted) {
    return { state: { ...s, theme: { ...t, seen: theme.id } }, effects: r.effects };
  }
  return {
    state: { ...s, theme: { ...t, seen: theme.id, painted: theme.id } },
    effects: [...r.effects, { type: "previewTheme", theme }],
  };
}

/** Pure reducer: next state plus effects for the shell to run. */
export function reduce(s: State, ev: Event): Result {
  return settleTheme(step(s, ev));
}

function step(s: State, ev: Event): Result {
  switch (ev.type) {
    case "key":
      return key(s, ev.key);
    case "activate":
      if (!s.items[ev.index]) return out(s);
      return openSelected(
        { ...s, selected: ev.index },
        ev.ctrl && ev.shift ? "admin" : ev.ctrl ? "location" : "open",
      );
    case "text":
      return textChange(s, ev.text);
    case "results": {
      if (ev.seq !== s.seq || isConversational(s.mode) || isHome(s)) return out(s);
      const next: State = {
        ...s,
        items: s.mode === "none" ? [...ev.items, ...fallbackRows(s)] : ev.items,
        selected: 0,
        armed: false,
        pending: false,
        enterQueued: null,
      };
      if (s.enterQueued === "open") return enter(next);
      return s.enterQueued ? openSelected(next, s.enterQueued) : out(next);
    }
    case "searchFailed":
      return ev.seq === s.seq ? out({ ...s, pending: false, enterQueued: null }) : out(s);
    case "ask":
      return ask(s, ev.token, ev.event);
    case "translated":
      return liveTranslate(s, ev.token)
        ? out({ ...s, translate: { ...s.translate, status: "done", result: ev.result } })
        : out(s);
    case "translateFailed": {
      if (!liveTranslate(s, ev.token)) return out(s);
      const failed: State = {
        ...s,
        translate: { ...s.translate, status: "error", error: ev.message, errorCode: ev.code },
      };
      return ev.code === "no_provider"
        ? out(failed, { type: "openSettings", section: "providers" })
        : out(failed);
    }
    case "copyTranslation":
      return copyTranslation(s, ev.part);
    case "outcome":
      return outcome(s, ev.commandId, ev.outcome);
    case "actionFailed":
      return out({ ...s, pendingConfirm: null, notice: ev.message });
    case "captured":
      return s.enabledSources === null || s.enabledSources.includes("ask")
        ? out(
            {
              ...s,
              mode: "query",
              input: "",
              items: [],
              selected: 0,
              armed: false,
              pendingConfirm: null,
              attachment: ev.attachment,
              notice: ev.attachment ? null : "No text selected",
            },
            { type: "loadThinkingModes" },
          )
        : out(s);
    case "removeAttachment":
      return out({ ...s, attachment: null, notice: null });
    case "copyDone":
      return ev.ok
        ? out(
            { ...s, copied: true, copyFailed: false },
            { type: "clearCopied", afterMs: COPIED_MS },
          )
        : out(
            { ...s, copied: false, copyFailed: true },
            { type: "clearCopied", afterMs: COPIED_MS },
          );
    case "copiedDone":
      return out({ ...s, copied: false, copyFailed: false });
    case "thinkingModes": {
      const next: State = {
        ...s,
        thinkingModes: { modes: ev.modes, selected: ev.selected },
        query: { ...s.query, effort: ev.effort },
      };
      // The Ask fallback row names the chosen model; rebuild it when the modes arrive.
      const plainText = next.mode === "none" && !isHome(next);
      const items = plainText
        ? [...next.items.filter((i) => i.source !== "ui"), ...fallbackRows(next)]
        : next.items;
      return out({ ...next, items });
    }
    case "tab":
      return goMode(s, ev.mode);
    case "homeLoaded": {
      const home = ev.items;
      const pins = ev.pins;
      if (!isHome(s)) return out({ ...s, home, pins, homeReady: true });
      // Follow the selected item when a pin moves it; else keep the index, clamped.
      const keptId = s.items[s.selected]?.id;
      const at = home.findIndex((i) => i.id === keptId);
      const selected = at >= 0 ? at : Math.min(s.selected, Math.max(0, home.length - 1));
      return out({ ...s, home, pins, homeReady: true, items: home, selected });
    }
    case "themesLoaded": {
      const base: State = { ...s, theme: { ...s.theme, list: ev.themes, loading: false } };
      const text = themeQuery(base);
      if (text === null) return out(base);
      const items = themeRows(base, text);
      return out({ ...base, items, selected: currentAt(items) });
    }
    case "appearance": {
      const theme = { ...s.theme, activeId: ev.activeId, painted: ev.activeId };
      const base: State = { ...s, theme };
      const text = themeQuery(base);
      return text === null ? out(base) : out({ ...base, items: themeRows(base, text) });
    }
    case "enabledSources": {
      const load: Effect[] =
        ev.sources.includes("ask") && s.thinkingModes.modes.length === 0
          ? [{ type: "loadThinkingModes" }]
          : [];
      return out({ ...s, enabledSources: ev.sources, webTitle: ev.webTitle }, ...load);
    }
    case "migration":
      return ev.notice && !s.migrationSeen
        ? out({ ...s, migration: ev.notice, migrationSeen: true })
        : out(s);
    case "hintsLoaded":
      return out({ ...s, hinted: ev.modes });
    case "shown":
      return out(
        {
          ...initialState(s.enabledSources, s.webTitle),
          migration: s.migration,
          migrationSeen: s.migrationSeen,
          hinted: s.hinted,
          thinkingModes: s.thinkingModes,
          query: { ...initialState(s.enabledSources, s.webTitle).query, effort: s.query.effort },
          home: s.home,
          homeReady: s.homeReady,
          pins: s.pins,
          items: s.home,
          seq: s.seq,
          askToken: s.askToken,
          visible: true,
          theme: freshTheme(s.theme.activeId),
          translate: freshTranslate(s.translate.token),
        },
        { type: "loadHome" },
      );
    case "hidden": {
      // Hiding mid-preview puts the saved theme back.
      const effects: Effect[] = [
        ...(s.query.status === "streaming"
          ? [{ type: "cancelAsk", token: s.askToken } as const]
          : []),
        ...stopTranslate(s),
        ...(s.theme.painted === s.theme.activeId ? [] : [{ type: "revertTheme" } as const]),
      ];
      return {
        state: {
          ...initialState(s.enabledSources, s.webTitle),
          migration: s.migration,
          migrationSeen: s.migrationSeen,
          hinted: s.hinted,
          thinkingModes: s.thinkingModes,
          query: { ...initialState(s.enabledSources, s.webTitle).query, effort: s.query.effort },
          home: s.home,
          homeReady: s.homeReady,
          pins: s.pins,
          items: s.home,
          seq: s.seq,
          askToken: s.askToken,
          theme: freshTheme(s.theme.activeId),
          translate: freshTranslate(s.translate.token),
        },
        effects,
      };
    }
  }
}
