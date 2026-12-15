import { fireEvent, screen } from "@testing-library/react";
import { act } from "react";
import { createRoot, type Root } from "react-dom/client";
import { afterEach, describe, expect, it, vi } from "vitest";
import * as api from "./api";
import { detectionText, Providers } from "./Providers";
import type { ModelView, ProviderView, SettingsChanged } from "./types";

vi.mock("./api", () => ({
  listProviders: vi.fn(),
  probeProviders: vi.fn(),
  setProvider: vi.fn(),
  setProviderOrder: vi.fn(),
  refreshProviderModels: vi.fn(),
  listModels: vi.fn(() => Promise.resolve({ providers: [], picks: [] })),
  onSettingsChanged: vi.fn(() => Promise.resolve(() => {})),
  setSecret: vi.fn(() => Promise.resolve({})),
  deleteSecret: vi.fn(() => Promise.resolve()),
  testSecret: vi.fn(),
}));

const base = {
  enabled: false,
  model: "",
  models: [] as string[],
  supports_effort: false,
  status: "off",
} as const;
const list: ProviderView[] = [
  {
    ...base,
    id: "ollama",
    title: "Ollama",
    group: "local",
    base_url: "http://localhost:11434",
    key_required: false,
    key: null,
  },
  {
    ...base,
    id: "openai",
    title: "OpenAI",
    group: "own_key",
    base_url: "https://api.openai.com/v1",
    key_required: true,
    key: null,
  },
  {
    ...base,
    id: "anthropic",
    title: "Anthropic",
    group: "own_key",
    base_url: "https://api.anthropic.com",
    key_required: true,
    key: {
      name: "provider.anthropic@api.anthropic.com",
      present: true,
      last4: "wxyz",
      host: "api.anthropic.com",
      added_at: 1,
      last_used: null,
    },
  },
];

const ported = {
  ...list[1],
  id: "ported",
  base_url: "https://api.acme.test:8443/v1",
} as ProviderView;
const second = { ...list[1], id: "second", title: "Second" } as ProviderView;

let root: Root | undefined;
let container: HTMLElement | undefined;
async function mount(l: ProviderView[] = list) {
  vi.mocked(api.listProviders).mockResolvedValue(l);
  container = document.createElement("div");
  document.body.append(container);
  root = createRoot(container);
  await act(async () => root?.render(<Providers />));
}
afterEach(() => {
  act(() => root?.unmount());
  container?.remove();
});
const click = (name: string | RegExp, i = 0) =>
  act(async () => {
    fireEvent.click(screen.getAllByRole("button", { name })[i] as HTMLElement);
  });

describe("Providers", () => {
  it("add key saves with acknowledged=true; keyless has no add key", async () => {
    await mount();
    expect(screen.getAllByRole("button", { name: /^Add key for / })).toHaveLength(1);
    await click("Add key for OpenAI");
    fireEvent.change(screen.getByLabelText("API key"), { target: { value: "sk-test" } });
    fireEvent.click(screen.getByRole("checkbox", { name: /understand/ }));
    await click("Save");
    expect(api.setSecret).toHaveBeenCalledWith("provider.openai@api.openai.com", "sk-test", true);
  });

  it("masks the key and delete needs two steps", async () => {
    await mount();
    expect(screen.getByText(/•••• wxyz · api\.anthropic\.com/)).toBeTruthy();
    await click("Remove key for Anthropic");
    expect(api.deleteSecret).not.toHaveBeenCalled();
    await click("Confirm remove key for Anthropic");
    expect(api.deleteSecret).toHaveBeenCalledWith("provider.anthropic@api.anthropic.com");
  });

  it("labels every key and options button with the provider name", async () => {
    await mount();
    for (const name of ["Test key for Anthropic", "Replace key for Anthropic"]) {
      expect(screen.getByRole("button", { name })).toBeTruthy();
    }
    await click("Remove key for Anthropic");
    expect(document.activeElement).toBe(
      screen.getByRole("button", { name: "Confirm remove key for Anthropic" }),
    );
    await click("Keep key for Anthropic");
    expect(api.deleteSecret).not.toHaveBeenCalled();
    expect(document.activeElement).toBe(
      screen.getByRole("button", { name: "Remove key for Anthropic" }),
    );
    await click("Options for Anthropic");
    expect(screen.getByRole("button", { name: "Save options for Anthropic" })).toBeTruthy();
  });

  it("shows the key help sentence without hover", async () => {
    await mount();
    const help = screen.getByText(/only sent to api\.anthropic\.com/);
    expect(help.className).toContain("sr-desc");
  });

  it("warns when the base URL host changes on a keyed provider", async () => {
    await mount();
    await click("Options for Anthropic");
    fireEvent.change(screen.getByLabelText("Base URL"), {
      target: { value: "https://other.example/v1" },
    });
    expect(screen.getByRole("alert").textContent).toMatch(/deletes the stored key/);
  });

  it("binds the secret to the hostname without the port", async () => {
    await mount([ported]);
    await click("Add key for OpenAI");
    fireEvent.change(screen.getByLabelText("API key"), { target: { value: "k" } });
    fireEvent.click(screen.getByRole("checkbox", { name: /understand/ }));
    await click("Save");
    expect(api.setSecret).toHaveBeenLastCalledWith("provider.ported@api.acme.test", "k", true);
  });

  it("does not warn on a port-only change", async () => {
    const keyed = { ...list[2], base_url: "https://api.anthropic.com:443/x" } as ProviderView;
    await mount([keyed]);
    await click("Options for Anthropic");
    fireEvent.change(screen.getByLabelText("Base URL"), {
      target: { value: "https://api.anthropic.com:8443/x" },
    });
    expect(screen.queryByRole("alert")).toBeNull();
  });

  it("saves extra models as a trimmed list", async () => {
    await mount([list[0] as ProviderView]);
    await click("Options for Ollama");
    fireEvent.change(screen.getByLabelText("Extra models"), {
      target: { value: " llama3 , ,qwen " },
    });
    await click("Save options for Ollama");
    expect(api.setProvider).toHaveBeenCalledWith(
      "ollama",
      expect.objectContaining({ models: ["llama3", "qwen"] }),
    );
  });

  it("keeps reordering within a group", async () => {
    await mount([list[1] as ProviderView, list[0] as ProviderView, second]);
    await click("Options for OpenAI");
    expect(
      (screen.getByRole("button", { name: "Move OpenAI up" }) as HTMLButtonElement).disabled,
    ).toBe(true);
    await click("Move OpenAI down");
    expect(api.setProviderOrder).toHaveBeenCalledWith(["ollama", "second", "openai"]);
  });

  it("refresh models calls the api, reloads and shows the count", async () => {
    const [ollama] = list;
    if (!ollama) throw new Error("no fixture");
    vi.mocked(api.refreshProviderModels).mockResolvedValue({
      ...ollama,
      model: "m",
      models: ["a", "b"],
    });
    await mount([ollama]);
    await click("Options for Ollama");
    const calls = vi.mocked(api.listProviders).mock.calls.length;
    await click("Refresh models for Ollama");
    expect(api.refreshProviderModels).toHaveBeenCalledWith("ollama");
    expect(vi.mocked(api.listProviders).mock.calls.length).toBeGreaterThan(calls);
    expect(screen.getByText("3 models")).toBeTruthy();
  });

  it("refresh models disables the button while running and shows errors", async () => {
    const [ollama] = list;
    if (!ollama) throw new Error("no fixture");
    let fail: (e: unknown) => void = () => {};
    vi.mocked(api.refreshProviderModels).mockReturnValue(
      new Promise((_, rej) => {
        fail = rej;
      }),
    );
    await mount([ollama]);
    await click("Options for Ollama");
    await click("Refresh models for Ollama");
    const btn = screen.getByRole("button", { name: "Refresh models for Ollama" });
    expect((btn as HTMLButtonElement).disabled).toBe(true);
    await act(async () => fail({ code: "network", message: "server unreachable" }));
    expect(screen.getByRole("alert").textContent).toMatch(/\S/);
    expect((btn as HTMLButtonElement).disabled).toBe(false);
  });

  it("a saved key triggers a refresh; a refresh error does not fail the save", async () => {
    vi.mocked(api.refreshProviderModels).mockRejectedValue({
      code: "network",
      message: "server unreachable",
    });
    await mount();
    await click("Add key for OpenAI");
    fireEvent.change(screen.getByLabelText("API key"), { target: { value: "sk-test" } });
    fireEvent.click(screen.getByRole("checkbox", { name: /understand/ }));
    await click("Save");
    expect(api.refreshProviderModels).toHaveBeenCalledWith("openai");
    expect(screen.queryByLabelText("API key")).toBeNull();
    expect(screen.getByRole("alert").textContent).toMatch(/\S/);
  });

  it("the off button disables a provider", async () => {
    const [ollama] = list;
    if (!ollama) throw new Error("no fixture");
    const on = { ...ollama, enabled: true };
    await mount([on]);
    vi.mocked(api.setProvider).mockResolvedValue(on);
    await act(async () => {
      fireEvent.click(screen.getByRole("switch", { name: "Enable Ollama" }));
    });
    expect(api.setProvider).toHaveBeenCalledWith("ollama", { enabled: false });
  });

  it("a page error clears once the next action works", async () => {
    await mount();
    vi.mocked(api.probeProviders).mockRejectedValueOnce({ message: "probe failed" });
    await click("Probe local servers");
    expect(screen.getByRole("alert").textContent).toBe("probe failed");
    vi.mocked(api.probeProviders).mockResolvedValueOnce([]);
    await click("Probe local servers");
    expect(screen.queryByRole("alert")).toBeNull();
  });
});

const model = (id: string, image = false, video = false): ModelView => ({
  id,
  efforts: [],
  image,
  video,
  priceIn: null,
  priceOut: null,
});

describe("model detection", () => {
  it("counts models, image readers and video readers", () => {
    expect(detectionText([model("a", true), model("b", true, true), model("c")])).toBe(
      "3 models detected, 2 read images, 1 read video.",
    );
    expect(detectionText([])).toBeNull();
    expect(detectionText(undefined)).toBeNull();
  });

  it("shows the summary under the provider", async () => {
    vi.mocked(api.listModels).mockResolvedValue({
      providers: [
        { id: "ollama", title: "Ollama", local: true, fetchedAt: null, models: [model("v", true)] },
      ],
      picks: [],
    });
    await mount([list[0] as ProviderView]);
    expect(screen.getByText(/1 models detected, 1 read images, 0 read video\./)).toBeTruthy();
  });

  it("names a failed fetch in plain words and clears on success", async () => {
    let fire: (p: SettingsChanged) => void = () => {};
    vi.mocked(api.onSettingsChanged).mockImplementation((cb) => {
      fire = cb;
      return Promise.resolve(() => {});
    });
    await mount([list[0] as ProviderView]);
    await act(async () => fire({ section: "models", provider: "ollama", error: "no_key" }));
    expect(screen.getByRole("status").textContent).toBe(
      "Models could not be read: add the key first.",
    );
    await act(async () => fire({ section: "models", provider: "ollama", error: "network" }));
    expect(screen.getByRole("status").textContent).toContain("did not answer");
    await act(async () => fire({ section: "models", provider: "ollama", error: "host_mismatch" }));
    expect(screen.getByRole("status").textContent).toContain("different host");
    await act(async () => fire({ section: "models" }));
    expect(screen.queryByRole("status")).toBeNull();
  });
});
