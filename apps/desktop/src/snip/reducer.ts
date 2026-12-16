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
  windowAt,
} from "./geometry";
import {
  type Area,
  type ColourFormat,
  isAi,
  type Job,
  type SnipError,
  type SnipKind,
  type SnipResult,
  type SnipSession,
  type Target,
  type VideoFile,
  type VideoProgress,
  type VideoResult,
} from "./types";

/** How long a toast card stays up unless hovered or focused. */
export const TOAST_MS = 1500;

export type Phase = "waiting" | "idle" | "selecting" | "working" | "result" | "error";

export interface State {
  /** Counts captures, so the scrim and card replay their entrance for each one. */
  epoch: number;
  phase: Phase;
  kind: SnipKind;
  area: Area;
  colourFormat: ColourFormat;
  screen: Size;
  /** Capturable windows, front first. */
  windows: Rect[];
  /** Window area: the window under the pointer. */
  hover: number | null;
  /** The selection; null until a drag or a keyboard move makes one. */
  rect: Rect | null;
  /** Where the current drag started. */
  anchor: Point | null;
  /** Colour: the pixel under the pointer or the keyboard cursor. */
  point: Point | null;
  job: Job | null;
  result: SnipResult | null;
  error: SnipError | null;
  /** Recording to AI: the recording its card is about, and what happens to it now. */
  video: VideoFile | null;
  stage: VideoProgress["stage"] | null;
  /** Esc was pressed: the component calls snip_close once. */
  closing: boolean;
}

export const initialState: State = {
  epoch: 0,
  phase: "waiting",
  kind: "text",
  area: "rectangle",
  colourFormat: "hex",
  screen: { w: 0, h: 0 },
  windows: [],
  hover: null,
  rect: null,
  anchor: null,
  point: null,
  job: null,
  result: null,
  error: null,
  video: null,
  stage: null,
  closing: false,
};

export interface KeyInput {
  key: string;
  ctrl: boolean;
  shift: boolean;
}

export type Event =
  | { type: "start"; session: SnipSession }
  | { type: "down"; point: Point }
  | { type: "move"; point: Point }
  | { type: "up" }
  | { type: "key"; key: KeyInput }
  | { type: "done"; id: number; result: SnipResult }
  | { type: "fail"; error: SnipError; id?: number }
  | { type: "again" }
  /** Runs the failed job again; `force` sends past a protected or unchecked warning. */
  | { type: "rerun"; force: boolean }
  | { type: "video"; progress: VideoProgress; screen: Size }
  | { type: "videoDone"; done: VideoResult; screen: Size }
  | { type: "close" };

const ARROWS: Record<string, readonly [number, number]> = {
  ArrowLeft: [-1, 0],
  ArrowRight: [1, 0],
  ArrowUp: [0, -1],
  ArrowDown: [0, 1],
};

const middle = (s: Size): Point => ({ x: Math.floor(s.w / 2), y: Math.floor(s.h / 2) });

/** Starts a job on `rect` (the area shown) with `target` (what the shell takes). */
function work(s: State, rect: Rect | null, target: Target | null): State {
  const id = (s.job?.id ?? 0) + 1;
  const { kind, point, colourFormat } = s;
  return {
    ...s,
    phase: "working",
    anchor: null,
    rect,
    result: null,
    error: null,
    job: { id, kind, target, rect, point, colourFormat, force: false },
  };
}

const onRect = (s: State, rect: Rect) => work(s, rect, { rect });
const onWindow = (s: State, i: number) => work(s, s.windows[i] ?? null, { window: i });
const onScreen = (s: State) => work(s, { x: 0, y: 0, ...s.screen }, "screen");
const onPoint = (s: State, point: Point) => work({ ...s, point }, null, null);

const picking = (s: State) => s.phase === "idle" || s.phase === "selecting";

/** Whether a card is on screen: a toast, an error, or an AI card (shown while it works too). */
export const showsCard = (s: State) =>
  s.phase === "error" ||
  s.phase === "result" ||
  (s.phase === "working" && (isAi(s.kind) || s.video !== null));

/** The Recording to AI card for `file`: the current one, or a fresh card for a new recording. */
function videoCard(s: State, file: VideoFile, screen: Size): State {
  if (s.video?.path === file.path) return s;
  return { ...initialState, epoch: s.epoch + 1, kind: "ai_video", screen, video: file };
}

const close = (s: State): State => (s.closing ? s : { ...s, closing: true });

/** Tab: rectangle and window take turns; colour has no areas. */
function nextArea(s: State): State {
  if (s.kind === "colour") return s;
  const area: Area = s.area === "window" ? "rectangle" : "window";
  return { ...s, phase: "idle", area, rect: null, anchor: null, hover: null };
}

function key(s: State, k: KeyInput): State {
  if (k.key === "Escape") return close(s);
  if (!picking(s)) return s;
  if (k.key === "Tab") return nextArea(s);
  if (k.key === "Enter") {
    if (s.kind === "colour") return onPoint(s, s.point ?? middle(s.screen));
    if (s.area === "screen") return onScreen(s);
    if (s.area === "window") return s.hover === null ? s : onWindow(s, s.hover);
    return onRect(s, s.rect ?? centred(s.screen));
  }
  const arrow = ARROWS[k.key];
  if (!arrow || s.area !== "rectangle") return s;
  const step = k.ctrl ? STEP_FINE : STEP;
  const [dx, dy] = [arrow[0] * step, arrow[1] * step];
  if (s.kind === "colour") {
    const p = s.point ?? middle(s.screen);
    return { ...s, point: clampPoint({ x: p.x + dx, y: p.y + dy }, s.screen) };
  }
  const base = s.rect ?? centred(s.screen);
  const rect = k.shift ? resized(base, dx, dy, s.screen) : moved(base, dx, dy, s.screen);
  return { ...s, phase: "selecting", anchor: null, rect };
}

function down(s: State, p: Point): State {
  if (!picking(s)) return s;
  if (s.kind === "colour") return onPoint(s, clampPoint(p, s.screen));
  if (s.area === "screen") return onScreen(s);
  if (s.area === "window") {
    const i = windowAt(s.windows, p);
    return i === null ? s : onWindow(s, i);
  }
  return { ...s, phase: "selecting", anchor: p, rect: null };
}

function move(s: State, p: Point): State {
  if (s.anchor) return { ...s, rect: rectBetween(s.anchor, p, s.screen) };
  if (!picking(s)) return s;
  if (s.kind === "colour") return { ...s, point: clampPoint(p, s.screen) };
  if (s.area !== "window") return s;
  const hover = windowAt(s.windows, p);
  return hover === s.hover ? s : { ...s, hover };
}

export function reduce(s: State, e: Event): State {
  switch (e.type) {
    case "start": {
      const { kind, area, colourFormat, windows, width, height } = e.session;
      const screen = { w: width, h: height };
      const next: State = {
        ...initialState,
        epoch: s.epoch + 1,
        phase: "idle",
        kind,
        area: kind === "colour" ? "rectangle" : area,
        colourFormat,
        screen,
        windows,
        point: kind === "colour" ? middle(screen) : null,
      };
      // Screenshot to AI of the whole screen sends at once; the overlay shows its answer.
      return kind === "ai_shot" && area === "screen" ? onScreen(next) : next;
    }
    case "down":
      return down(s, e.point);
    case "move":
      return move(s, e.point);
    case "up":
      if (!s.anchor) return s;
      return s.rect && isUsable(s.rect)
        ? onRect(s, s.rect)
        : { ...s, phase: "idle", anchor: null, rect: null };
    case "key":
      return key(s, e.key);
    case "done":
      if (s.job?.id !== e.id || s.phase !== "working") return s;
      // A recording has started: no card, the overlay closes at once.
      if (e.result.kind === "record") return close({ ...s, phase: "result", result: e.result });
      return { ...s, phase: "result", result: e.result };
    case "fail":
      if (e.error.code === "cancelled" || (e.id !== undefined && e.id !== s.job?.id)) return s;
      return { ...s, phase: "error", anchor: null, error: e.error };
    case "again":
      return {
        ...s,
        phase: "idle",
        anchor: null,
        rect: null,
        hover: null,
        result: null,
        error: null,
      };
    case "rerun":
      if (s.phase !== "error" || !s.job) return s;
      return {
        ...s,
        phase: "working",
        error: null,
        result: null,
        job: { ...s.job, id: s.job.id + 1, force: e.force || s.job.force },
      };
    case "video": {
      const card = videoCard(s, e.progress.file, e.screen);
      return { ...card, phase: "working", stage: e.progress.stage };
    }
    case "videoDone": {
      const { file, result, error } = e.done;
      // A card closed by the user stays closed.
      if (s.closing && s.video?.path === file.path) return s;
      const card = { ...videoCard(s, file, e.screen), stage: null };
      if (result) return { ...card, phase: "result", result: { kind: "ai", ai: result } };
      return { ...card, phase: "error", error: error ?? { code: "unknown", message: "" } };
    }
    case "close":
      return close(s);
  }
}
