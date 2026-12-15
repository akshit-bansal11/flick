import { describe, expect, it } from "vitest";
import { colourText, oklchText, rgbText } from "./colour";

describe("colour text", () => {
  it("writes rgb", () => {
    expect(rgbText([12, 34, 56])).toBe("rgb(12, 34, 56)");
  });

  it("maps black and white to the lightness ends with no hue", () => {
    expect(oklchText([0, 0, 0])).toBe("oklch(0 0 0)");
    expect(oklchText([255, 255, 255])).toBe("oklch(1 0 0)");
  });

  it("matches the published OKLCH of sRGB red", () => {
    expect(oklchText([255, 0, 0])).toBe("oklch(0.628 0.258 29.2)");
  });

  it("writes the value in the chosen format", () => {
    expect(colourText("hex", "#FF0000", [255, 0, 0])).toBe("#FF0000");
    expect(colourText("rgb", "#FF0000", [255, 0, 0])).toBe("rgb(255, 0, 0)");
    expect(colourText("oklch", "#FF0000", [255, 0, 0])).toBe("oklch(0.628 0.258 29.2)");
  });
});
