import { fireEvent, screen, within } from "@testing-library/react";
import { act } from "react";
import { createRoot, type Root } from "react-dom/client";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import * as api from "./api";
import { Snip } from "./Snip";
import type { FeatureView, Field } from "./types";

vi.mock("./api", () => ({
  listFeatures: vi.fn(),
  setFeatureEnabled: vi.fn(),
  setFeatureOptions: vi.fn(),
  onFeaturesChanged: vi.fn(() => Promise.resolve(() => {})),
}));

const text = (key: string, label: string, def: string): Field => ({
  key,
  label,
  help: "Empty means no hotkey.",
  kind: { type: "text", placeholder: "" },
  default: def,
  restart: false,
});

const snip: FeatureView = {
  id: "snip",
  title: "Snip",
  versionTag: "v1",
  description: "Copy text from the screen.",
  enabled: true,
  status: "running",
  error: null,
  options: {},
  schema: {
    fields: [
      text("copy_hotkey", "Copy text", "Ctrl+Alt+C"),
      text("translate_hotkey", "Translate", "Ctrl+Alt+T"),
      text("ask_hotkey", "Ask about this snip", "Ctrl+Alt+A"),
      text("colour_hotkey", "Pick colour", ""),
      {
        key: "target_language",
        label: "Translate into",
        help: "",
        kind: { type: "select", options: ["English", "French"] },
        default: "English",
        restart: false,
      },
      {
        key: "text_only",
        label: "Send as text only",
        help: "OCR text is sent instead of the image.",
        kind: { type: "bool" },
        default: false,
        restart: false,
      },
    ],
  },
};

let root: Root | undefined;

async function mount() {
  vi.mocked(api.listFeatures).mockResolvedValue({ features: [snip], onCount: 1 });
  vi.mocked(api.setFeatureOptions).mockResolvedValue(snip);
  const container = document.body.appendChild(document.createElement("div"));
  root = createRoot(container);
  act(() => root?.render(<Snip />));
  await act(async () => {});
}

const capture = async (name: string, key: KeyboardEventInit) => {
  act(() => {
    fireEvent.click(screen.getByRole("button", { name }));
  });
  await act(async () => {
    fireEvent.keyDown(screen.getByText(/Press keys/), key);
  });
};

beforeEach(() => {
  Object.assign(globalThis, { IS_REACT_ACT_ENVIRONMENT: true });
});
afterEach(() => {
  act(() => root?.unmount());
  document.body.replaceChildren();
  vi.clearAllMocks();
});

describe("Snip settings", () => {
  it("lists the four hotkeys in a Hotkeys section, unbound ones as none", async () => {
    await mount();
    const group = screen.getByRole("region", { name: "Hotkeys" });
    for (const n of ["Copy text", "Translate", "Ask about this snip", "Pick colour"]) {
      expect(within(group).getByRole("button", { name: `Change ${n}` })).toBeTruthy();
    }
    expect(within(group).getByText("ctrl+alt+c")).toBeTruthy();
    expect(within(group).getByText("Not set")).toBeTruthy();
  });

  it("has one h1 and an h2 per section", async () => {
    await mount();
    const headings = (level: number) =>
      screen.getAllByRole("heading", { level }).map((h) => h.textContent);
    expect(headings(1)).toEqual(["Snip"]);
    expect(headings(2)).toEqual(["Feature", "Hotkeys", "Translation"]);
  });

  it("Clear saves an empty hotkey; unbound rows have no Clear", async () => {
    await mount();
    expect(screen.queryByRole("button", { name: "Clear Pick colour hotkey" })).toBeNull();
    await act(async () => {
      fireEvent.click(screen.getByRole("button", { name: "Clear Copy text hotkey" }));
    });
    expect(api.setFeatureOptions).toHaveBeenCalledWith(
      "snip",
      expect.objectContaining({ copy_hotkey: "" }),
    );
  });

  it("shows the clash message from Rust until a save works", async () => {
    await mount();
    const message =
      "Ctrl+Alt+T is used by Explain this and Translate. Pick another key for one of them.";
    vi.mocked(api.setFeatureOptions).mockRejectedValueOnce({ code: "hotkey_clash", message });
    await capture("Change Copy text", { key: "t", code: "KeyT", ctrlKey: true, altKey: true });
    expect(api.setFeatureOptions).toHaveBeenCalledWith(
      "snip",
      expect.objectContaining({ copy_hotkey: "Ctrl+Alt+T" }),
    );
    expect(screen.getByRole("alert").textContent).toBe(message);
    await capture("Change Copy text", { key: "k", code: "KeyK", ctrlKey: true, altKey: true });
    expect(screen.queryByRole("alert")).toBeNull();
  });

  it("refuses a combo without a modifier before calling Rust", async () => {
    await mount();
    await capture("Change Copy text", { key: "k", code: "KeyK" });
    expect(api.setFeatureOptions).not.toHaveBeenCalled();
    expect(screen.getByRole("alert").textContent).toContain("Add Ctrl");
  });

  it("saves the language with every other option", async () => {
    await mount();
    await act(async () => {
      fireEvent.change(screen.getByRole("combobox", { name: "Translate into" }), {
        target: { value: "French" },
      });
    });
    expect(api.setFeatureOptions).toHaveBeenCalledWith("snip", {
      copy_hotkey: "Ctrl+Alt+C",
      translate_hotkey: "Ctrl+Alt+T",
      ask_hotkey: "Ctrl+Alt+A",
      colour_hotkey: "",
      target_language: "French",
      text_only: false,
    });
  });

  it("text only is off by default and saves when switched on", async () => {
    await mount();
    expect(screen.getByText("OCR text is sent instead of the image.")).toBeTruthy();
    const toggle = screen.getByRole<HTMLInputElement>("switch", { name: "Send as text only" });
    expect(toggle.checked).toBe(false);
    await act(async () => {
      fireEvent.click(toggle);
    });
    expect(api.setFeatureOptions).toHaveBeenCalledWith(
      "snip",
      expect.objectContaining({ text_only: true }),
    );
  });
});
