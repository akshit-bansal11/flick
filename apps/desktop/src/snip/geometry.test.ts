import { describe, expect, it } from "vitest";
import { cardPosition, morphFrom, windowAt } from "./geometry";

const SCREEN = { w: 1920, h: 1080 };
const CARD = { w: 440, h: 220 };
const place = (x: number, y: number, w: number, h: number) =>
  cardPosition({ x, y, w, h }, CARD, SCREEN);

describe("cardPosition", () => {
  it("sits below the selection when it fits", () => {
    expect(place(100, 100, 200, 100)).toEqual({ x: 100, y: 208 });
  });

  it("goes above when below does not fit", () => {
    expect(place(100, 900, 200, 100)).toEqual({ x: 100, y: 672 });
  });

  it("clamps to the right edge and the top", () => {
    expect(place(1800, 20, 100, 1040)).toEqual({ x: 1480, y: 0 });
  });
});

describe("morphFrom", () => {
  it("maps the card's box onto the selection", () => {
    const from = morphFrom({ x: 100, y: 100, w: 220, h: 110 }, { x: 80, y: 300, w: 440, h: 220 });
    expect(from).toEqual({ dx: 20, dy: -200, sx: 0.5, sy: 0.5 });
  });
});

describe("windowAt", () => {
  const front = { x: 100, y: 100, w: 200, h: 100 };
  const back = { x: 0, y: 0, w: 1000, h: 600 };

  it("picks the frontmost window under the point", () => {
    expect(windowAt([front, back], { x: 150, y: 150 })).toBe(0);
    expect(windowAt([front, back], { x: 50, y: 50 })).toBe(1);
  });

  it("is null off every window, right and bottom edges excluded", () => {
    expect(windowAt([front], { x: 300, y: 150 })).toBeNull();
    expect(windowAt([front], { x: 150, y: 200 })).toBeNull();
    expect(windowAt([], { x: 0, y: 0 })).toBeNull();
  });
});
