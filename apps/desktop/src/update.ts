import { APP_DISPLAY_NAME } from "./brand";

/** Mirrors `Status` in src-tauri/src/update.rs. */
export type UpdateStatus =
  | { state: "idle"; lastChecked: number | null }
  | { state: "checking" }
  | { state: "available"; version: string }
  | { state: "downloading"; version: string; progress: { unit: "percent" | "mb"; value: number } }
  | { state: "installing"; version: string }
  | { state: "checkFailed" }
  | { state: "installFailed"; version: string };

export type UpdateAction = "check" | "install" | "page";

export interface UpdateButton {
  label: string;
  action: UpdateAction;
  disabled?: boolean;
}

export interface UpdateView {
  text: string;
  /** For screen readers: the text without the download's moving number. */
  announce: string;
  buttons: UpdateButton[];
}

const two = (n: number) => String(n).padStart(2, "0");

/** "today, 09:12", or "21 Dec, 09:12" for an earlier day. `unix` is in seconds. */
export function checkedAt(unix: number, now: Date): string {
  const d = new Date(unix * 1000);
  const day =
    d.toDateString() === now.toDateString()
      ? "today"
      : d.toLocaleDateString("en-GB", { day: "numeric", month: "short" });
  return `${day}, ${two(d.getHours())}:${two(d.getMinutes())}`;
}

const view = (text: string, buttons: UpdateButton[], announce = text): UpdateView => ({
  text,
  announce,
  buttons,
});

const CHECK: UpdateButton = { label: "Check now", action: "check" };
const BUSY: UpdateButton = { ...CHECK, disabled: true };

/** What Settings shows for a status. */
export function updateView(status: UpdateStatus, now: Date): UpdateView {
  switch (status.state) {
    case "idle":
      return view(
        status.lastChecked === null
          ? "Not checked yet"
          : `Up to date. Last checked ${checkedAt(status.lastChecked, now)}`,
        [CHECK],
      );
    case "checking":
      return view("Checking…", [BUSY]);
    case "available":
      return view(`${APP_DISPLAY_NAME} ${status.version} is available`, [
        { label: "Install", action: "install" },
        { label: "What's new", action: "page" },
      ]);
    case "downloading": {
      const { unit, value } = status.progress;
      const head = `Downloading ${status.version}…`;
      return view(`${head} ${value}${unit === "percent" ? "%" : " MB"}`, [BUSY], head);
    }
    case "installing":
      return view(`Installing. ${APP_DISPLAY_NAME} will restart.`, [BUSY]);
    case "checkFailed":
      return view("Could not check for updates. Check your connection and try again.", [
        { label: "Try again", action: "check" },
      ]);
    case "installFailed":
      return view(`${APP_DISPLAY_NAME} ${status.version} could not be installed.`, [
        { label: "Try again", action: "install" },
        { label: "Open release page", action: "page" },
      ]);
  }
}

/** The version a click would install, else null. */
export const offeredVersion = (s: UpdateStatus | null): string | null =>
  s?.state === "available" || s?.state === "installFailed" ? s.version : null;

/** The tray menu's update item. */
export function trayUpdateLabel(s: UpdateStatus | null): string {
  switch (s?.state) {
    case "available":
      return `install ${s.version}`;
    case "installFailed":
      return `retry install ${s.version}`;
    case "downloading":
      return `downloading ${s.version}…`;
    case "installing":
      return "installing…";
    case "checking":
      return "checking…";
    default:
      return "check for updates";
  }
}
