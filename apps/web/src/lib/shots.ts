/** Screenshots, single source. CI writes the files into public/shots. */
export const SHOT_CAPTION =
  "Flick's interface, rendered in CI from the app's code with sample data.";

export const SHOTS = {
  "launcher-dark": "The Flick bar in the dark theme, showing app results and a detail pane.",
  "launcher-light": "The Flick bar in the light theme, showing app results and a detail pane.",
  "snip-select": "The Snip overlay with a rectangle selected on a dimmed screen.",
  "snip-translate": "The Snip result card showing a translation of the selected text.",
  "ask-snip": "The Flick bar in Ask with a snip attached and its text previewed before sending.",
  "settings-snip": "The Snip page in Flick Settings, with hotkeys and the translation language.",
} as const;

export type ShotName = keyof typeof SHOTS;
