import { fireEvent, screen } from "@testing-library/react";
import { act } from "react";
import { createRoot, type Root } from "react-dom/client";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import * as api from "./api";
import { cheapestFirst, priceText } from "./modelOptions";
import { Models } from "./Models";
import type { ModelList, ModelView, ProviderView } from "./types";

vi.mock("./api", () => ({
  listModels: vi.fn(),
  listProviders: vi.fn(),
  setModelPick: vi.fn(() => Promise.resolve()),
  refreshProviderModels: vi.fn(() => Promise.resolve({})),
  getKeyBindings: vi.fn(() => Promise.resolve({})),
  setKeyBindings: vi.fn(() => Promise.resolve({})),
  onSettingsChanged: vi.fn(() => Promise.resolve(() => {})),
}));

const m = (id: string, o: Partial<ModelView> = {}): ModelView => ({
  id,
  efforts: [],
  image: false,
  video: false,
  priceIn: null,
  priceOut: null,
  ...o,
});

const provider = (id: string, enabled = true) => ({ id, title: id.toUpperCase(), enabled });

const data = (picks: ModelList["picks"] = []): ModelList => ({
  providers: [
    {
      id: "oa",
      title: "OA",
      local: false,
      fetchedAt: "2026-12-01T00:00:00Z",
      models: [
        m("big", { priceIn: 5, priceOut: 15, image: true }),
        m("cheap", { priceIn: 0.1, priceOut: 0.2, efforts: ["low", "high"] }),
        m("mystery"),
      ],
    },
  ],
  picks,
});

let root: Root | undefined;
let container: HTMLElement | undefined;

async function mount(list: ModelList, providers = [provider("oa")], nav = vi.fn()) {
  vi.mocked(api.listModels).mockResolvedValue(list);
  vi.mocked(api.listProviders).mockResolvedValue(providers as unknown as ProviderView[]);
  container = document.createElement("div");
  document.body.append(container);
  root = createRoot(container);
  await act(async () => root?.render(<Models onNavigate={nav} />));
}

beforeEach(() => Object.assign(globalThis, { IS_REACT_ACT_ENVIRONMENT: true }));
afterEach(() => {
  act(() => root?.unmount());
  container?.remove();
  vi.clearAllMocks();
});

const select = (name: string) => screen.getByLabelText(name) as HTMLSelectElement;

describe("modelOptions", () => {
  it("prices read in words and unknown ranks last", () => {
    expect(priceText({ priceIn: 0.1, priceOut: 0.2 })).toBe("$0.1 in, $0.2 out per 1M tokens");
    expect(priceText({ priceIn: 0, priceOut: 0 })).toBe("free");
    expect(priceText({ priceIn: null, priceOut: null })).toBe("price unknown");
    const sorted = cheapestFirst([
      m("z"),
      m("a", { priceIn: 2, priceOut: 2 }),
      m("b", { priceIn: 0, priceOut: 0 }),
    ]);
    expect(sorted.map((x) => x.id)).toEqual(["b", "a", "z"]);
  });
});

describe("Models", () => {
  it("the Auto option names what the role resolves to", async () => {
    await mount(
      data([
        {
          role: "ask",
          id: null,
          resolved: { providerId: "oa", model: "cheap", auto: true },
        },
        { role: "snip_image", id: null, resolved: null },
      ]),
    );
    const ask = select("Ask model");
    expect(ask.options[0]?.textContent).toBe(
      "Auto: OA · cheap ($0.1 in, $0.2 out per 1M tokens)",
    );
    expect(select("Image").options[0]?.textContent).toBe(
      "Auto: none. No image-capable model among your providers.",
    );
    expect(select("Video").options[0]?.textContent).toContain("No video-capable model");
  });

  it("lists models cheapest first with tags", async () => {
    await mount(data());
    const opts = [...select("Ask model").options].slice(1).map((o) => o.textContent);
    expect(opts).toEqual([
      "cheap ($0.1 in, $0.2 out per 1M tokens, effort low/high)",
      "big ($5 in, $15 out per 1M tokens, img)",
      "mystery (price unknown)",
    ]);
  });

  it("picking sends the role and id; Auto sends null", async () => {
    await mount(data());
    await act(async () => {
      fireEvent.change(select("Translate model"), { target: { value: "oa/big" } });
    });
    expect(api.setModelPick).toHaveBeenCalledWith("translate", "oa/big");
    await act(async () => {
      fireEvent.change(select("Translate model"), { target: { value: "" } });
    });
    expect(api.setModelPick).toHaveBeenLastCalledWith("translate", null);
  });

  it("warns, but allows, a model without the capability", async () => {
    await mount(data([{ role: "snip_image", id: "oa/cheap", resolved: null }]));
    expect(screen.getByRole("note").textContent).toContain("may not read images");
    expect(select("Image").value).toBe("oa/cheap");
  });

  it("no warning for a capable model", async () => {
    await mount(data([{ role: "snip_image", id: "oa/big", resolved: null }]));
    expect(screen.queryByRole("note")).toBeNull();
  });

  it("empty state links to Providers", async () => {
    const nav = vi.fn();
    await mount({ providers: [], picks: [] }, [], nav);
    expect(screen.getByText("Add a provider first")).toBeTruthy();
    await act(async () => {
      fireEvent.click(screen.getByRole("button", { name: "Open Providers" }));
    });
    expect(nav).toHaveBeenCalledWith("providers");
  });

  it("hides models of a provider that is not enabled", async () => {
    await mount(data(), [provider("oa", false)]);
    expect(screen.getByText("Add a provider first")).toBeTruthy();
  });

  it("Refresh models calls refresh for that provider", async () => {
    await mount(data());
    await act(async () => {
      fireEvent.click(screen.getByRole("button", { name: "Refresh OA models" }));
    });
    expect(api.refreshProviderModels).toHaveBeenCalledWith("oa");
  });
});

describe("Models and Ask keys", () => {
  it("shows the three Ask key rows under the Ask section", async () => {
    await mount(data());
    for (const name of ["Change Next model", "Change Next effort", "Change Previous mode tab"]) {
      expect(screen.getByRole("button", { name })).toBeTruthy();
    }
  });
});
