import { describe, expect, it } from "vitest";
import { errorCopy } from "./copy";

const copyFor = (code: string, message = "") => errorCopy({ code, message });

describe("errorCopy", () => {
  it("offers the fix each code needs", () => {
    expect(copyFor("protected").fix).toEqual({ kind: "force", label: "Send anyway" });
    expect(copyFor("no_provider").fix?.kind).toBe("provider");
    expect(copyFor("no_text").fix?.label).toBe("Snip again");
    expect(copyFor("offline").fix?.kind).toBe("retry");
    expect(copyFor("secret_blocked").fix?.kind).toBe("again");
    expect(copyFor("unchecked").fix).toEqual({ kind: "force", label: "Send anyway" });
    expect(copyFor("mode_disabled").text).toContain("Turn on Ask in Settings");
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
