import { fireEvent, screen, within } from "@testing-library/react";
import { act } from "react";
import { createRoot, type Root } from "react-dom/client";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import * as api from "./api";
import { Snip } from "./Snip";
import type { CaptureFolderInfo, FeatureView, Field } from "./types";

vi.mock("./api", () => ({
  listFeatures: vi.fn(),
  setFeatureEnabled: vi.fn(),
  setFeatureOptions: vi.fn(),
  captureFolderInfo: vi.fn(),
  pickCaptureFolder: vi.fn(),
  openCaptureFolder: vi.fn(),
  onFeaturesChanged: vi.fn(() => Promise.resolve(() => {})),
}));

const field = (key: string, label: string, kind: Field["kind"], def: unknown): Field => ({
  key,
  label,
  help: "",
  kind,
  default: def,
  restart: false,
});
const on = (key: string, label: string) => field(key, label, { type: "bool" }, true);
const hotkey = (key: string, def: string) =>
  field(key, "Hotkey", { type: "text", placeholder: "" }, def);
const select = (key: string, label: string, options: string[]) =>
  field(key, label, { type: "select", options }, options[0]);

const snip: FeatureView = {
  id: "snip",
  title: "Snip",
  versionTag: "v1",
  description: "Copy text, take a screenshot or copy a colour.",
  enabled: true,
  status: "running",
  error: null,
  options: { colour_hotkey: "" },
  schema: {
    fields: [
      on("text_enabled", "Copy text"),
      hotkey("text_hotkey", "Alt+Shift+T"),
      on("shot_enabled", "Screenshot"),
      hotkey("shot_hotkey", "Alt+Shift+S"),
      select("shot_area", "Area", ["rectangle", "window", "screen"]),
      select("shot_format", "Image format", ["png", "jpg", "webp", "bmp"]),
      field("shot_quality", "JPEG quality", { type: "number", min: 1, max: 100, step: 1 }, 90),
      on("colour_enabled", "Copy colour"),
      hotkey("colour_hotkey", "Alt+Shift+C"),
      select("colour_format", "Colour format", ["hex", "rgb", "oklch"]),
      on("record_enabled", "Record"),
      hotkey("record_hotkey", "Alt+Shift+R"),
      select("record_area", "Area", ["rectangle", "window", "screen"]),
      select("record_sound", "Sound", ["none", "mic", "system", "both"]),
      select("record_format", "Video format", ["mp4", "mp4-hevc", "wmv"]),
      field("ai_text_enabled", "Text to AI", { type: "bool" }, false),
      hotkey("ai_text_hotkey", ""),
      field("ai_text_prompt", "Prompt", { type: "longText", placeholder: "Translate" }, ""),
      field("ai_shot_enabled", "Screenshot to AI", { type: "bool" }, false),
      hotkey("ai_shot_hotkey", "Alt+Shift+A"),
      field("ai_shot_prompt", "Prompt", { type: "longText", placeholder: "Translate" }, ""),
      select("ai_shot_area", "Area", ["rectangle", "window", "screen"]),
      field("ai_video_enabled", "Recording to AI", { type: "bool" }, false),
      hotkey("ai_video_hotkey", ""),
      field("ai_video_prompt", "Prompt", { type: "longText", placeholder: "Describe" }, ""),
      select("ai_video_area", "Area", ["rectangle", "window", "screen"]),
      field("folder", "Capture folder", { type: "path" }, ""),
      select("target_language", "Translate into", ["English", "French"]),
    ],
  },
};

const FOLDER: CaptureFolderInfo = {
  path: "C:\\Users\\a\\Pictures\\App",
  exists: true,
  writable: true,
  insideInstall: false,
};

const DEFAULTS = {
  text_enabled: true,
  text_hotkey: "Alt+Shift+T",
  shot_enabled: true,
  shot_hotkey: "Alt+Shift+S",
  shot_area: "rectangle",
  shot_format: "png",
  shot_quality: 90,
  colour_enabled: true,
  colour_hotkey: "",
  colour_format: "hex",
  record_enabled: true,
  record_hotkey: "Alt+Shift+R",
  record_area: "rectangle",
  record_sound: "none",
  record_format: "mp4",
  ai_text_enabled: false,
  ai_text_hotkey: "",
  ai_text_prompt: "",
  ai_shot_enabled: false,
  ai_shot_hotkey: "Alt+Shift+A",
  ai_shot_prompt: "",
  ai_shot_area: "rectangle",
  ai_video_enabled: false,
  ai_video_hotkey: "",
  ai_video_prompt: "",
  ai_video_area: "rectangle",
  folder: "",
  target_language: "English",
};

let root: Root | undefined;

async function mount(folder: CaptureFolderInfo = FOLDER) {
  vi.mocked(api.listFeatures).mockResolvedValue({ features: [snip], onCount: 1 });
  vi.mocked(api.setFeatureOptions).mockResolvedValue(snip);
  vi.mocked(api.captureFolderInfo).mockResolvedValue(folder);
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
  it("has one section per function after the feature and the capture folder", async () => {
    await mount();
    const headings = (level: number) =>
      screen.getAllByRole("heading", { level }).map((h) => h.textContent);
    expect(headings(1)).toEqual(["Snip"]);
    expect(headings(2)).toEqual([
      "Feature",
      "Capture folder",
      "Copy text",
      "Screenshot",
      "Copy colour",
      "Record",
      "Text to AI",
      "Screenshot to AI",
      "Recording to AI",
      "Translate",
    ]);
  });

  it("gives each function a switch and a hotkey, unbound ones as not set", async () => {
    await mount();
    for (const name of ["Copy text", "Screenshot", "Copy colour", "Record"]) {
      const group = screen.getByRole("region", { name });
      expect(within(group).getByRole("switch", { name })).toBeTruthy();
      expect(within(group).getByRole("button", { name: `Change ${name}` })).toBeTruthy();
    }
    const text = screen.getByRole("region", { name: "Copy text" });
    expect(within(text).getByText("alt+shift+t")).toBeTruthy();
    const colour = screen.getByRole("region", { name: "Copy colour" });
    expect(within(colour).getByText("Not set")).toBeTruthy();
    expect(screen.queryByText(/text only/i)).toBeNull();
  });

  it("shows the AI functions off, Text to AI unbound, and saves a prompt on blur", async () => {
    await mount();
    for (const name of ["Text to AI", "Screenshot to AI"]) {
      const group = screen.getByRole("region", { name });
      const toggle = within(group).getByRole("switch", { name });
      expect(toggle.getAttribute("aria-checked")).toBe("false");
    }
    const text = screen.getByRole("region", { name: "Text to AI" });
    expect(within(text).getByText("Not set")).toBeTruthy();
    const shot = screen.getByRole("region", { name: "Screenshot to AI" });
    expect(within(shot).getByText("alt+shift+a")).toBeTruthy();
    const prompt = screen.getByRole("textbox", { name: "Text to AI prompt" });
    await act(async () => {
      fireEvent.blur(prompt, { target: { value: "Summarise in {language}." } });
    });
    expect(api.setFeatureOptions).toHaveBeenCalledWith("snip", {
      ...DEFAULTS,
      ai_text_prompt: "Summarise in {language}.",
    });
  });

  it("warns that Recording to AI sends the whole recording", async () => {
    await mount();
    const group = screen.getByRole("region", { name: "Recording to AI" });
    expect(group.textContent).toContain("The whole recording goes to the provider");
    const toggle = within(group).getByRole("switch", { name: "Recording to AI" });
    expect(toggle.getAttribute("aria-checked")).toBe("false");
  });

  it("sends the whole options object when a switch is turned off", async () => {
    await mount();
    await act(async () => {
      fireEvent.click(screen.getByRole("switch", { name: "Screenshot" }));
    });
    expect(api.setFeatureOptions).toHaveBeenCalledWith("snip", {
      ...DEFAULTS,
      shot_enabled: false,
    });
  });

  it("shows hex, rgb and oklch examples for the colour format", async () => {
    await mount();
    const select = screen.getByRole("combobox", { name: "Colour format" });
    const options = within(select).getAllByRole("option");
    expect(options.map((o) => o.textContent)).toEqual([
      "hex: #1E90FF",
      "rgb: rgb(30, 144, 255)",
      expect.stringMatching(/^oklch: oklch\(/),
    ]);
  });

  it("shows JPEG quality only for JPEG", async () => {
    await mount();
    expect(screen.queryByRole("spinbutton", { name: "JPEG quality" })).toBeNull();
  });

  it("changes the capture folder through the picker, then saves it", async () => {
    await mount();
    expect(screen.getByText(FOLDER.path)).toBeTruthy();
    vi.mocked(api.pickCaptureFolder).mockResolvedValueOnce("D:\\Shots");
    await act(async () => {
      fireEvent.click(screen.getByRole("button", { name: "Change" }));
    });
    expect(api.setFeatureOptions).toHaveBeenCalledWith("snip", {
      ...DEFAULTS,
      folder: "D:\\Shots",
    });
    expect(api.captureFolderInfo).toHaveBeenCalledTimes(2);
  });

  it("saves nothing when the picker is cancelled, and opens the folder", async () => {
    await mount();
    vi.mocked(api.pickCaptureFolder).mockResolvedValueOnce(null);
    vi.mocked(api.openCaptureFolder).mockResolvedValueOnce(undefined);
    await act(async () => {
      fireEvent.click(screen.getByRole("button", { name: "Change" }));
      fireEvent.click(screen.getByRole("button", { name: "Open" }));
    });
    expect(api.setFeatureOptions).not.toHaveBeenCalled();
    expect(api.openCaptureFolder).toHaveBeenCalled();
  });

  it("warns when the folder is inside the install folder", async () => {
    await mount({ ...FOLDER, insideInstall: true });
    expect(screen.getByText(/inside the app's install folder/)).toBeTruthy();
  });

  it("shows the clash message from Rust under the right row until a save works", async () => {
    await mount();
    const message =
      "Alt+Shift+T is used by Explain this and Copy text. Pick another key for one of them.";
    vi.mocked(api.setFeatureOptions).mockRejectedValueOnce({ code: "hotkey_clash", message });
    await capture("Change Screenshot", { key: "t", code: "KeyT", shiftKey: true, altKey: true });
    expect(api.setFeatureOptions).toHaveBeenCalledWith(
      "snip",
      expect.objectContaining({ shot_hotkey: "Alt+Shift+T" }),
    );
    const shot = screen.getByRole("region", { name: "Screenshot" });
    expect(within(shot).getByRole("alert").textContent).toBe(message);
    await capture("Change Screenshot", { key: "k", code: "KeyK", shiftKey: true, altKey: true });
    expect(screen.queryByRole("alert")).toBeNull();
  });

  it("refuses a combo without a modifier before calling Rust", async () => {
    await mount();
    await capture("Change Copy text", { key: "k", code: "KeyK" });
    expect(api.setFeatureOptions).not.toHaveBeenCalled();
    const text = screen.getByRole("region", { name: "Copy text" });
    expect(within(text).getByRole("alert").textContent).toContain("Add Ctrl");
  });

  it("Clear saves an empty hotkey; unbound rows have no Clear", async () => {
    await mount();
    expect(screen.queryByRole("button", { name: "Clear Copy colour hotkey" })).toBeNull();
    await act(async () => {
      fireEvent.click(screen.getByRole("button", { name: "Clear Copy text hotkey" }));
    });
    expect(api.setFeatureOptions).toHaveBeenCalledWith(
      "snip",
      expect.objectContaining({ text_hotkey: "" }),
    );
  });

  it("saves the language with every other option", async () => {
    await mount();
    await act(async () => {
      fireEvent.change(screen.getByRole("combobox", { name: "Translate into" }), {
        target: { value: "French" },
      });
    });
    expect(api.setFeatureOptions).toHaveBeenCalledWith("snip", {
      ...DEFAULTS,
      target_language: "French",
    });
  });
});
