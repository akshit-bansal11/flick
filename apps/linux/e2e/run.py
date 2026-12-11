#!/usr/bin/env python3
"""End-to-end test of the published Linux app on a virtual X display.

GitHub Actions only (.github/workflows/e2e-linux.yml); never run it on a laptop. The workflow starts Xvfb, openbox and a D-Bus
session, then this script starts the app, drives it with xdotool as a user would (the global hotkey, typed text, keys) and reads
what the bar shows from the JSON file the app writes when FLICK_E2E_STATE is set (apps/linux/src/Flick.Linux/Ui/Bar/E2eState.cs).
Window visibility comes from the X server (xdotool search --onlyvisible), screenshots from ImageMagick's import.
Writes <out>/result.json, <out>/result.md and one PNG per scenario. Exits 0 when the scenarios ran, whatever they found: the
workflow's last step fails the job on a FAIL row, after the artifact is uploaded.
"""

import json
import os
import re
import socket
import subprocess
import sys
import time
from pathlib import Path

APP = os.environ["FLICK_BIN"]
OUT = Path(os.environ.get("E2E_OUT", "e2e")).resolve()
STATE = Path(os.environ["FLICK_E2E_STATE"])
# InstanceSocket.DefaultPath: $XDG_RUNTIME_DIR/flick.sock.
SOCKET = Path(os.environ["XDG_RUNTIME_DIR"]) / "flick.sock"
# Hotkeys.LinuxDefault (apps/linux/src/Flick.Core/Util/Hotkeys.cs); a fresh config sets no other.
HOTKEY = "ctrl+alt+space"
# Window titles: BarWindow (Brand.DisplayName), SettingsWindow, OnboardingWindow on first run. Exact, as regexes for xdotool.
BAR = "^Flick$"
SETTINGS = "^Flick Settings$"
WELCOME = "^Welcome to Flick$"
# The default themes (Brand.DefaultThemeId / DefaultThemeLightId); which one depends on the desktop's colour scheme.
DEFAULT_THEMES = {"Dark Modern", "Light Modern"}

app = None
results = []


class Fail(Exception):
    pass


def must(cond, msg):
    if not cond:
        raise Fail(msg)


def sh(*args, timeout=15):
    """Runs a command; returns its stdout, stripped. Never raises on a non-zero exit."""
    try:
        r = subprocess.run(args, capture_output=True, text=True, timeout=timeout)
        return r.stdout.strip()
    except subprocess.TimeoutExpired:
        return ""


def alive():
    return app is not None and app.poll() is None


def visible(pattern):
    return sh("xdotool", "search", "--onlyvisible", "--name", pattern) != ""


def wait_window(pattern, want, timeout=6):
    end = time.monotonic() + timeout
    while True:
        if visible(pattern) == want:
            return
        if time.monotonic() > end:
            raise Fail(f'window "{pattern}" never {"shown" if want else "hidden"}')
        time.sleep(0.2)


def close_window(title):
    """Asks the window manager to close the window (WM_DELETE_WINDOW), as its close button does."""
    sh("wmctrl", "-F", "-c", title)


def snap():
    try:
        return json.loads(STATE.read_text(encoding="utf-8"))
    except (OSError, ValueError):
        return None


def brief(s):
    if not s:
        return s
    return {k: (v[:60] if k == "input" else v[:8] if k == "rows" else v) for k, v in s.items()}


def wait(what, pred, timeout=8):
    end = time.monotonic() + timeout
    s = None
    while time.monotonic() < end:
        s = snap()
        if s is not None and pred(s):
            return s
        time.sleep(0.15)
    raise Fail(f"timed out waiting for {what}; last: {json.dumps(brief(s), ensure_ascii=False)}")


def key(*keys):
    sh("xdotool", "key", "--clearmodifiers", *keys)


def type_text(text, timeout=180):
    if text:
        sh("xdotool", "type", "--delay", "2", "--", text, timeout=timeout)


def show():
    """Shows the bar with the global hotkey, as a user does; retries while the app starts."""
    if not visible(BAR):
        for _ in range(10):
            key(HOTKEY)
            try:
                wait_window(BAR, True, 3)
                break
            except Fail:
                pass  # Not up yet, or the key was not delivered.
        else:
            raise Fail(f"bar never shown by {HOTKEY}")
    return wait("bar shown", lambda s: s["shown"])


def reset():
    """Back to the blank all tab: Esc clears the text, Backspace leaves the mode."""
    s = show()
    if s["input"] != "":
        key("Escape")
        s = wait("input cleared", lambda x: x["input"] == "")
    if s["mode"] != "Search":
        key("BackSpace")
    return wait("all tab", lambda x: x["shown"] and x["mode"] == "Search" and x["input"] == "")


def query(text, what, pred, timeout=8):
    reset()
    type_text(text)
    return wait(what, pred, timeout)


def recover():
    """Closes what a failed scenario may have left open, so one failure cannot cascade."""
    for title, pattern in (("Flick Settings", SETTINGS), ("Welcome to Flick", WELCOME)):
        if visible(pattern):
            close_window(title)
            try:
                wait_window(pattern, False)
            except Fail:
                pass


def screenshot(name):
    sh("import", "-window", "root", str(OUT / name), timeout=20)
    return name if (OUT / name).exists() else "none"


def step(name, fn):
    n = f"{len(results) + 1:02d}"
    r = {"name": name, "ok": True, "note": "", "shot": ""}
    try:
        must(alive(), "app process is not running")
        if results:  # The first scenario checks the welcome window, so nothing is closed before it.
            recover()
        r["note"] = fn() or ""
    except Exception as e:  # noqa: BLE001 - every failure is a FAIL row, never a crash of the runner
        r["ok"] = False
        r["note"] = str(e)
    r["shot"] = screenshot(f"{n}-{re.sub(r'[^a-z0-9]+', '-', name.lower()).strip('-')}.png")
    results.append(r)
    print(f"{'PASS' if r['ok'] else 'FAIL'} {name}{': ' + r['note'] if r['note'] else ''}", flush=True)


EDGE = [
    ("empty", ""),
    ("300 spaces", " " * 300),
    ("5000 characters", ("lorem ipsum " * 420)[:5000]),
    ("emoji only =\U0001F600", "=\U0001F600"),
    ("RTL text", "\u0645\u0631\u062d\u0628\u0627 \u0628\u0627\u0644\u0639\u0627\u0644\u0645"),
    ("=1/0", "=1/0"),
    ("= alone", "="),
]


def scenarios():
    def first_run():
        wait_window(WELCOME, True, 60)
        close_window("Welcome to Flick")
        wait_window(WELCOME, False)
        return "welcome window shown on a fresh config, closed"

    step("first run opens the welcome window", first_run)

    def shown():
        s = show()
        active = sh("xdotool", "getactivewindow", "getwindowname")
        must(active == "Flick", f'active window "{active}", want the bar')
        must(s["theme"] in DEFAULT_THEMES, f'theme "{s["theme"]}", want Dark Modern or Light Modern')
        return f"shown by {HOTKEY}; active window {active}; theme {s['theme']}"

    step("shown by hotkey and bar focused", shown)

    step("calc =2+2", lambda: query("=2+2", "4", lambda x: any(r.strip() == "4" for r in x["rows"]))["rows"][0])
    step("calc =10 km in miles", lambda: query("=10 km in miles", "6.21", lambda x: x["rows"][:1] and x["rows"][0].startswith("6.21"))["rows"][0])
    step(
        "calc =1:30 indian to sydney",
        lambda: query("=1:30 indian to sydney", "SYDNEY row", lambda x: any("SYDNEY" in r.upper() for r in x["rows"]))["rows"][0],
    )

    def now_in_usa():
        clock = re.compile(r"\d:\d\d")
        s = query("=now in usa", "several time rows", lambda x: sum(1 for r in x["rows"] if clock.search(r)) >= 2)
        return " | ".join(s["rows"])

    step("calc =now in usa", now_in_usa)

    def commands():
        # Lock and Sign out need this process's own logind session. A CI job runs under the runner service, not a login, so the
        # app does not offer them there (as on Windows, a command the computer cannot do is hidden). Empty Trash needs only gio.
        s = query(">empty trash", "Empty Trash row", lambda x: "Empty Trash" in x["rows"])
        return f"{len(s['rows'])} rows, first {s['rows'][0]}"

    step("commands >empty trash", commands)
    step("emoji :smile", lambda: query(":smile", "emoji rows", lambda x: len(x["rows"]) > 0)["rows"][0])

    def ask():
        reset()
        type_text("?")
        time.sleep(0.5)
        s = snap()
        if s["mode"] != "Query":
            return f"Ask is off: ? stays text (mode {s['mode']})"
        type_text("hi")
        key("Return")
        # No provider: the bar shows the setup hint, and the reducer opens Settings > AI providers, which hides the bar.
        end = time.monotonic() + 10
        while time.monotonic() < end:
            if visible(SETTINGS):
                return "Settings opened at AI providers"
            s = snap()
            if s and s["noProvider"]:
                return "setup hint"
            time.sleep(0.15)
        raise Fail("no setup hint and no Settings window")

    step("ask ?hi without a provider", ask)

    def windows():
        reset()
        type_text("@")
        time.sleep(1.5)
        s = snap()
        must(s["mode"] == "Windows", f"mode {s['mode']}")
        must(alive(), "app process exited")
        return f"{len(s['rows'])} windows: {s['rows'][:5]}"

    step("windows @", windows)

    def keyboard():
        query("=now in usa", "rows, first selected", lambda x: len(x["rows"]) >= 2 and x["selected"] == 0)
        key("Down")
        wait("second row selected", lambda x: x["selected"] == 1)
        key("Escape")
        wait("input cleared, still shown", lambda x: x["input"] == "" and x["shown"])
        key("Escape")
        wait("bar hidden", lambda x: not x["shown"])
        wait_window(BAR, False)
        show()
        wait("fresh bar after show", lambda x: x["input"] == "" and x["mode"] == "Search")
        type_text("=")
        wait("Calc mode", lambda x: x["mode"] == "Calc")
        key("BackSpace")
        wait("back to all", lambda x: x["mode"] == "Search")

    step("keyboard: Down, Esc clears, Esc hides, Backspace leaves", keyboard)

    for label, text in EDGE:

        def edge(text=text):
            reset()
            type_text(text)
            time.sleep(0.8)
            s = snap()
            must(alive(), "app process exited")
            query("=2+2", "4 after the edge input", lambda x: any(r.strip() == "4" for r in x["rows"]))
            return f"input length {len(s['input'])} of {len(text)}, rows {len(s['rows'])}, mode {s['mode']}"

        step(f"edge input: {label}", edge)

    def settings():
        reset()
        key("ctrl+comma")
        wait_window(SETTINGS, True, 10)
        s = snap()
        must(s["theme"] in DEFAULT_THEMES, f'theme "{s["theme"]}", want Dark Modern or Light Modern')
        screenshot("settings-open.png")
        close_window("Flick Settings")
        wait_window(SETTINGS, False)
        return f"Settings opened; theme {s['theme']}"

    step("settings opens, default theme", settings)

    def quit_app():
        # No tray host runs under Xvfb, so the tray's Quit cannot be clicked. The instance socket's "quit" reaches the same
        # Shell.Handle(Command.Quit) -> lifetime.Shutdown() the tray row calls.
        with socket.socket(socket.AF_UNIX, socket.SOCK_STREAM) as client:
            client.settimeout(5)
            client.connect(str(SOCKET))
            client.sendall(b"quit\n")
        try:
            code = app.wait(timeout=15)
        except subprocess.TimeoutExpired:
            raise Fail("process still running 15 s after quit") from None
        return f"process exited with {code}"

    step("quit ends the process", quit_app)


def report():
    passed = sum(1 for r in results if r["ok"])
    (OUT / "result.json").write_text(json.dumps({"app": APP, "results": results}, indent=2, ensure_ascii=False), encoding="utf-8")
    lines = [
        f"# E2E Linux: {passed}/{len(results)} passed",
        "",
        "| # | Scenario | Result | Note | Screenshot |",
        "| - | - | - | - | - |",
    ]
    for i, r in enumerate(results, 1):
        note = r["note"].replace("|", "\\|").replace("\n", " ")
        lines.append(f"| {i} | {r['name']} | {'pass' if r['ok'] else '**FAIL**'} | {note} | {r['shot']} |")
    (OUT / "result.md").write_text("\n".join(lines) + "\n", encoding="utf-8")


def main():
    global app
    OUT.mkdir(parents=True, exist_ok=True)
    out = open(OUT / "app.stdout.txt", "wb")
    err = open(OUT / "app.stderr.txt", "wb")
    try:
        app = subprocess.Popen([APP], stdout=out, stderr=err, stdin=subprocess.DEVNULL)
        scenarios()
    except Exception as e:  # noqa: BLE001 - recorded as a FAIL row
        results.append({"name": "runner", "ok": False, "note": str(e), "shot": "none"})
    finally:
        report()
        if alive():
            app.terminate()
            try:
                app.wait(timeout=10)
            except subprocess.TimeoutExpired:
                app.kill()
        out.close()
        err.close()
    return 0


if __name__ == "__main__":
    sys.exit(main())
