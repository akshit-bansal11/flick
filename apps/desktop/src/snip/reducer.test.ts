import { describe, expect, it } from "vitest";
import { type Event, initialState, type KeyInput, reduce, type State, showsCard } from "./reducer";
import type { Area, SnipKind, SnipSession } from "./types";

const SCREEN = { w: 1000, h: 600 };
const FRONT = { x: 100, y: 100, w: 200, h: 100 };
const BACK = { x: 0, y: 0, w: 800, h: 500 };
const run = (s: State, ...events: Event[]) => events.reduce(reduce, s);
const many = (n: number, e: Event) => Array.from({ length: n }, () => e);
const ctrl = { ctrl: true };
const shift = { shift: true };
const key = (k: string, o: Partial<KeyInput> = {}): Event => ({
  type: "key",
  key: { key: k, ctrl: false, shift: false, ...o },
});
const session = (kind: SnipKind, area: Area): SnipSession => ({
  kind,
  area,
  width: SCREEN.w,
  height: SCREEN.h,
  scale: 1,
  colourFormat: "rgb",
  windows: [FRONT, BACK],
});
const started = (kind: SnipKind = "text", area: Area = "rectangle") =>
  reduce(initialState, { type: "start", session: session(kind, area) });
const dragged = (kind: SnipKind = "text") =>
  run(
    started(kind),
    { type: "down", point: { x: 100, y: 100 } },
    { type: "move", point: { x: 300, y: 250 } },
  );

describe("snip reducer", () => {
  it("starts idle on the session's function, area and size", () => {
    const s = started("shot", "window");
    expect(s).toMatchObject({ phase: "idle", kind: "shot", area: "window", screen: SCREEN });
    expect(s).toMatchObject({ rect: null, hover: null, colourFormat: "rgb" });
    expect(s.windows).toEqual([FRONT, BACK]);
  });

  it("drags a selection and works on release", () => {
    const s = dragged("shot");
    expect(s).toMatchObject({ phase: "selecting", rect: { x: 100, y: 100, w: 200, h: 150 } });
    const released = reduce(s, { type: "up" });
    expect(released.phase).toBe("working");
    expect(released.job).toMatchObject({ id: 1, kind: "shot", rect: s.rect });
    expect(released.job?.target).toEqual({ rect: s.rect });
  });

  it("drags up and left and keeps the rectangle on the screen", () => {
    const s = run(
      started(),
      { type: "down", point: { x: 50, y: 50 } },
      { type: "move", point: { x: -40, y: -10 } },
    );
    expect(s.rect).toEqual({ x: 0, y: 0, w: 50, h: 50 });
  });

  it("ignores a selection under 4 by 4 px", () => {
    const s = run(
      started(),
      { type: "down", point: { x: 10, y: 10 } },
      { type: "move", point: { x: 13, y: 40 } },
      { type: "up" },
    );
    expect(s).toMatchObject({ phase: "idle", rect: null, job: null });
  });

  it("snips a centred half-screen rectangle on Enter with no drag", () => {
    const s = reduce(started(), key("Enter"));
    expect(s.phase).toBe("working");
    expect(s.job?.rect).toEqual({ x: 250, y: 150, w: 500, h: 300 });
  });

  it("moves 8 px, or 1 px with Ctrl, from the centred rectangle", () => {
    expect(reduce(started(), key("ArrowRight")).rect).toMatchObject({ x: 258, y: 150 });
    expect(reduce(started(), key("ArrowUp", ctrl)).rect).toMatchObject({ x: 250, y: 149 });
    expect(reduce(started(), key("ArrowDown")).phase).toBe("selecting");
  });

  it("resizes with Shift and arrows, clamped between 4 px and the screen", () => {
    const grown = run(started(), ...many(80, key("ArrowRight", shift)));
    expect(grown.rect).toMatchObject({ x: 250, w: 750 });
    const shrunk = run(started(), ...many(80, key("ArrowUp", shift)));
    expect(shrunk.rect).toMatchObject({ y: 150, h: 4 });
  });

  it("keeps a moved rectangle whole on the screen", () => {
    const s = run(started(), ...many(200, key("ArrowLeft")));
    expect(s.rect).toMatchObject({ x: 0, w: 500 });
    const t = run(started(), ...many(200, key("ArrowDown")));
    expect(t.rect).toMatchObject({ y: 300, h: 300 });
  });

  it("cycles rectangle and window with Tab, not functions", () => {
    const s = run(started("shot"), key("ArrowRight"));
    const win = reduce(s, key("Tab"));
    expect(win).toMatchObject({ kind: "shot", area: "window", rect: null, phase: "idle" });
    expect(reduce(win, key("Tab")).area).toBe("rectangle");
    expect(reduce(win, key("Tab", shift)).area).toBe("rectangle");
    const colour = reduce(started("colour"), key("Tab"));
    expect(colour).toMatchObject({ kind: "colour", area: "rectangle" });
  });

  it("hovers the frontmost window and picks it by click or Enter", () => {
    const s = started("shot", "window");
    const over = reduce(s, { type: "move", point: { x: 150, y: 150 } });
    expect(over.hover).toBe(0);
    expect(reduce(over, { type: "move", point: { x: 50, y: 50 } }).hover).toBe(1);
    expect(reduce(over, { type: "move", point: { x: 900, y: 550 } }).hover).toBeNull();
    const entered = reduce(over, key("Enter"));
    expect(entered.job).toMatchObject({ kind: "shot", target: { window: 0 }, rect: FRONT });
    const clicked = reduce(s, { type: "down", point: { x: 50, y: 50 } });
    expect(clicked.job).toMatchObject({ target: { window: 1 }, rect: BACK });
    expect(reduce(s, key("Enter"))).toBe(s);
    expect(reduce(s, { type: "down", point: { x: 900, y: 550 } })).toBe(s);
    expect(reduce(s, key("ArrowLeft"))).toBe(s);
  });

  it("reads text from a picked window's frame", () => {
    const s = run(started("text"), key("Tab"), { type: "move", point: { x: 150, y: 150 } });
    expect(reduce(s, key("Enter")).job).toMatchObject({ kind: "text", rect: FRONT });
  });

  it("takes the whole screen on Enter with the screen area", () => {
    const s = reduce(started("shot", "screen"), key("Enter"));
    expect(s.job).toMatchObject({ target: "screen", rect: { x: 0, y: 0, ...SCREEN } });
  });

  it("copies a colour: hover point, arrows, Enter or click, in the chosen format", () => {
    const s = started("colour", "window");
    expect(s.area).toBe("rectangle");
    expect(s.point).toEqual({ x: 500, y: 300 });
    expect(reduce(s, { type: "move", point: { x: 20, y: 30 } }).point).toEqual({ x: 20, y: 30 });
    expect(reduce(s, key("ArrowLeft")).point).toEqual({ x: 492, y: 300 });
    expect(reduce(s, key("ArrowLeft", ctrl)).point).toEqual({ x: 499, y: 300 });
    const far = reduce(s, { type: "move", point: { x: 5000, y: -3 } });
    expect(far.point).toEqual({ x: 999, y: 0 });
    const enter = reduce(s, key("Enter"));
    expect(enter.job).toMatchObject({ kind: "colour", point: s.point, colourFormat: "rgb" });
    expect(reduce(s, { type: "down", point: { x: 7, y: 8 } }).job?.point).toEqual({ x: 7, y: 8 });
  });

  it("takes a result only for the current job", () => {
    const working = reduce(started(), key("Enter"));
    const result = { kind: "text", lines: 6 } as const;
    expect(reduce(working, { type: "done", id: 9, result }).phase).toBe("working");
    const taken = reduce(working, { type: "done", id: 1, result });
    expect(taken).toMatchObject({ phase: "result", result });
  });

  it("closes on Esc from every phase", () => {
    const working = reduce(started(), key("Enter"));
    const failed = reduce(working, { type: "fail", error: { code: "ocr", message: "x" } });
    const done = reduce(working, { type: "done", id: 1, result: { kind: "shot", path: "a.png" } });
    for (const s of [started(), dragged(), working, done, failed]) {
      expect(reduce(s, key("Escape")).closing).toBe(true);
    }
  });

  it("ignores keys while working or showing a card, except Esc", () => {
    const working = reduce(started(), key("Enter"));
    expect(reduce(working, key("Tab"))).toBe(working);
    expect(reduce(working, key("ArrowLeft"))).toBe(working);
    expect(reduce(working, key("Enter"))).toBe(working);
  });

  it("maps a failure to the error phase, and ignores cancelled and stale ones", () => {
    const working = reduce(started(), key("Enter"));
    const failed = reduce(working, { type: "fail", error: { code: "no_text", message: "" } });
    expect(failed.phase).toBe("error");
    const cancelled = { code: "cancelled", message: "" };
    expect(reduce(working, { type: "fail", error: cancelled })).toBe(working);
    const stale = { type: "fail", id: 7, error: { code: "ocr", message: "" } } as const;
    expect(reduce(working, stale)).toBe(working);
  });

  it("shows a capture error that arrives before any selection", () => {
    const s = reduce(started(), { type: "fail", error: { code: "permission", message: "" } });
    expect(s).toMatchObject({ phase: "error", rect: null });
  });

  it("closes from the card's Close button", () => {
    expect(reduce(started(), { type: "close" }).closing).toBe(true);
  });

  it("shows a card for a result or an error, not while working", () => {
    const working = run(started(), key("Enter"));
    expect(showsCard(working)).toBe(false);
    const done = reduce(working, { type: "done", id: 1, result: { kind: "text", lines: 2 } });
    expect(showsCard(done)).toBe(true);
    expect(done.closing).toBe(false);
    const failed = reduce(working, { type: "fail", error: { code: "ocr", message: "" } });
    expect(showsCard(failed)).toBe(true);
  });

  it("goes back to idle on again after an error, keeping the function and area", () => {
    const over = { type: "move", point: { x: 150, y: 150 } } as const;
    const failed = run(started("shot", "window"), over, key("Enter"), {
      type: "fail",
      error: { code: "save", message: "" },
    });
    const again = reduce(failed, { type: "again" });
    expect(again).toMatchObject({ phase: "idle", kind: "shot", area: "window", hover: null });
    expect(again).toMatchObject({ rect: null, error: null });
    const retried = run(again, over, key("Enter"));
    expect(retried.job).toMatchObject({ id: 2, target: { window: 0 } });
  });

  it("records a rectangle, a window or the screen with the same targets as a screenshot", () => {
    const rect = reduce(dragged("record"), { type: "up" });
    expect(rect.job).toMatchObject({ kind: "record", target: { rect: rect.rect } });
    const over = { type: "move", point: { x: 150, y: 150 } } as const;
    const win = run(started("record", "window"), over, key("Enter"));
    expect(win.job).toMatchObject({ kind: "record", target: { window: 0 } });
    const screen = reduce(started("record", "screen"), key("Enter"));
    expect(screen.job).toMatchObject({ kind: "record", target: "screen" });
  });

  it("closes at once when the recording starts, with no card", () => {
    const working = run(started("record"), key("Enter"));
    const done = reduce(working, { type: "done", id: 1, result: { kind: "record" } });
    expect(done.closing).toBe(true);
    expect(reduce(done, { type: "close" })).toBe(done);
  });

  it("shows the shell's message when the recording cannot start", () => {
    const working = run(started("record"), key("Enter"));
    const message = "No microphone found. Connect one or choose another sound option.";
    const failed = reduce(working, {
      type: "fail",
      id: 1,
      error: { code: "no_audio_device", message },
    });
    expect(showsCard(failed)).toBe(true);
    expect(failed).toMatchObject({ phase: "error", closing: false, error: { message } });
  });

  it("shows the AI card while it works, then the answer", () => {
    const working = reduce(dragged("ai_text"), { type: "up" });
    expect(working.job).toMatchObject({ kind: "ai_text", force: false });
    expect(showsCard(working)).toBe(true);
    const ai = {
      original: "hola",
      thumbnail: "",
      result: "hello",
      provider: "p",
      model: "m",
      auto: true,
    };
    const done = reduce(working, { type: "done", id: 1, result: { kind: "ai", ai } });
    expect(done).toMatchObject({ phase: "result", result: { kind: "ai", ai }, closing: false });
    // A plain snip shows no card while it works.
    expect(showsCard(reduce(dragged("text"), { type: "up" }))).toBe(false);
  });

  it("sends the whole screen at once for Screenshot to AI", () => {
    const s = started("ai_shot", "screen");
    expect(s.phase).toBe("working");
    expect(s.job).toMatchObject({ kind: "ai_shot", target: "screen", force: false });
    expect(started("shot", "screen").phase).toBe("idle");
  });

  it("reruns a failed AI job, with force after a warning", () => {
    const over = { type: "move", point: { x: 150, y: 150 } } as const;
    const sent = run(started("ai_shot", "window"), over, key("Enter"));
    const warned = { code: "protected", message: "" };
    const failed = reduce(sent, { type: "fail", id: 1, error: warned });
    const forced = reduce(failed, { type: "rerun", force: true });
    expect(forced).toMatchObject({ phase: "working", error: null });
    expect(forced.job).toMatchObject({ id: 2, target: { window: 0 }, force: true });
    const offline = { code: "offline", message: "" };
    const failedAgain = reduce(forced, { type: "fail", id: 2, error: offline });
    const retried = reduce(failedAgain, { type: "rerun", force: false });
    expect(retried.job).toMatchObject({ id: 3, force: true });
    // Only an error can be rerun.
    expect(reduce(sent, { type: "rerun", force: true })).toBe(sent);
  });

  it("opens a card of its own for a recording sent to AI, then shows its answer", () => {
    const file = { name: "rec.mp4", path: "D:\\rec.mp4", bytes: 9, durationMs: 1500 };
    const progress = { stage: "reading", file } as const;
    const reading = reduce(initialState, { type: "video", progress, screen: SCREEN });
    expect(reading).toMatchObject({ phase: "working", kind: "ai_video", video: file });
    expect(showsCard(reading)).toBe(true);
    const next = { stage: "sending", file } as const;
    const sending = reduce(reading, { type: "video", progress: next, screen: SCREEN });
    expect(sending).toMatchObject({ stage: "sending", epoch: reading.epoch });
    const ai = {
      original: "",
      thumbnail: "",
      result: "A cat.",
      provider: "p",
      model: "m",
      auto: true,
    };
    const done = { file, result: ai, error: null };
    const answered = reduce(sending, { type: "videoDone", done, screen: SCREEN });
    expect(answered).toMatchObject({ phase: "result", result: { kind: "ai", ai }, stage: null });
    const error = { code: "too_large", message: "The recording is larger than the 14 MB" };
    const lost = { ...done, result: null, error };
    const failed = reduce(sending, { type: "videoDone", done: lost, screen: SCREEN });
    expect(failed).toMatchObject({ phase: "error", error });
    // Closed by the user (which cancels): a late answer does not reopen the card.
    const closed = reduce(sending, key("Escape"));
    expect(reduce(closed, { type: "videoDone", done, screen: SCREEN })).toBe(closed);
  });

  it("picks the area for Recording to AI like Record", () => {
    const s = reduce(dragged("ai_video"), { type: "up" });
    expect(s.job).toMatchObject({ kind: "ai_video", target: { rect: s.rect } });
    expect(showsCard(s)).toBe(false);
  });
});
