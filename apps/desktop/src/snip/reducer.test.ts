import { describe, expect, it } from "vitest";
import { errorCopy } from "./copy";
import { type Event, initialState, type KeyInput, reduce, type State, showsCard } from "./reducer";
import type { SnipMode } from "./types";

const SCREEN = { w: 1000, h: 600 };
const run = (s: State, ...events: Event[]) => events.reduce(reduce, s);
const many = (n: number, e: Event) => Array.from({ length: n }, () => e);
const ctrl = { ctrl: true };
const shift = { shift: true };
const key = (k: string, o: Partial<KeyInput> = {}): Event => ({
  type: "key",
  key: { key: k, ctrl: false, shift: false, ...o },
});
const started = (mode: SnipMode = "copy") =>
  reduce(initialState, { type: "start", mode, screen: SCREEN });
const dragged = (mode: SnipMode = "copy") =>
  run(
    started(mode),
    { type: "down", point: { x: 100, y: 100 } },
    { type: "move", point: { x: 300, y: 250 } },
  );

describe("snip reducer", () => {
  it("starts idle on the event's mode and size", () => {
    const s = started("translate");
    expect(s).toMatchObject({ phase: "idle", mode: "translate", screen: SCREEN, rect: null });
  });

  it("drags a selection and works on release", () => {
    const s = dragged();
    expect(s).toMatchObject({ phase: "selecting", rect: { x: 100, y: 100, w: 200, h: 150 } });
    const released = reduce(s, { type: "up" });
    expect(released.phase).toBe("working");
    expect(released.job).toMatchObject({ id: 1, mode: "copy", rect: s.rect, force: false });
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

  it("cycles modes with Tab and back with Shift+Tab", () => {
    const order = ["translate", "ask", "colour", "image", "copy"];
    let s = started();
    for (const mode of order) {
      s = reduce(s, key("Tab"));
      expect(s.mode).toBe(mode);
    }
    expect(reduce(started(), key("Tab", { shift: true })).mode).toBe("image");
  });

  it("picks a colour: hover point, arrows, Enter or click", () => {
    const s = started("colour");
    expect(s.point).toEqual({ x: 500, y: 300 });
    expect(reduce(s, { type: "move", point: { x: 20, y: 30 } }).point).toEqual({ x: 20, y: 30 });
    expect(reduce(s, key("ArrowLeft")).point).toEqual({ x: 492, y: 300 });
    expect(reduce(s, key("ArrowLeft", ctrl)).point).toEqual({ x: 499, y: 300 });
    const far = reduce(s, { type: "move", point: { x: 5000, y: -3 } });
    expect(far.point).toEqual({ x: 999, y: 0 });
    const enter = reduce(s, key("Enter"));
    expect(enter).toMatchObject({ phase: "working", job: { mode: "colour", point: s.point } });
    expect(reduce(s, { type: "down", point: { x: 7, y: 8 } }).job?.point).toEqual({ x: 7, y: 8 });
  });

  it("enters colour mode with a cursor from Tab", () => {
    const s = run(started("ask"), key("Tab"));
    expect(s.mode).toBe("colour");
    expect(s.point).toEqual({ x: 500, y: 300 });
  });

  it("takes a result only for the current job", () => {
    const working = reduce(started(), key("Enter"));
    const result = { kind: "copy", lines: 6 } as const;
    expect(reduce(working, { type: "done", id: 9, result }).phase).toBe("working");
    const taken = reduce(working, { type: "done", id: 1, result });
    expect(taken).toMatchObject({ phase: "result", result });
  });

  it("closes on Esc from every phase", () => {
    const working = reduce(started(), key("Enter"));
    const failed = reduce(working, { type: "fail", error: { code: "ocr", message: "x" } });
    const done = reduce(working, { type: "done", id: 1, result: { kind: "image" } });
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

  it("maps a failure to the error phase, and ignores a cancelled one", () => {
    const working = reduce(started(), key("Enter"));
    const failed = reduce(working, { type: "fail", error: { code: "protected", message: "" } });
    expect(failed.phase).toBe("error");
    expect(errorCopy(failed.error ?? { code: "", message: "" }).fix?.kind).toBe("force");
    const cancelled = { code: "cancelled", message: "" };
    expect(reduce(working, { type: "fail", error: cancelled })).toBe(working);
    const stale = { type: "fail", id: 7, error: { code: "ocr", message: "" } } as const;
    expect(reduce(working, stale)).toBe(working);
  });

  it("shows a capture error that arrives before any selection", () => {
    const s = reduce(started(), { type: "fail", error: { code: "permission", message: "" } });
    expect(s).toMatchObject({ phase: "error", rect: null });
  });

  it("retries with force: true as a new job", () => {
    const failed = run(started("translate"), key("Enter"), {
      type: "fail",
      error: { code: "protected", message: "" },
    });
    const again = reduce(failed, { type: "retry", force: true });
    expect(again).toMatchObject({ phase: "working", error: null });
    expect(again.job).toMatchObject({ id: 2, mode: "translate", force: true, rect: failed.rect });
    expect(reduce(started(), { type: "retry", force: true }).phase).toBe("idle");
  });

  it("asks about a finished snip as a new job", () => {
    const done = run(started("translate"), key("Enter"), {
      type: "done",
      id: 1,
      result: { kind: "image" },
    });
    expect(reduce(done, { type: "ask" }).job).toMatchObject({ id: 2, mode: "ask" });
  });

  it("closes from the card's Close button", () => {
    expect(reduce(started(), { type: "close" }).closing).toBe(true);
  });

  it("shows a card for a translation, a result or an error, not for Ask", () => {
    const translating = run(started("translate"), key("Enter"));
    expect(showsCard(translating)).toBe(true);
    const copying = run(started(), key("Enter"));
    expect(showsCard(copying)).toBe(false);
    const done = reduce(copying, { type: "done", id: 1, result: { kind: "image" } });
    expect(showsCard(done)).toBe(true);
    const asked = reduce(copying, { type: "done", id: 1, result: { kind: "asked" } });
    expect(showsCard(asked)).toBe(false);
    expect(asked.closing).toBe(true);
    expect(done.closing).toBe(false);
    const failed = reduce(copying, { type: "fail", error: { code: "ocr", message: "" } });
    expect(showsCard(failed)).toBe(true);
  });

  it("goes back to idle on again, keeping the mode", () => {
    const failed = run(started("translate"), key("Enter"), {
      type: "fail",
      error: { code: "no_text", message: "" },
    });
    expect(reduce(failed, { type: "again" })).toMatchObject({
      phase: "idle",
      mode: "translate",
      rect: null,
      error: null,
    });
  });
});
