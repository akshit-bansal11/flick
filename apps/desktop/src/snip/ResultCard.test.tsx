import { fireEvent, render, screen } from "@testing-library/react";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { ResultCard } from "./ResultCard";
import { type Event, initialState, type State } from "./reducer";
import type { SnipResult } from "./types";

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
});
