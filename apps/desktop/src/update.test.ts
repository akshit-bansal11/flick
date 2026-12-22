import { describe, expect, it } from "vitest";
import {
  checkedAt,
  offeredVersion,
  trayUpdateLabel,
  type UpdateStatus,
  updateView,
} from "./update";

const now = new Date(2026, 11, 22, 15, 0);
const unix = (d: Date) => Math.floor(d.getTime() / 1000);
const text = (s: UpdateStatus) => updateView(s, now).text;

describe("update view", () => {
  it("says when it last checked", () => {
    expect(text({ state: "idle", lastChecked: null })).toBe("Not checked yet");
    expect(text({ state: "idle", lastChecked: unix(new Date(2026, 11, 22, 9, 12)) })).toBe(
      "Up to date. Last checked today, 09:12",
    );
    expect(checkedAt(unix(new Date(2026, 11, 21, 9, 5)), now)).toBe("21 Dec, 09:05");
  });

  it("uses the exact text and buttons of each state", () => {
    const v = "1.0.2";
    const rows: [UpdateStatus, string, string[]][] = [
      [{ state: "checking" }, "Checking…", ["Check now"]],
      [{ state: "available", version: v }, "Flick 1.0.2 is available", ["Install", "What's new"]],
      [{ state: "installing", version: v }, "Installing. Flick will restart.", ["Check now"]],
      [
        { state: "checkFailed" },
        "Could not check for updates. Check your connection and try again.",
        ["Try again"],
      ],
      [
        { state: "installFailed", version: v },
        "Flick 1.0.2 could not be installed.",
        ["Try again", "Open release page"],
      ],
    ];
    for (const [status, want, labels] of rows) {
      expect(text(status)).toBe(want);
      expect(updateView(status, now).buttons.map((b) => b.label)).toEqual(labels);
    }
  });

  it("shows progress but does not announce it", () => {
    const at = (unit: "percent" | "mb", value: number) =>
      updateView({ state: "downloading", version: "1.0.2", progress: { unit, value } }, now);
    expect(at("percent", 40).text).toBe("Downloading 1.0.2… 40%");
    expect(at("mb", 7).text).toBe("Downloading 1.0.2… 7 MB");
    expect(at("percent", 40).announce).toBe(at("percent", 41).announce);
    expect(at("percent", 40).buttons[0]?.disabled).toBe(true);
  });

  it("gives the tray the same status", () => {
    expect(trayUpdateLabel(null)).toBe("check for updates");
    expect(trayUpdateLabel({ state: "installFailed", version: "1.0.2" })).toBe(
      "retry install 1.0.2",
    );
    expect(offeredVersion({ state: "available", version: "1.0.2" })).toBe("1.0.2");
    expect(offeredVersion({ state: "checking" })).toBeNull();
  });
});
