import { describe, expect, it } from "vitest";
import snip from "../../../../vectors/snip.txt?raw";
import { colourText, type Rgb } from "./colour";
import type { ColourFormat } from "./types";

/** The `C` rows of the shared vectors/snip.txt; the Mac and Linux apps read the same rows. */
const rows = snip
  .split("\n")
  .map((line) => line.trim())
  .filter((line) => line.startsWith("C |"))
  .map((line) => line.split("|").map((field) => field.trim()));

/** `#RRGGBB` in capitals, as the Rust side writes it (`hex` in apps/desktop/src-tauri/src/snip.rs). */
const hexOf = ([r, g, b]: Rgb) =>
  `#${[r, g, b].map((v) => v.toString(16).padStart(2, "0")).join("")}`.toUpperCase();

describe("shared colour vectors", () => {
  it("has rows", () => {
    expect(rows.length).toBeGreaterThan(0);
  });

  it.each(rows)("%s | %s | %s | %s", (_kind, format, channels, text) => {
    const [r = 0, g = 0, b = 0] = channels.split(" ").map(Number);
    const rgb: Rgb = [r, g, b];
    expect(colourText(format as ColourFormat, hexOf(rgb), rgb)).toBe(text);
  });
});
