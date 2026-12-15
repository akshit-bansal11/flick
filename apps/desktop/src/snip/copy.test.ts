import { describe, expect, it } from "vitest";
import { errorCopy, hintFor, toastText, videoFacts } from "./copy";

const copyFor = (code: string, message = "") => errorCopy({ code, message });
const AI = { original: "", thumbnail: "", result: "", provider: "p", model: "m", auto: true };

describe("errorCopy", () => {
  it("offers the fix each code needs", () => {
    expect(copyFor("protected").fix).toEqual({ kind: "force", label: "Send anyway" });
    expect(copyFor("no_provider").fix?.kind).toBe("provider");
    expect(copyFor("no_text").fix?.label).toBe("Snip again");
    expect(copyFor("offline").fix?.kind).toBe("retry");
    expect(copyFor("secret_blocked").fix?.kind).toBe("again");
    expect(copyFor("unchecked").fix).toEqual({ kind: "force", label: "Send anyway" });
    expect(copyFor("mode_disabled").text).toContain("Turn on Ask in Settings");
    expect(copyFor("no_model", "None of your models reads images.")).toEqual({
      text: "None of your models reads images.",
      fix: { kind: "models", label: "Open Models" },
    });
    expect(copyFor("provider", "HTTP 400").fix?.kind).toBe("provider");
  });

  it("gives no button for language and permission", () => {
    expect(copyFor("no_language").fix).toBeUndefined();
    expect(copyFor("permission").fix).toBeUndefined();
    expect(copyFor("no_language").text).toContain("Time & language > Language & region");
  });

  it("falls back to the shell's message", () => {
    expect(copyFor("provider", "Anthropic rejected the key (401).").text).toBe(
      "Anthropic rejected the key (401).",
    );
    expect(copyFor("mystery").text).toBe("The snip did not finish. Try again.");
  });

  it("writes no em dash and no filler word", () => {
    const codes = ["no_text", "no_language", "protected", "no_provider", "offline", "permission"];
    for (const code of [...codes, "secret_blocked", "unchecked", "mode_disabled"]) {
      expect(copyFor(code).text).not.toMatch(/\u2014|\bjust\b|\bsimply\b/i);
    }
  });
});

describe("hintFor", () => {
  it("names the keys for each area", () => {
    expect(hintFor("text", "rectangle")).toBe(
      "Drag to select · Arrows move · Shift+Arrows resize · Enter snips · Tab: window · Esc cancels",
    );
    expect(hintFor("shot", "window")).toContain("Tab: rectangle");
    expect(hintFor("shot", "screen")).toBe("Enter snips the whole screen · Esc cancels");
    expect(hintFor("colour", "window")).toContain("copies its colour");
  });

  it("says a recording starts once the area is chosen", () => {
    expect(hintFor("record", "rectangle")).toBe(
      "Recording starts when you choose the area · Drag to select · Enter records · Tab: window · Esc cancels",
    );
    expect(hintFor("record", "window")).toContain("Click or Enter records it · Tab: rectangle");
  });
});

describe("toastText", () => {
  it("says what was copied and saved", () => {
    expect(toastText({ kind: "text", lines: 1 })).toBe("Copied 1 line.");
    expect(toastText({ kind: "text", lines: 4 })).toBe("Copied 4 lines.");
    const shot = { kind: "shot", path: "D:\\Shots\\shot-20261215-093000.png" } as const;
    expect(toastText(shot)).toBe("Screenshot copied and saved: shot-20261215-093000.png");
    expect(toastText({ kind: "colour", hex: "#FF0000", text: "rgb(255, 0, 0)" })).toBe(
      "Copied rgb(255, 0, 0)",
    );
    expect(toastText({ kind: "ai", ai: { ...AI, result: "x" } })).toBe("Answer ready.");
  });

  it("names no removed function", () => {
    const all = [
      hintFor("text", "rectangle"),
      hintFor("shot", "window"),
      hintFor("colour", "rectangle"),
    ];
    for (const t of all) expect(t).not.toMatch(/translat|ask about|attach/i);
  });
});

describe("videoFacts", () => {
  it("gives the size in MB and the length in minutes and seconds", () => {
    const file = { name: "rec.mp4", path: "D:\\rec.mp4", bytes: 2_400_000, durationMs: 65_400 };
    expect(videoFacts(file)).toBe("2.4 MB · 1:05");
    expect(hintFor("ai_video", "window")).toContain("Recording starts when you choose the area");
  });
});
