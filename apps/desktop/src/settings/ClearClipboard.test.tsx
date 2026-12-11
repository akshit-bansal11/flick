import { cleanup, fireEvent, render, screen } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import * as api from "./api";
import { ClearClipboard } from "./ClearClipboard";

vi.mock("./api", () => ({ clipboardClear: vi.fn() }));

afterEach(() => {
  cleanup();
  vi.clearAllMocks();
});

describe("ClearClipboard", () => {
  it("cancel leaves the history alone", () => {
    render(<ClearClipboard />);
    fireEvent.click(screen.getByRole("button", { name: "Clear clipboard history" }));
    fireEvent.click(screen.getByRole("button", { name: "Cancel" }));
    expect(api.clipboardClear).not.toHaveBeenCalled();
    expect(document.activeElement).toBe(
      screen.getByRole("button", { name: "Clear clipboard history" }),
    );
  });

  it("confirm clears once and says so", async () => {
    render(<ClearClipboard />);
    fireEvent.click(screen.getByRole("button", { name: "Clear clipboard history" }));
    expect(document.activeElement).toBe(screen.getByRole("button", { name: "Confirm clear" }));
    fireEvent.click(screen.getByRole("button", { name: "Confirm clear" }));
    expect(await screen.findByText("Clipboard history cleared.")).toBeTruthy();
    expect(api.clipboardClear).toHaveBeenCalledTimes(1);
  });

  it("shows the error when clearing fails", async () => {
    vi.mocked(api.clipboardClear).mockRejectedValue({ code: "x", message: "no luck" });
    render(<ClearClipboard />);
    fireEvent.click(screen.getByRole("button", { name: "Clear clipboard history" }));
    fireEvent.click(screen.getByRole("button", { name: "Confirm clear" }));
    expect((await screen.findByRole("alert")).textContent).toBe("no luck");
  });
});
