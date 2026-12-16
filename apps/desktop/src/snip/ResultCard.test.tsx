import { cleanup, fireEvent, render, screen } from "@testing-library/react";
import { beforeEach, describe, expect, it, vi } from "vitest";
import * as launcher from "../ipc";
import { ResultCard } from "./ResultCard";
import { type Event, initialState, type State } from "./reducer";
import * as ipc from "./snipIpc";
import type { AiResult, SnipResult } from "./types";

vi.mock("./snipIpc", () => ({ copyText: vi.fn(() => Promise.resolve()) }));
vi.mock("../ipc", () => ({ openSettings: vi.fn(() => Promise.resolve()) }));

const SCREEN = { w: 1000, h: 600 };

beforeEach(() => {
  // jsdom has no ResizeObserver; the card only uses it to re-place itself.
  vi.stubGlobal(
    "ResizeObserver",
    class {
      observe = vi.fn();
      disconnect = vi.fn();
    },
  );
});

const done = (result: SnipResult): State => ({
  ...initialState,
  phase: "result",
  screen: SCREEN,
  result,
});

const show = (state: State, dispatch = vi.fn<(e: Event) => void>()) => {
  render(<ResultCard state={state} dispatch={dispatch} />);
  return dispatch;
};

describe("ResultCard", () => {
  it("toasts copied text in a live region", () => {
    show(done({ kind: "text", lines: 3 }));
    expect(screen.getByRole("status").textContent).toBe("Copied 3 lines.");
  });

  it("toasts a screenshot with its file name", () => {
    show(done({ kind: "shot", path: "D:\\Shots\\shot-20261215-093000.png" }));
    expect(screen.getByRole("status").textContent).toBe(
      "Screenshot copied and saved: shot-20261215-093000.png",
    );
  });

  it("toasts a colour with a swatch", () => {
    show(done({ kind: "colour", hex: "#1E90FF", text: "rgb(30, 144, 255)" }));
    const status = screen.getByRole("status");
    expect(status.textContent).toBe("Copied rgb(30, 144, 255)");
    expect(status.querySelector(".snip-swatch")).not.toBeNull();
  });

  it("keeps the error dialog with its fix button", () => {
    const state: State = {
      ...initialState,
      phase: "error",
      screen: SCREEN,
      error: { code: "no_text", message: "" },
    };
    const dispatch = show(state);
    expect(screen.getByRole("dialog").textContent).toContain("No text found in this area.");
    fireEvent.click(screen.getByRole("button", { name: /Snip again/ }));
    expect(dispatch).toHaveBeenCalledWith({ type: "again" });
  });

  it("shows no translation leftovers", () => {
    show(done({ kind: "text", lines: 1 }));
    expect(document.body.textContent).not.toMatch(/Translat|Natural|Literal|Original/);
  });

  const ai: AiResult = {
    original: "hola mundo",
    thumbnail: "",
    result: "hello world",
    provider: "openrouter",
    model: "vision-mini",
    auto: true,
  };

  it("puts the original next to the answer with the model, and copies the answer", () => {
    show({ ...done({ kind: "ai", ai }), kind: "ai_text" });
    const card = screen.getByRole("dialog");
    expect(card.textContent).toContain("Text to AI");
    expect(card.querySelector(".snip-source")?.textContent).toBe("hola mundo");
    expect(card.textContent).toContain("hello world");
    expect(card.textContent).toContain("vision-mini");
    fireEvent.click(screen.getByRole("button", { name: "Copy result" }));
    expect(ipc.copyText).toHaveBeenCalledWith("hello world");
  });

  it("shows the thumbnail for a screenshot", () => {
    const url = "data:image/png;base64,QUJD";
    const shot = { ...ai, original: "", thumbnail: url };
    show({ ...done({ kind: "ai", ai: shot }), kind: "ai_shot" });
    expect(screen.getByRole("img").getAttribute("src")).toBe(url);
  });

  it("shows a skeleton while the model works", () => {
    show({ ...initialState, phase: "working", kind: "ai_shot", screen: SCREEN });
    expect(screen.getByRole("dialog").textContent).toContain("Waiting for the answer");
    expect(screen.queryByRole("button", { name: "Copy result" })).toBeNull();
  });

  it("sends anyway after a warning and opens Models when no model fits", () => {
    const failed = (code: string, message = ""): State => ({
      ...initialState,
      phase: "error",
      kind: "ai_shot",
      screen: SCREEN,
      error: { code, message },
    });
    const dispatch = show(failed("unchecked"));
    fireEvent.click(screen.getByRole("button", { name: /Send anyway/ }));
    expect(dispatch).toHaveBeenCalledWith({ type: "rerun", force: true });
    cleanup();
    const message = "None of your models reads images. Add one in Settings > Providers.";
    show(failed("no_model", message));
    expect(screen.getByRole("dialog").textContent).toContain(message);
    fireEvent.click(screen.getByRole("button", { name: /Open Models/ }));
    expect(launcher.openSettings).toHaveBeenCalledWith("models");
  });

  it("shows the recording next to the answer, with Cancel while it is sent", () => {
    const file = { name: "rec.mp4", path: "D:\\rec.mp4", bytes: 2_400_000, durationMs: 65_400 };
    const base = { ...initialState, kind: "ai_video", screen: SCREEN, video: file } as const;
    const dispatch = show({ ...base, phase: "working", stage: "sending" });
    const card = screen.getByRole("dialog");
    expect(card.textContent).toContain("rec.mp4");
    expect(card.textContent).toContain("2.4 MB · 1:05");
    expect(card.textContent).toContain("Sending the recording to your model");
    fireEvent.click(screen.getByRole("button", { name: /Cancel/ }));
    expect(dispatch).toHaveBeenCalledWith({ type: "close" });
    cleanup();
    const message = "HTTP 413: request too large";
    show({ ...base, phase: "error", error: { code: "offline_or_other", message } });
    expect(screen.getByRole("dialog").textContent).toContain(message);
  });
});
