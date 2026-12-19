// End-to-end test of the real release build: starts desktop-shell.exe, attaches msedgedriver
// (W3C WebDriver on port 4444) to its WebView2 windows, and asserts on what a user sees.
// GitHub Actions only (.github/workflows/e2e.yml); never run it on a laptop.
// OS-level input (the global hotkey, the tray icon, a desktop screenshot), window visibility and
// process/port diagnostics go through input.ps1.
// Writes <out>/result.json, <out>/result.md and one PNG per scenario; exits 1 on any failure.
import { spawn, spawnSync } from "node:child_process";
import { appendFileSync, existsSync, mkdirSync, readFileSync, writeFileSync } from "node:fs";
import { join, resolve } from "node:path";

/** Built with the cargo feature `e2e`: every window opens WebView2 debugging on port 9222. */
const APP = resolve(process.env.FLICK_EXE ?? "target/release/desktop-shell.exe");
const OUT = resolve(process.env.E2E_OUT ?? "e2e");
const DRIVER = process.env.WEBDRIVER_URL ?? "http://127.0.0.1:4444";
/** E2E_BROWSER_ARGS in apps/desktop/src-tauri/src/window.rs. */
const CDP_PORT = 9222;
const INPUT = join(import.meta.dirname, "input.ps1");
const CONF = JSON.parse(
  readFileSync(join(import.meta.dirname, "../../src-tauri/tauri.conf.json"), "utf8"),
);
/** WebView2 writes its chosen debugging port here (Tauri's user data folder). */
const ACTIVE_PORT = join(
  process.env.LOCALAPPDATA ?? "",
  CONF.identifier,
  "EBWebView",
  "DevToolsActivePort",
);
/** hotkey::DEFAULT in apps/desktop/src-tauri/src/hotkey.rs; the seeded config sets none. */
const HOTKEY = "Alt+Space";
const PRODUCT = CONF.productName;
/**
 * OS titles. window.rs sets the launcher title to the brand name (the product name here); the app
 * also owns always-visible helper windows such as
 * "<identifier>-siw" (single instance), so only an exact title identifies a window.
 */
const LAUNCHER_TITLE = PRODUCT;
const SETTINGS_TITLE = `${PRODUCT} Settings`;

/** WebDriver key codes (W3C "keys" table). */
const KEY = {
  enter: "\uE007",
  escape: "\uE00C",
  backspace: "\uE003",
  down: "\uE015",
  ctrl: "\uE009",
  release: "\uE000",
};

/** The default themes (crates/launcher-core/src/theme/registry.rs): `.launcher` paints panel. */
const THEMES = {
  dark: { name: "Dark Modern", panel: "rgb(31, 31, 31)", other: "Flick Dusk", slot: 1 },
  light: { name: "Light Modern", panel: "rgb(255, 255, 255)", other: "Flick Day", slot: 2 },
};

const sleep = (ms) => new Promise((r) => setTimeout(r, ms));

let base = "";
let cdpPort = 0;
const VARIANT = process.env.E2E_VARIANT || "typed";
const MARK = String(Math.random());
let markSet = false;
let lost = false;
let charmapAt = 0;
/** DIAG: typed-open leaves charmap running until after the next step. */
let closeCharmap = () => undefined;

/** DIAG: timestamped line to stdout and <out>/diag.log. */
function dlog(msg) {
  const line = `DIAG ${new Date().toISOString()} ${msg}`;
  console.log(line);
  appendFileSync(join(OUT, "diag.log"), `${line}\n`);
}

/** DIAG: msedgewebview2 and desktop-shell processes of the app. */
function procs() {
  try {
    return os("-Procs", "-Identifier", CONF.identifier);
  } catch (e) {
    return `procs failed: ${e}`;
  }
}

/** DIAG: sample launcher visibility and the foreground window for `ms`. */
function trace(label, ms) {
  dlog(`TRACE ${label}\n${os("-Sample", String(ms), "-Name", PRODUCT)}`);
}

/** DIAG: what is known when the session dies, then a new session on the same port. */
async function onLost(err) {
  lost = true;
  const secs = charmapAt ? ((Date.now() - charmapAt) / 1000).toFixed(1) : "n/a";
  dlog(`SESSION LOST ${secs}s after charmap: ${err.message}`);
  dlog(`PROCS NOW\n${procs()}`);
  for (const p of ["version", "list"]) {
    const t = await fetch(`http://127.0.0.1:${cdpPort}/json/${p}`).then((r) => r.text(), String);
    dlog(`/json/${p}: ${String(t).slice(0, 600)}`);
  }
  try {
    dlog(`EVENTS\n${os("-Events")}`);
  } catch (e) {
    dlog(`events failed: ${e}`);
  }
  try {
    const edge = { debuggerAddress: `127.0.0.1:${cdpPort}` };
    const caps = { capabilities: { alwaysMatch: { browserName: "webview2", "ms:edgeOptions": edge } } };
    const res = await fetch(`${DRIVER}/session`, {
      method: "POST",
      headers: { "content-type": "application/json" },
      body: JSON.stringify(caps),
    });
    const json = await res.json();
    dlog(`REATTACH ${res.status} ${JSON.stringify(json.value).slice(0, 300)}`);
    base = `${DRIVER}/session/${json.value.sessionId}`;
    pages.clear();
    current = "";
    hotkey();
    await switchToWindow("index.html");
    dlog(`MARK after reattach: ${await js("return window.__e2eMark ?? null;")} (set ${MARK})`);
    await type("=2+2");
    const s = await waitFor("4 after reattach", (x) => x.rows.some((r) => r.trim() === "4"), 5000);
    dlog(`REATTACH =2+2 works: ${JSON.stringify(s.rows)}`);
  } catch (e) {
    dlog(`REATTACH step failed: ${e}`);
  }
}

/** One WebDriver command against the current session; throws with the driver's message. */
async function wd(method, path, body) {
  const res = await fetch(`${base}${path}`, {
    method,
    headers: { "content-type": "application/json" },
    body: body === undefined ? undefined : JSON.stringify(body),
  });
  const json = await res.json();
  if (!res.ok) {
    const err = new Error(`${method} ${path}: ${json.value?.error} ${json.value?.message}`);
    if (!lost && String(json.value?.error).includes("invalid session id")) await onLost(err);
    throw err;
  }
  return json.value;
}

/** True when `url` answers at all. */
async function answers(url) {
  try {
    await fetch(url);
    return true;
  } catch {
    return false;
  }
}

/** The DevToolsActivePort file's port, or null while the file is absent. */
function activePort() {
  if (!existsSync(ACTIVE_PORT)) return null;
  const port = Number(readFileSync(ACTIVE_PORT, "utf8").split("\n")[0]);
  return Number.isInteger(port) && port > 0 ? port : null;
}

/** The port WebView2 debugging answers on: DevToolsActivePort's, else 9222; null after `ms`. */
async function debugPort(ms) {
  const end = Date.now() + ms;
  while (Date.now() < end) {
    for (const port of new Set([activePort(), CDP_PORT])) {
      if (port && (await answers(`http://127.0.0.1:${port}/json/version`))) return port;
    }
    await sleep(500);
  }
  return null;
}

/**
 * Runs input.ps1 (hidden window, so no console steals focus and hides the launcher). The first
 * call on a cold runner compiles the Add-Type block while the app indexes the disk; run 6 lost
 * row 1 to the old 30 s limit, so the limit is 120 s and a failure names status and signal.
 */
function os(...args) {
  const r = spawnSync("pwsh", ["-NoProfile", "-File", INPUT, ...args], {
    encoding: "utf8",
    timeout: 120000,
    windowsHide: true,
  });
  if (r.status !== 0) {
    const why = `status ${r.status}, signal ${r.signal}, ${r.error ?? "no spawn error"}`;
    throw new Error(`input.ps1 ${args.join(" ")} (${why}): ${r.stderr || r.stdout}`);
  }
  return r.stdout.trim();
}

/** Writes processes, command lines, listening ports and DevToolsActivePort to <out>/<name>. */
function diagnose(name) {
  try {
    os("-Diag", join(OUT, name), "-Identifier", CONF.identifier);
  } catch (e) {
    writeFileSync(join(OUT, name), `diagnostics failed: ${e}\n`);
  }
}

/** True while desktop-shell.exe is running. */
function appRunning() {
  const r = spawnSync("tasklist", ["/FI", "IMAGENAME eq desktop-shell.exe", "/NH"], {
    encoding: "utf8",
    windowsHide: true,
  });
  return r.stdout.includes("desktop-shell.exe");
}

/**
 * The app's top-level windows as the OS sees them, plus the OS foreground window (any process):
 * `{ list: [{ visible, foreground, title }], fg: { pid, process, title } }`.
 */
function desktop() {
  const list = [];
  let fg = null;
  for (const line of os("-Windows").split(/\r?\n/)) {
    const [a, b, c = "", d = ""] = line.split("\t");
    if (a === "FG") fg = { pid: b, process: c, title: d };
    else if (a) list.push({ visible: a === "1", foreground: b === "1", title: c });
  }
  return { list, fg };
}

/** True while the OS shows a window of the app titled `title`. */
const visible = (title) => desktop().list.some((w) => w.visible && w.title === title);

/** Waits until the OS shows (`want` true) or hides the window titled `title`. */
async function waitWindow(title, want, ms = 4000) {
  const end = Date.now() + ms;
  do {
    if (visible(title) === want) return;
    await sleep(200);
  } while (Date.now() < end);
  const seen = JSON.stringify(desktop());
  throw new Error(`window "${title}" never ${want ? "shown" : "hidden"}; ${seen}`);
}

/** Presses one key in the focused element of the current webview (W3C actions). */
const press = (key) =>
  wd("POST", "/actions", {
    actions: [
      {
        type: "key",
        id: "keyboard",
        actions: [
          { type: "keyDown", value: key },
          { type: "keyUp", value: key },
        ],
      },
    ],
  });

/**
 * Starts the e2e build as a user does and attaches msedgedriver to it (Microsoft's "attach"
 * approach). msedgedriver's own launch waits for DevToolsActivePort in its temp profile, but
 * Tauri gives WebView2 its own user data folder, so that file never appears there (run
 * 48259329743); WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS does not reach WebView2 either (run
 * 48264895821, env-probe.txt), hence the `e2e` cargo feature.
 */
async function newSession() {
  spawn(APP, [], { detached: true, stdio: "ignore" }).unref();
  const port = await debugPort(60000);
  if (!port) {
    diagnose("session-diag.txt");
    throw new Error("no WebView2 debugging port within 60 s (see session-diag.txt)");
  }
  if (!(await answers(`${DRIVER}/status`))) throw new Error(`msedgedriver not at ${DRIVER}`);
  cdpPort = port;
  const edge = { debuggerAddress: `127.0.0.1:${port}` };
  const match = { browserName: "webview2", "ms:edgeOptions": edge };
  const caps = { capabilities: { alwaysMatch: match } };
  const res = await fetch(`${DRIVER}/session`, {
    method: "POST",
    headers: { "content-type": "application/json" },
    body: JSON.stringify(caps),
  });
  const json = await res.json();
  if (!res.ok) {
    diagnose("session-diag.txt");
    throw new Error(`new session on port ${port}: ${JSON.stringify(json.value)}`);
  }
  return json.value.sessionId;
}

/** Runs `script` in the current webview and returns its value. */
const js = (script, ...args) => wd("POST", "/execute/sync", { script, args });
const elementId = (v) => Object.values(v)[0];
const click = (el) => wd("POST", `/element/${el}/click`, {});
const sendKeys = (el, text) => wd("POST", `/element/${el}/value`, { text });

/** Finds an element, waiting for it to render. */
async function find(using, value, ms = 8000) {
  const end = Date.now() + ms;
  let last = new Error(`no element ${value}`);
  while (Date.now() < end) {
    try {
      return elementId(await wd("POST", "/element", { using, value }));
    } catch (e) {
      last = e;
      await sleep(200);
    }
  }
  throw last;
}

/**
 * Page of each window handle, learned once. A hidden launcher's WebView2 is suspended
 * (window.rs hide -> win::webview::on_hidden, TrySuspend), so a script sent to it times out after
 * 10 s ("Timed out receiving message from renderer"); known handles are never probed again.
 */
const pages = new Map();
/** Page of the window the session is on. */
let current = "";

/** Switches the session to the webview whose page is `page` (index.html, settings.html). */
async function switchToWindow(page, ms = 10000) {
  const end = Date.now() + ms;
  do {
    for (const handle of await wd("GET", "/window/handles")) {
      if (!pages.has(handle)) {
        await wd("POST", "/window", { handle });
        const path = await js("return location.pathname;");
        pages.set(handle, path === "/" ? "/index.html" : path);
      }
      if (pages.get(handle).endsWith(page)) {
        await wd("POST", "/window", { handle });
        current = page;
        return;
      }
    }
    await sleep(300);
  } while (Date.now() < end);
  throw new Error(`no window shows ${page}`);
}

/** What the launcher shows, read from the DOM (selectors from apps/desktop/src/launcher). */
const SNAP = `
const q = (s) => document.querySelector(s);
const bar = q('[role="combobox"]');
const panel = q(".launcher");
const rows = [...document.querySelectorAll('#launcher-list [role="option"]')];
return {
  shown: q(".launcher.show") !== null,
  barFocused: bar !== null && document.activeElement === bar,
  docFocused: document.hasFocus(),
  mode: bar ? bar.getAttribute("aria-label") : null,
  input: bar ? bar.value : null,
  rows: rows.map((r) => r.querySelector(".row-title")?.textContent ?? ""),
  glyphs: rows.map((r) => r.querySelector(".row-glyph")?.textContent ?? ""),
  selected: rows.findIndex((r) => r.getAttribute("aria-selected") === "true"),
  text: panel ? panel.innerText : "",
  bg: panel ? getComputedStyle(panel).backgroundColor : null,
  dark: matchMedia("(prefers-color-scheme: dark)").matches,
  tray: q("#tray-quit") !== null,
};`;

/** Reads the launcher DOM; only while its window is visible (a hidden one is suspended). */
const snap = () => js(SNAP);

/** A short form of a snapshot for error messages (inputs can be 5,000 characters). */
const brief = (s) =>
  s && {
    shown: s.shown,
    mode: s.mode,
    input: s.input?.slice(0, 60),
    rows: s.rows.slice(0, 8),
    text: s.text.slice(0, 300),
  };

async function waitFor(what, pred, ms = 8000) {
  const end = Date.now() + ms;
  let s;
  while (Date.now() < end) {
    s = await snap();
    if (pred(s)) return s;
    await sleep(150);
  }
  throw new Error(`timed out waiting for ${what}; last: ${JSON.stringify(brief(s))}`);
}

const bar = () => find("css selector", '[role="combobox"]');
const type = async (text) => sendKeys(await bar(), text);

/** Sets the whole input at once, as a paste does: one React change event. */
const paste = (text) =>
  js(
    `const el = document.querySelector('[role="combobox"]');
    const value = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, "value");
    value.set.call(el, arguments[0]);
    el.dispatchEvent(new Event("input", { bubbles: true }));`,
    text,
  );

/** DIAG: presses the hotkey, then samples visibility and foreground for 3 s. */
function hotkey() {
  dlog(`HOTKEY press ${HOTKEY}`);
  dlog(`HOTKEY trace\n${os("-Hotkey", HOTKEY, "-Sample", "3000", "-Name", PRODUCT)}`);
}

/** Shows the launcher with the global hotkey, as a user does; retries while the app starts. */
async function show() {
  await switchToWindow("index.html");
  if (!markSet) {
    markSet = true;
    await js("window.__e2eMark = arguments[0];", MARK);
    dlog(`MARK set ${MARK}; PROCS AT START\n${procs()}`);
  }
  if (!visible(LAUNCHER_TITLE)) {
    let shown = false;
    for (let i = 0; i < 12 && !shown; i++) {
      hotkey();
      try {
        await waitWindow(LAUNCHER_TITLE, true);
        shown = true;
      } catch {
        // Not shown yet: the app may still be starting, or the key was not delivered.
      }
    }
    if (!shown) throw new Error(`launcher never shown by ${HOTKEY}`);
  }
  // `.show` is set by the reducer's "shown" event, from Rust's launcher://shown (window.rs).
  await waitFor("launcher://shown handled", (s) => s.shown);
}

/** Hides the launcher with Esc on an empty bar (reducer onEscape) and checks the OS hid it. */
async function hideWithEsc() {
  await type(KEY.escape);
  await waitWindow(LAUNCHER_TITLE, false);
}

/**
 * Puts the app back to a known state before each scenario, so one failure cannot cascade:
 * Settings closed (its Esc shortcut, shortcuts.ts closeSettings) and the session on the launcher.
 */
async function recover() {
  if (visible(SETTINGS_TITLE)) {
    await switchToWindow("settings.html");
    await press(KEY.escape);
    await waitWindow(SETTINGS_TITLE, false).catch(() => undefined);
  }
  await switchToWindow("index.html");
}

/** Back to the blank all tab: Esc clears the text, Backspace leaves the mode (shortcuts.ts). */
async function reset() {
  await show();
  let s = await snap();
  if (s.input !== "") {
    await type(KEY.escape);
    s = await waitFor("input cleared", (x) => x.input === "");
  }
  if (s.mode !== "Search") await type(KEY.backspace);
  await waitFor("all tab", (x) => x.shown && x.mode === "Search" && x.input === "");
}

async function query(text, what, pred, ms) {
  await reset();
  await type(text);
  return waitFor(what, pred, ms);
}

const results = [];

/** Screenshots the current window, unless it is the hidden (suspended) launcher. */
async function screenshot(file) {
  if (current === "index.html" && !visible(LAUNCHER_TITLE)) return "none (launcher hidden)";
  try {
    writeFileSync(join(OUT, file), Buffer.from(await wd("GET", "/screenshot"), "base64"));
    return file;
  } catch (e) {
    return `none (${e instanceof Error ? e.message : e})`;
  }
}

/** Runs one scenario, records the outcome, and screenshots the current window either way. */
async function step(name, fn) {
  const n = String(results.length + 1).padStart(2, "0");
  const r = { name, ok: true, note: "", shot: "" };
  try {
    await recover();
    r.note = (await fn(n)) ?? "";
  } catch (e) {
    r.ok = false;
    r.note = e instanceof Error ? e.message : String(e);
    r.note += `; app running: ${appRunning()}`;
  }
  r.shot = await screenshot(`${n}-${name.replace(/[^a-z0-9]+/gi, "-").toLowerCase()}.png`);
  results.push(r);
  console.log(`${r.ok ? "PASS" : "FAIL"} ${name}${r.note ? `: ${r.note}` : ""}`);
}

const must = (cond, msg) => {
  if (!cond) throw new Error(msg);
};

/** The app's own appearance report (get_appearance), read in the Settings window. */
const appearance = () => js("return window.__TAURI_INTERNALS__.invoke('get_appearance');");

/** Names on the "Current theme" rows of Settings > Appearance: [dark slot, light slot]. */
const currentThemes = () =>
  js(`return [...document.querySelectorAll(".sr")]
    .filter((r) => r.querySelector(".sr-label")?.textContent === "Current theme")
    .map((r) => r.querySelector(".sr-ctl")?.textContent ?? "");`);

/** Settings > Appearance: Change on the slot's row, filter, pick `name`, Use as. */
async function pickTheme(theme, name) {
  const row = '//div[@class="sr"][div/div[@class="sr-label"][text()="Current theme"]]';
  const change = `(${row}//button)[${theme.slot}]`;
  const filter = 'input[aria-label="Filter themes"]';
  const open = await js(`return document.querySelector('${filter}') !== null;`);
  if (open) await click(await find("xpath", change));
  await click(await find("xpath", change));
  await sendKeys(await find("css selector", filter), name.split(" ").at(-1));
  await click(await find("xpath", `//div[@role="option"][.//b[text()="${name}"]]`));
  await click(await find("xpath", '//button[contains(normalize-space(.), "Use as")]'));
  const end = Date.now() + 8000;
  while (!(await currentThemes())[theme.slot - 1]?.startsWith(name)) {
    if (Date.now() > end) throw new Error(`Settings does not show ${name} as current`);
    await sleep(200);
  }
}

/** Hides and re-shows the launcher, then waits for its panel colour to satisfy `pred`. */
async function reshowPanel(what, pred) {
  await reset();
  await hideWithEsc();
  await show();
  return waitFor(what, (s) => pred(s.bg));
}

/** Process ids of `image` (for example charmap.exe), from tasklist. */
function pidsOf(image) {
  const r = spawnSync("tasklist", ["/FI", `IMAGENAME eq ${image}`, "/FO", "CSV", "/NH"], {
    encoding: "utf8",
    windowsHide: true,
  });
  return r.stdout.split(/\r?\n/).flatMap((l) => l.match(/^"[^"]+","(\d+)"/)?.[1] ?? []);
}

/** The prefix field of Settings > Prefixes for Windows, and its saved-or-typed value. */
const PREFIX_FIELD = 'input[aria-label="Prefix for Windows"]';
const fieldValue = () => js(`return document.querySelector('${PREFIX_FIELD}')?.value ?? null;`);

/** Types `text` over the Windows prefix field and presses Enter (saves on blur). */
async function typePrefix(text) {
  const field = await find("css selector", PREFIX_FIELD);
  await click(field);
  await sendKeys(field, `${KEY.ctrl}a${KEY.release}${text}${KEY.enter}`);
}

/** Polls `read` until `pred` holds; throws with the last value. */
async function until(what, read, pred, ms = 8000) {
  const end = Date.now() + ms;
  let last;
  while (Date.now() < end) {
    last = await read();
    if (pred(last)) return last;
    await sleep(150);
  }
  throw new Error(`timed out waiting for ${what}; last: ${JSON.stringify(last)}`);
}

const EDGE = [
  ["empty", ""],
  ["300 spaces", " ".repeat(300)],
  ["5000 characters", "lorem ipsum ".repeat(420).slice(0, 5000)],
  ["emoji only =😀", "=😀"],
  ["RTL text", "مرحبا بالعالم"],
  ["=1/0", "=1/0"],
  ["= alone", "="],
];

async function scenarios() {
  await step("window shows with focus and default theme", async (n) => {
    await show();
    const s = await waitFor("bar focused", (x) => x.barFocused, 4000);
    const theme = s.dark ? THEMES.dark : THEMES.light;
    must(s.bg === theme.panel, `panel ${s.bg}, want ${theme.name} ${theme.panel}`);
    os("-Screenshot", join(OUT, `${n}-desktop.png`));
    // Focus is asserted in the page only. The OS foreground window is recorded, not asserted:
    // the runner's own consoles can hold it, so a miss is not yet evidence of an app bug.
    const { fg } = desktop();
    const owner = fg ? `${fg.process} "${fg.title}"` : "none";
    const scheme = s.dark ? "dark" : "light";
    return `shown by ${HOTKEY}; ${scheme}; ${theme.name}; hasFocus ${s.docFocused}; fg ${owner}`;
  });

  await step("calc =2+2", async () => {
    const s = await query("=2+2", "4", (x) => x.rows.some((r) => r.trim() === "4"));
    return s.rows[0];
  });
  await step("calc =10 km in miles", async () => {
    const s = await query("=10 km in miles", "6.21", (x) => x.rows[0]?.startsWith("6.21"));
    return s.rows[0];
  });
  await step("calc =1:30 indian to sydney", async () => {
    const s = await query(
      "=1:30 indian to sydney",
      "SYDNEY row with 24-hour note",
      (x) => x.rows.some((r) => r.includes("SYDNEY")) && x.text.includes("24-hour"),
    );
    return s.rows[0];
  });
  await step("calc =now in usa", async () => {
    const time = /\d:\d\d [AP]M/;
    const s = await query("=now in usa", "7 rows", (x) => x.rows.length >= 7);
    await sleep(500);
    const rows = (await snap()).rows.filter((r) => time.test(r));
    must(rows.length === 7, `${rows.length} time rows: ${JSON.stringify(rows)}`);
    return s.rows.join(" | ");
  });
  await step("calc =1:30pm ist to pst", async () => {
    const s = await query("=1:30pm ist to pst", "PST row", (x) =>
      x.rows.some((r) => r.includes("PST")),
    );
    must(!s.text.includes("24-hour"), "24-hour note shown for a time with pm");
    return s.rows[0];
  });

  // An empty `>` lists nothing by design (syscmd query returns no rows for blank text; the view
  // shows the mode's description instead), so the scenario types a command word.
  await step("commands >lock", async () => {
    const s = await query(">lock", "Lock row", (x) => x.rows.includes("Lock"));
    return `${s.rows.length} rows, first ${s.rows[0]}`;
  });
  if (VARIANT !== "none") await step("commands >charmap runs the typed program", async () => {
    // A windowed System32 program every runner has; the first one present is used.
    const root = process.env.SystemRoot ?? "C:\\Windows";
    const found = (p) => existsSync(join(root, "System32", `${p}.exe`));
    const name = ["charmap", "winver"].find(found);
    must(name, "no windowed System32 program found");
    const image = `${name}.exe`;
    const before = new Set(pidsOf(image));
    const want = `Run ${name}`;
    const killNew = () => {
      for (const pid of pidsOf(image).filter((p) => !before.has(p))) {
        spawnSync("taskkill", ["/PID", pid, "/T", "/F"], { windowsHide: true });
      }
    };
    let s = { rows: [], selected: 0 };
    if (VARIANT === "external") {
      await reset();
      await hideWithEsc();
      spawn(join(root, "System32", image), [], { detached: true, stdio: "ignore" }).unref();
    } else {
      s = await query(`>${name}`, `selected row ${want}`, (x) => x.rows[x.selected] === want);
      await type(KEY.enter);
    }
    charmapAt = Date.now();
    dlog(`CHARMAP started (${VARIANT})`);
    const started = [];
    try {
      const end = Date.now() + 10000;
      while (started.length === 0 && Date.now() < end) {
        started.push(...pidsOf(image).filter((p) => !before.has(p)));
        if (started.length === 0) await sleep(250);
      }
      must(started.length > 0, `no new ${image} process within 10 s`);
      trace("after charmap started", 3000);
    } finally {
      if (VARIANT === "typed-open") closeCharmap = killNew;
      else killNew();
    }
    await sleep(1000);
    must(appRunning(), `app process exited after starting ${image}`);
    return `row "${s.rows[s.selected]}", started ${image} pid ${started.join(",")}`;
  });
  await step("emoji :smile", async () => {
    const s = await query(":smile", "emoji row", (x) => x.rows.length > 0 && x.glyphs[0] !== "");
    return `${s.glyphs[0]} ${s.rows[0]}`;
  });
  closeCharmap();
  await step("ask ? without a provider", async () => {
    await reset();
    await type("?");
    const s = await snap();
    if (s.mode !== "Ask search") return `Ask is off by default: ? stays text (mode ${s.mode})`;
    const before = (await wd("GET", "/window/handles")).length;
    await type(`hi${KEY.enter}`);
    // No provider: the launcher shows the setup hint and Rust opens Settings > AI providers, which
    // takes focus and so hides the launcher. Either one is the hint; no network is involved.
    const end = Date.now() + 10000;
    while (Date.now() < end) {
      if ((await wd("GET", "/window/handles")).length > before) return "Settings opened";
      if (visible(LAUNCHER_TITLE) && (await snap()).text.includes("Connect a model to ask")) {
        return "setup hint";
      }
      await sleep(150);
    }
    throw new Error("no setup hint and no Settings window");
  });
  await step("the first @ says what it does, the second does not", async () => {
    const hint = "searches open windows";
    await reset();
    await type("@");
    const first = await waitFor(
      "hint line",
      (x) => x.mode === "Windows search" && x.text.includes(hint),
    );
    await hideWithEsc();
    await show();
    await reset();
    await type("@");
    await waitFor("Windows mode", (x) => x.mode === "Windows search");
    await sleep(800);
    must(!(await snap()).text.includes(hint), "the hint came back the second time");
    must(appRunning(), "app process exited after the hint step");
    return `first: ${first.text.includes(hint)}; second: none`;
  });
  await step("windows @", async () => {
    await reset();
    await type("@");
    await sleep(1500);
    const s = await snap();
    must(s.mode === "Windows search", `mode ${s.mode}`);
    must(s.rows.length > 0 || s.text.trim() !== "", "neither rows nor an empty-state text");
    return s.rows.length > 0 ? `${s.rows.length} windows` : `empty: ${s.text.slice(0, 80)}`;
  });

  await step("keyboard: Down, Esc clears, Esc hides, Backspace leaves", async () => {
    await query("=now in usa", "7 rows", (x) => x.rows.length >= 7 && x.selected === 0);
    await type(KEY.down);
    await waitFor("second row selected", (x) => x.selected === 1);
    await type(KEY.escape);
    await waitFor("input cleared, still shown", (x) => x.input === "" && x.shown);
    // Esc on an empty bar hides even inside a mode (reducer onEscape); the hidden WebView2 is
    // suspended, so the OS window, not the DOM, says it is gone.
    await hideWithEsc();
    await show();
    await waitFor("fresh bar after show", (x) => x.input === "" && x.mode === "Search");
    await type("=");
    await waitFor("Calc mode", (x) => x.mode === "Calc search");
    await type(KEY.backspace);
    await waitFor("back to all", (x) => x.mode === "Search");
  });

  for (const [label, text] of EDGE) {
    await step(`edge input: ${label}`, async () => {
      await reset();
      await paste(text);
      await sleep(800);
      const s = await snap();
      must(appRunning(), "app process exited");
      await query("=2+2", "4 after the edge input", (x) => x.rows.some((r) => r.trim() === "4"));
      return `rows ${s.rows.length}, mode ${s.mode}`;
    });
  }

  await step("settings: appearance default, switch and back", async () => {
    await reset();
    // The panel colour the launcher paints now, observed, so "back" compares to what was seen.
    const start = await snap();
    await type(`${KEY.ctrl},${KEY.release}`);
    await switchToWindow("settings.html");
    const nav = '//nav[@aria-label="Settings"]//*[contains(@class, "s-nav-item")]';
    await click(await find("xpath", `${nav}[normalize-space(.)="Appearance"]`));
    // The expected default comes from the app's own report, not from another row's state.
    const before = await appearance();
    must(before.active, `get_appearance has no active theme: ${JSON.stringify(before)}`);
    const theme = before.active.dark ? THEMES.dark : THEMES.light;
    const end = Date.now() + 8000;
    let names = [];
    while (names.length < 2 && Date.now() < end) {
      names = await currentThemes();
      await sleep(200);
    }
    must(
      names[theme.slot - 1]?.startsWith(theme.name),
      `current themes ${JSON.stringify(names)}, want ${theme.name}`,
    );
    await pickTheme(theme, theme.other);
    const other = (await appearance()).active?.id;
    must(other && other !== before.active.id, `active theme still ${other} after ${theme.other}`);
    const changed = await reshowPanel(`${theme.other} panel`, (bg) => bg !== start.bg);
    await screenshot("settings-other-theme.png");
    await switchToWindow("settings.html");
    await pickTheme(theme, theme.name);
    const back = (await appearance()).active?.id;
    must(back === before.active.id, `active theme ${back}, want ${before.active.id} again`);
    await reshowPanel(`${theme.name} panel again`, (bg) => bg === start.bg);
    // End on the Settings window so the step's screenshot shows Appearance.
    await switchToWindow("settings.html");
    return `${before.active.id} -> ${other} (${changed.bg}) -> ${back} (${start.bg})`;
  });

  await step("settings: change the Windows prefix, refuse a clash, reset", async () => {
    await reset();
    await type(`${KEY.ctrl},${KEY.release}`);
    await switchToWindow("settings.html");
    try {
      const nav = '//nav[@aria-label="Settings"]//*[contains(@class, "s-nav-item")]';
      await click(await find("xpath", `${nav}[contains(normalize-space(.), "Prefixes")]`));
      const start = await until("field", fieldValue, (v) => v !== null);
      must(start === "@", `Windows prefix ${start} at start, want @`);
      await typePrefix("!");
      await until("saved !", fieldValue, (v) => v === "!");
      await find("css selector", 'button[aria-label="Reset prefix for Windows"]');
      // The bar learns prefixes when it is shown: hide it first, then show it again.
      await switchToWindow("index.html");
      if (visible(LAUNCHER_TITLE)) await hideWithEsc();
      await reset();
      await type("!");
      await waitFor("! enters Windows mode", (x) => x.mode === "Windows search");
      await switchToWindow("settings.html");
      await typePrefix("/");
      const alert = await until(
        "clash error",
        () => js("return document.querySelector('.s-error')?.textContent ?? '';"),
        (t) => t.includes("already uses that prefix"),
      );
      await click(await find("css selector", 'button[aria-label="Reset prefix for Windows"]'));
      await until("reset to @", fieldValue, (v) => v === "@");
      await switchToWindow("index.html");
      if (visible(LAUNCHER_TITLE)) await hideWithEsc();
      await reset();
      await type("@");
      await waitFor("@ enters Windows mode again", (x) => x.mode === "Windows search");
      return `! entered Windows mode; "${alert}"; reset gives @ again`;
    } finally {
      // A failed run must not leave the changed prefix behind for the other scenarios.
      await switchToWindow("settings.html")
        .then(() => js("return window.__TAURI_INTERNALS__.invoke('set_prefixes', { map: {} });"))
        .catch(() => undefined);
    }
  });

  await step("quit from the tray menu", async () => {
    const clicked = os("-Tray", "Right", "-Name", PRODUCT);
    await waitWindow(LAUNCHER_TITLE, true);
    await switchToWindow("index.html");
    await waitFor("tray menu", (s) => s.tray);
    await click(await find("css selector", "#tray-quit"));
    const end = Date.now() + 15000;
    while (appRunning()) {
      if (Date.now() > end) throw new Error("desktop-shell.exe still running 15 s after Quit");
      await sleep(250);
    }
    current = "";
    return `${clicked}; process exited`;
  });
}

function report() {
  const passed = results.filter((r) => r.ok).length;
  writeFileSync(join(OUT, "result.json"), JSON.stringify({ app: APP, results }, null, 2));
  const md = [
    `# E2E: ${passed}/${results.length} passed`,
    "",
    "| # | Scenario | Result | Note | Screenshot |",
    "| - | - | - | - | - |",
    ...results.map((r, i) => {
      const note = r.note.replaceAll("|", "\\|");
      return `| ${i + 1} | ${r.name} | ${r.ok ? "pass" : "**FAIL**"} | ${note} | ${r.shot} |`;
    }),
  ].join("\n");
  writeFileSync(join(OUT, "result.md"), `${md}\n`);
  return passed === results.length;
}

mkdirSync(OUT, { recursive: true });
let ok = false;
try {
  base = `${DRIVER}/session/${await newSession()}`;
  await scenarios();
} catch (e) {
  results.push({ name: "session", ok: false, note: String(e), shot: "none" });
} finally {
  ok = report();
  if (base) await wd("DELETE", "").catch(() => undefined);
}
process.exit(ok ? 0 : 1);
