import { fireEvent, screen } from "@testing-library/react";
import { act } from "react";
import { createRoot, type Root } from "react-dom/client";
import { afterEach, describe, expect, it, vi } from "vitest";
import * as api from "./api";
import { Decision, parseLimits } from "./Decision";
import type { EngineView } from "./types";

vi.mock("./api", () => ({
  listEngines: vi.fn(),
  probeDecisionEngines: vi.fn(() => Promise.resolve([])),
  setEngine: vi.fn(),
  setSecret: vi.fn(() => Promise.resolve({})),
  deleteSecret: vi.fn(() => Promise.resolve()),
}));

const mk = (id: string, title: string, o: Partial<EngineView> = {}): EngineView => ({
  id,
  title,
  enabled: false,
  base_url: "",
  key_host: null,
  needs_key: false,
  key_present: false,
  candidates: 8,
  threshold: 0.6,
  timeout_ms: null,
  order: 0,
  ...o,
});
const list: EngineView[] = [
  mk("laya", "Laya", { base_url: "http://localhost:8000", key_host: "localhost", order: 0 }),
  mk("kev", "Kev", { order: 1 }),
  mk("llm", "Your AI provider", { order: 2 }),
  mk("jev", "Jev", {
    base_url: "https://api.typesafe.ai",
    key_host: "api.typesafe.ai",
    needs_key: true,
    order: 3,
  }),
  mk("custom", "Custom", { order: 4 }),
];

let root: Root | undefined;
let container: HTMLElement | undefined;
async function mount() {
  vi.mocked(api.listEngines).mockResolvedValue(list);
  vi.mocked(api.setEngine).mockResolvedValue(list);
  container = document.createElement("div");
  document.body.append(container);
  root = createRoot(container);
  await act(async () => root?.render(<Decision />));
}
afterEach(() => {
  act(() => root?.unmount());
  container?.remove();
});

describe("Decision", () => {
  it("shows the parser locked on and every engine off", async () => {
    await mount();
    const parser = screen.getByRole<HTMLInputElement>("switch", { name: "Enable Built-in parser" });
    expect(parser.checked).toBe(true);
    expect(parser.disabled).toBe(true);
    for (const t of ["Laya", "Kev", "Your AI provider", "Jev", "Custom"]) {
      const s = screen.getByRole<HTMLInputElement>("switch", { name: `Enable ${t}` });
      expect(s.checked).toBe(false);
    }
  });

  it("toggling calls setEngine", async () => {
    await mount();
    await act(async () => {
      fireEvent.click(screen.getByRole("switch", { name: "Enable Laya" }));
    });
    expect(api.setEngine).toHaveBeenCalledWith("laya", { enabled: true });
  });

  it("Jev without a key shows Add key and saves under the engine name", async () => {
    await mount();
    expect(screen.getByText("No key")).toBeTruthy();
    await act(async () => {
      fireEvent.click(screen.getByRole("button", { name: "Add key for Jev" }));
    });
    fireEvent.change(screen.getByLabelText("API key"), { target: { value: "jv-test" } });
    fireEvent.click(screen.getByRole("checkbox", { name: /understand/ }));
    await act(async () => {
      fireEvent.click(screen.getByRole("button", { name: "Save" }));
    });
    expect(api.setSecret).toHaveBeenCalledWith("engine.jev@api.typesafe.ai", "jv-test", true);
  });

  it("an engine that is off shows no status pill beside its Off switch", async () => {
    await mount();
    const pills = [...(container?.querySelectorAll(".pv-pill") ?? [])].map((p) => p.textContent);
    expect(pills).toEqual(["✓Always on", "–No key"]);
  });

  it("every base URL row says what the URL is for", async () => {
    await mount();
    for (const t of ["Laya", "Kev", "Jev", "Custom"]) {
      const row = screen.getByText(`${t} base URL`).closest(".sr");
      expect(row?.textContent).toContain("Where Flick sends file names");
    }
  });

  it("a mistyped limit says what is wrong and saves nothing", async () => {
    await mount();
    vi.mocked(api.setEngine).mockClear();
    fireEvent.change(screen.getByLabelText("Threshold (0 to 1)"), { target: { value: "high" } });
    await act(async () => {
      fireEvent.click(screen.getByRole("button", { name: "Save limits" }));
    });
    expect(screen.getByRole("alert").textContent).toContain("Threshold must be");
    expect(api.setEngine).not.toHaveBeenCalled();
  });

  it("a failed key removal is shown, not swallowed", async () => {
    vi.mocked(api.deleteSecret).mockRejectedValueOnce({ message: "Credential Manager is locked" });
    const keyed = list.map((e) => (e.id === "jev" ? { ...e, key_present: true } : e));
    vi.mocked(api.listEngines).mockResolvedValue(keyed);
    container = document.createElement("div");
    document.body.append(container);
    root = createRoot(container);
    await act(async () => root?.render(<Decision />));
    fireEvent.click(screen.getByRole("button", { name: "Remove key for Jev" }));
    await act(async () => {
      fireEvent.click(screen.getByRole("button", { name: "Confirm remove key for Jev" }));
    });
    expect(screen.getByRole("alert").textContent).toBe("Credential Manager is locked");
  });
});

describe("parseLimits", () => {
  it("accepts whole candidates 1 to 8 and a threshold 0 to 1", () => {
    expect(parseLimits(" 3 ", "0.9")).toEqual({ candidates: 3, threshold: 0.9 });
    expect(parseLimits("8", "1")).toEqual({ candidates: 8, threshold: 1 });
    expect(parseLimits("1", "0")).toEqual({ candidates: 1, threshold: 0 });
  });

  it("rejects empty, fractional, out-of-range and non-numeric values", () => {
    for (const c of ["", "0", "9", "2.5", "two"]) {
      expect(parseLimits(c, "0.6")).toMatch(/^Candidates/);
    }
    for (const t of ["", "-0.1", "1.1", "high", "Infinity"]) {
      expect(parseLimits("3", t)).toMatch(/^Threshold/);
    }
  });
});
