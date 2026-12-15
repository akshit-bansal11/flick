import { fireEvent, screen } from "@testing-library/react";
import { act } from "react";
import { createRoot, type Root } from "react-dom/client";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { chordFromCombo } from "../firstrun/hotkeyRules";
import { setBindings } from "../shortcuts";
import * as api from "./api";
import { AskKeys } from "./AskKeys";

vi.mock("./api", () => ({
  getKeyBindings: vi.fn(),
  setKeyBindings: vi.fn(),
}));

let root: Root | undefined;
let container: HTMLElement | undefined;

async function mount(saved: Record<string, string> = {}) {
  vi.mocked(api.getKeyBindings).mockResolvedValue(saved);
  vi.mocked(api.setKeyBindings).mockImplementation((m) =>
    Promise.resolve(Object.fromEntries(Object.entries(m).filter(([, v]) => v))),
  );
  container = document.createElement("div");
  document.body.append(container);
  root = createRoot(container);
  await act(async () => root?.render(<AskKeys />));
}

beforeEach(() => Object.assign(globalThis, { IS_REACT_ACT_ENVIRONMENT: true }));
afterEach(() => {
  act(() => root?.unmount());
  container?.remove();
  setBindings({});
  vi.clearAllMocks();
});

/** Click Change for a row, then press a chord in the capture button. */
type Press = Partial<KeyboardEventInit> & { code: string; key: string };

async function press(label: string, init: Press) {
  await act(async () => {
    fireEvent.click(screen.getByRole("button", { name: `Change ${label}` }));
  });
  await act(async () => {
    fireEvent.keyDown(screen.getByRole("button", { name: /Press keys/ }), init);
  });
}

describe("chordFromCombo", () => {
  it.each([
    ["Ctrl+Alt+K", "Ctrl+Alt+K"],
    ["Super+K", "Win+K"],
    ["Ctrl+Super+K", "Ctrl+Win+K"],
    ["Escape", "Esc"],
    ["Tab", "Tab"],
    ["Ctrl+Shift+Tab", "Ctrl+Shift+Tab"],
    ["Alt+Left", "Alt+Left"],
  ])("%s becomes %s", (combo, chord) => {
    expect(chordFromCombo(combo)).toBe(chord);
  });
});

describe("AskKeys", () => {
  it("shows the defaults as keycaps", async () => {
    await mount();
    const caps = [...document.querySelectorAll("kbd")].map((k) => k.textContent);
    expect(caps).toEqual(["ctrl+t", "shift+tab", "ctrl+shift+tab"]);
  });

  it("saves a valid chord and shows it", async () => {
    await mount();
    await press("Next model", { key: "m", code: "KeyM", ctrlKey: true });
    expect(api.setKeyBindings).toHaveBeenCalledWith({ model: "Ctrl+M" });
    expect(document.querySelector("kbd")?.textContent).toBe("ctrl+m");
  });

  it("refuses a reserved chord with its text", async () => {
    await mount();
    await press("Next model", { key: "c", code: "KeyC", ctrlKey: true });
    expect(screen.getByRole("alert").textContent).toBe(
      "Windows or the text box already use that combination.",
    );
    expect(api.setKeyBindings).not.toHaveBeenCalled();
  });

  it("refuses a clash with another shortcut", async () => {
    await mount();
    await press("Next effort", { key: "1", code: "Digit1", ctrlKey: true });
    expect(screen.getByRole("alert").textContent).toBe(
      "That combination already does “Go to Open”.",
    );
  });

  it("Reset sends an empty value", async () => {
    await mount({ model: "Ctrl+M" });
    expect(document.querySelector("kbd")?.textContent).toBe("ctrl+m");
    await act(async () => {
      fireEvent.click(screen.getByRole("button", { name: "Reset Next model" }));
    });
    expect(api.setKeyBindings).toHaveBeenCalledWith({ model: "" });
    expect(document.querySelector("kbd")?.textContent).toBe("ctrl+t");
  });

  it("a Tab chord needs no modifier", async () => {
    await mount();
    await press("Next model", { key: "Tab", code: "Tab" });
    expect(api.setKeyBindings).toHaveBeenCalledWith({ model: "Tab" });
  });
});
