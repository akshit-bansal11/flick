// Pure state of the snip overlay: idle -> selecting -> working -> result | error. The component runs
// the `job` the reducer makes and feeds the outcome back; Esc sets `closing`, which calls snip_close.
import {
  centred,
  clampPoint,
  isUsable,
  moved,
  type Point,
  type Rect,
  rectBetween,
  resized,
  type Size,
  STEP,
  STEP_FINE,
} from "./geometry";
import { type Job, MODES, type SnipError, type SnipMode, type SnipResult } from "./types";

/** How long a toast card stays up unless hovered or focused. */
export const TOAST_MS = 1500;

/** How long a Copy button shows "Copied" before it reverts. */
export const COPIED_MS = 1500;

export type Phase = "waiting" | "idle" | "selecting" | "working" | "result" | "error";

export interface State {
  /** Counts captures, so the scrim and card replay their entrance for each one. */
  epoch: number;
  phase: Phase;
  mode: SnipMode;
  screen: Size;
  /** The selection; null until a drag or a keyboard move makes one. */
  rect: Rect | null;
  /** Where the current drag started. */
  anchor: Point | null;
  /** Colour mode: the pixel under the pointer or the keyboard cursor. */
  point: Point | null;
  job: Job | null;
  result: SnipResult | null;
  error: SnipError | null;
  /** Esc was pressed: the component calls snip_close once. */
  closing: boolean;
}

export const initialState: State = {
  epoch: 0,
  phase: "waiting",
  mode: "copy",
  screen: { w: 0, h: 0 },
  rect: null,
  anchor: null,
  point: null,
  job: null,
  result: null,
  error: null,
  closing: false,
};

export interface KeyInput {
  key: string;
  ctrl: boolean;
  shift: boolean;
}

export type Event =
  | { type: "start"; mode: SnipMode; screen: Size }
  | { type: "down"; point: Point }
  | { type: "move"; point: Point }
  | { type: "up" }
  | { type: "key"; key: KeyInput }
  | { type: "done"; id: number; result: SnipResult }
  | { type: "fail"; error: SnipError; id?: number }
  | { type: "retry"; force: boolean }
  | { type: "ask" }
  | { type: "again" }
  | { type: "close" };

const ARROWS: Record<string, readonly [number, number]> = {
  ArrowLeft: [-1, 0],
  ArrowRight: [1, 0],
  ArrowUp: [0, -1],
  ArrowDown: [0, 1],
};

const middle = (s: Size): Point => ({ x: Math.floor(s.w / 2), y: Math.floor(s.h / 2) });

/** Starts a job from the current selection (or colour point). */
function work(s: State, mode: SnipMode = s.mode, force = false): State {
  const id = (s.job?.id ?? 0) + 1;
  return {
    ...s,
    phase: "working",
    anchor: null,
    result: null,
    error: null,
    job: { id, mode, rect: s.rect, point: s.point, force },
  };
}

const picking = (s: State) => s.phase === "idle" || s.phase === "selecting";

/** Whether a card (skeleton, result, toast or error) is on screen; Ask hides the overlay instead. */
export const showsCard = (s: State) =>
  s.phase === "error" ||
  (s.phase === "result" && s.result?.kind !== "asked") ||
  (s.phase === "working" && s.job?.mode === "translate");

const close = (s: State): State => (s.closing ? s : { ...s, closing: true });

function key(s: State, k: KeyInput): State {
  if (k.key === "Escape") return close(s);
  if (!picking(s)) return s;
  if (k.key === "Tab") {
    const at = MODES.indexOf(s.mode);
    const mode = MODES[(at + (k.shift ? MODES.length - 1 : 1)) % MODES.length] ?? s.mode;
    return { ...s, mode, point: mode === "colour" ? (s.point ?? middle(s.screen)) : s.point };
  }
  if (k.key === "Enter") {
    if (s.mode === "colour") return work({ ...s, point: s.point ?? middle(s.screen) });
    return work({ ...s, rect: s.rect ?? centred(s.screen) });
  }
  const arrow = ARROWS[k.key];
  if (!arrow) return s;
  const step = k.ctrl ? STEP_FINE : STEP;
  const [dx, dy] = [arrow[0] * step, arrow[1] * step];
  if (s.mode === "colour") {
    const p = s.point ?? middle(s.screen);
    return { ...s, point: clampPoint({ x: p.x + dx, y: p.y + dy }, s.screen) };
  }
  const base = s.rect ?? centred(s.screen);
  const rect = k.shift ? resized(base, dx, dy, s.screen) : moved(base, dx, dy, s.screen);
  return { ...s, phase: "selecting", anchor: null, rect };
}

export function reduce(s: State, e: Event): State {
  switch (e.type) {
    case "start":
      return {
        ...initialState,
        epoch: s.epoch + 1,
        phase: "idle",
        mode: e.mode,
        screen: e.screen,
        point: e.mode === "colour" ? middle(e.screen) : null,
      };
    case "down":
      if (!picking(s)) return s;
      if (s.mode === "colour") return work({ ...s, point: clampPoint(e.point, s.screen) });
      return { ...s, phase: "selecting", anchor: e.point, rect: null };
    case "move":
      if (s.anchor) return { ...s, rect: rectBetween(s.anchor, e.point, s.screen) };
      if (!(s.mode === "colour" && picking(s))) return s;
      return { ...s, point: clampPoint(e.point, s.screen) };
    case "up":
      if (!s.anchor) return s;
      return s.rect && isUsable(s.rect)
        ? work(s)
        : { ...s, phase: "idle", anchor: null, rect: null };
    case "key":
      return key(s, e.key);
    case "done":
      if (s.job?.id !== e.id || s.phase !== "working") return s;
      // Ask hands the snip to the bar: the overlay closes through the same blank-then-hide path.
      return { ...s, phase: "result", result: e.result, closing: e.result.kind === "asked" };
    case "fail":
      if (e.error.code === "cancelled" || (e.id !== undefined && e.id !== s.job?.id)) return s;
      return { ...s, phase: "error", anchor: null, error: e.error };
    case "retry":
      return s.phase === "error" && s.job ? work(s, s.job.mode, e.force) : s;
    case "ask":
      return s.phase === "result" && s.rect ? work(s, "ask") : s;
    case "again":
      return { ...s, phase: "idle", anchor: null, rect: null, result: null, error: null };
    case "close":
      return close(s);
  }
}
