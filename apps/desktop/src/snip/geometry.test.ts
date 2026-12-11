import { describe, expect, it } from "vitest";
import { cardPosition, morphFrom } from "./geometry";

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
