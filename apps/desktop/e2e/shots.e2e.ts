// Renders the built desktop front end with a mocked Tauri shell and sample data, and writes the
// PNGs the site shows (apps/web/public/shots, names from apps/web/src/lib/shots.ts). Every shot is
// 1600x1000: a 16:10 viewport scaled up by deviceScaleFactor.
import { expect, type Page, test } from "@playwright/test";

type Fixture = {
  values: Record<string, unknown>;
  errors: Record<string, { code: string; message: string }>;
  searchable: { title: string }[];
};

type Flick = { emit(event: string, payload: unknown): void; has(event: string): boolean };

/** Runs in the page before any script: stands in for the Tauri shell (invoke and events). */
function installTauri(fx: Fixture) {
  const w = window as unknown as Record<string, unknown>;
  const listeners = new Map<string, number[]>();
  let next = 1;
  const call = (id: number, data: unknown) => {
    const f = w[`_${id}`];
    if (typeof f === "function") f(data);
  };
  const invoke = async (cmd: string, args: Record<string, unknown> = {}) => {
    if (cmd === "plugin:event|listen") {
      const event = String(args.event);
      listeners.set(event, [...(listeners.get(event) ?? []), Number(args.handler)]);
      return args.handler;
    }
    const error = fx.errors[cmd];
    if (error) throw error;
    if (cmd === "search") {
      const text = String(args.text).toLowerCase();
      const items = fx.searchable.filter((i) => i.title.toLowerCase().includes(text));
      return { seq: args.seq, items, group: null };
    }
    return fx.values[cmd] ?? null;
  };
  w.__TAURI_INTERNALS__ = {
    metadata: {
      currentWindow: { label: "main" },
      currentWebview: { windowLabel: "main", label: "main" },
    },
    invoke,
    transformCallback(cb: unknown) {
      const id = next++;
      w[`_${id}`] = cb;
      return id;
    },
    unregisterCallback(id: number) {
      delete w[`_${id}`];
    },
    convertFileSrc: (path: string) => path,
  };
  w.__TAURI_EVENT_PLUGIN_INTERNALS__ = { unregisterListener: () => undefined };
  const flick: Flick = {
    emit(event, payload) {
      for (const id of listeners.get(event) ?? []) call(id, { event, id, payload });
    },
    has: (event) => (listeners.get(event)?.length ?? 0) > 0,
  };
  w.__flick = flick;
}

const item = (id: string, kind: string, title: string, subtitle: string, actions: string[]) => ({
  id,
  kind,
  title,
  subtitle,
  icon: null,
  score: 1,
  source: "sample",
  actions: actions.map((type) => ({ type })),
  payload: null,
});
const app = (id: string, title: string) =>
  item(id, "app", title, "Application", ["primary", "admin", "location"]);
const file = (id: string, title: string, subtitle: string) =>
  item(id, "file", title, subtitle, ["primary", "location", "copyPath"]);

const SEARCHABLE = [
  app("app:spotify", "Spotify"),
  app("app:chrome", "Chrome"),
  app("app:code", "VS Code"),
  app("app:notepad", "Notepad"),
  file("file:notes", "Meeting notes.txt", "Documents"),
  file("file:report", "Quarterly report.pdf", "Documents"),
];

const field = (key: string, label: string, help: string, kind: object, def: unknown) => ({
  key,
  label,
  help,
  kind,
  default: def,
  restart: false,
});
const hotkey = (key: string, label: string, def: string) =>
  field(
    key,
    label,
    "Empty means no hotkey; the Commands row still works.",
    { type: "text", placeholder: "Alt+Shift+Key" },
    def,
  );

const toggle = (key: string, label: string, help: string) =>
  field(key, label, help, { type: "bool" }, true);
const select = (key: string, label: string, help: string, options: string[]) =>
  field(key, label, help, { type: "select", options }, options[0]);

const FEATURE_SNIP = {
  id: "snip",
  title: "Snip",
  versionTag: "",
  description:
    "Hotkeys that copy text from the screen, take a screenshot, copy a colour or record the screen. Everything works offline.",
  enabled: true,
  status: "running",
  error: null,
  options: {},
  schema: {
    fields: [
      toggle("text_enabled", "Copy text", "Reads the text in the area and copies it."),
      hotkey("text_hotkey", "Hotkey", "Alt+Shift+T"),
      toggle(
        "shot_enabled",
        "Screenshot",
        "Copies the area as an image and saves it to the capture folder.",
      ),
      hotkey("shot_hotkey", "Hotkey", "Alt+Shift+S"),
      select("shot_area", "Area", "Rectangle, window or the whole screen.", [
        "rectangle",
        "window",
        "screen",
      ]),
      select("shot_format", "Image format", "WebP is saved lossless.", [
        "png",
        "jpg",
        "webp",
        "bmp",
      ]),
      field("shot_quality", "JPEG quality", "", { type: "number", min: 1, max: 100, step: 1 }, 90),
      toggle("colour_enabled", "Copy colour", "Copies the colour of the pixel you click."),
      hotkey("colour_hotkey", "Hotkey", "Alt+Shift+C"),
      select("colour_format", "Colour format", "", ["hex", "rgb", "oklch"]),
      toggle("record_enabled", "Record", "Records the screen to the capture folder."),
      hotkey("record_hotkey", "Hotkey", "Alt+Shift+R"),
      select("record_area", "Area", "", ["rectangle", "window", "screen"]),
      select("record_sound", "Sound", "", ["none", "mic", "system", "both"]),
      select("record_format", "Video format", "", ["mp4", "mp4-hevc", "wmv"]),
      field("folder", "Capture folder", "", { type: "path" }, ""),
      select("target_language", "Translate into", "Used by Translate (?=).", [
        "English",
        "French",
        "German",
        "Hindi",
        "Spanish",
      ]),
    ],
  },
};

const SHOT_PATH = "C:\\Users\\you\\Pictures\\Captures\\shot-20261215-093000.png";

const BASE: Fixture = {
  values: {
    home_items: { items: [], pins: [] },
    list_themes: [],
    list_thinking_modes: {
      modes: [
        {
          id: "sample",
          providerId: "ollama",
          providerLabel: "Local",
          model: "llama3.2",
          local: true,
          efforts: [],
        },
      ],
      selected: "sample",
      effort: "auto",
    },
    get_appearance: { scheme: "system", darkTheme: "", lightTheme: "", active: null },
    list_features: { features: [FEATURE_SNIP], onCount: 1 },
    get_about: { version: "1.0.0" },
    snip_shot: { path: SHOT_PATH, width: 360, height: 160 },
    capture_folder_info: {
      path: "C:\\Users\\you\\Pictures\\Captures",
      exists: true,
      writable: true,
      insideInstall: false,
    },
  },
  errors: { snip_session: { code: "no_capture", message: "" } },
  searchable: SEARCHABLE,
};

async function open(page: Page, url: string, scheme: "dark" | "light" = "dark") {
  await page.emulateMedia({ colorScheme: scheme });
  await page.addInitScript(installTauri, BASE);
  await page.goto(url);
  await page.evaluate(() => document.fonts.ready);
}

const emit = (page: Page, event: string, payload: unknown) =>
  page.evaluate(
    ([e, p]) => (window as unknown as { __flick: Flick }).__flick.emit(String(e), p),
    [event, payload],
  );

/** The overlay is transparent over the desktop; a plain gradient stands in for it. */
async function standInDesktop(page: Page) {
  await page.addStyleTag({
    content: "html{background:linear-gradient(135deg,#3b4a6b,#7a8fb5 55%,#c9b8a8)!important}",
  });
}

/** Waits for every CSS animation and transition to end, so no shot catches a fade or a morph. */
const shoot = async (page: Page, name: string) => {
  await page.waitForFunction(() =>
    document.getAnimations().every((a) => a.playState !== "running" && a.playState !== "pending"),
  );
  await page.screenshot({ path: `../web/public/shots/${name}.png` });
};

async function startSnip(page: Page, kind: string) {
  await open(page, "/snip.html");
  await standInDesktop(page);
  await page.waitForFunction(() =>
    (window as unknown as { __flick: Flick }).__flick.has("snip://start"),
  );
  await emit(page, "snip://start", {
    kind,
    area: "rectangle",
    width: 800,
    height: 500,
    scale: 1,
    colourFormat: "hex",
    windows: [],
  });
}

async function drag(page: Page, release: boolean) {
  await page.mouse.move(220, 140);
  await page.mouse.down();
  await page.mouse.move(420, 220, { steps: 4 });
  await page.mouse.move(580, 300, { steps: 4 });
  if (release) await page.mouse.up();
}

test.describe("launcher", () => {
  test.use({ viewport: { width: 800, height: 500 }, deviceScaleFactor: 2 });
  for (const scheme of ["dark", "light"] as const) {
    test(`launcher-${scheme}`, async ({ page }) => {
      await open(page, "/index.html", scheme);
      await page.getByRole("combobox").fill("not");
      await expect(page.getByRole("option").first()).toBeVisible();
      await shoot(page, `launcher-${scheme}`);
    });
  }

  test("ask-snip", async ({ page }) => {
    await open(page, "/index.html");
    await page.waitForFunction(() =>
      (window as unknown as { __flick: Flick }).__flick.has("explain://captured"),
    );
    const preview = "Où est la gare la plus proche ?\nTournez à gauche après le pont.";
    await emit(page, "explain://captured", {
      preview,
      length: preview.length,
      source_app: "notepad.exe",
      blocked: false,
    });
    await expect(page.getByLabel("Attached text")).toBeVisible();
    await shoot(page, "ask-snip");
  });
});

test.describe("snip overlay", () => {
  test.use({ viewport: { width: 800, height: 500 }, deviceScaleFactor: 2 });

  test("snip-select", async ({ page }) => {
    await startSnip(page, "text");
    await drag(page, false);
    await expect(page.locator(".snip-frame")).toBeVisible();
    await shoot(page, "snip-select");
  });

  test("snip-shot", async ({ page }) => {
    await startSnip(page, "shot");
    await drag(page, true);
    const toast = page.locator(".snip-card--toast");
    await expect(toast).toHaveText("Screenshot copied and saved: shot-20261215-093000.png");
    // A toast closes itself after a moment unless the pointer is on it.
    await toast.hover();
    await shoot(page, "snip-shot");
  });
});

test.describe("settings", () => {
  test.use({ viewport: { width: 1000, height: 625 }, deviceScaleFactor: 1.6 });

  test("settings-snip", async ({ page }) => {
    await open(page, "/settings.html#snip");
    await expect(page.getByRole("heading", { name: "Snip", level: 1 })).toBeVisible();
    await expect(page.getByRole("heading", { name: "Capture folder", level: 2 })).toBeVisible();
    await expect(page.getByRole("switch", { name: "Screenshot" })).toBeVisible();
    await shoot(page, "settings-snip");
  });
});
