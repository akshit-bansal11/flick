import { type Entered, isEntered } from "./reducer";

const KEY = "prefix-hints-shown";

/** Modes whose one-time hint was shown in an earlier session. */
export const loadHinted = (): Entered[] =>
  (localStorage.getItem(KEY) ?? "").split(",").filter(isEntered);

/** Remembers the modes whose hint was shown. */
export const saveHinted = (modes: readonly Entered[]): void =>
  localStorage.setItem(KEY, modes.join(","));
