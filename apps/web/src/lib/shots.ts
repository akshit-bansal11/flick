/** Screenshots, single source. CI writes the files into public/shots (apps/desktop/e2e/shots.e2e.ts). */
export const SHOT_CAPTION =
  "Renders of Flick's interface made in CI from the app's code, with sample data.";

export const SHOTS = {
  "launcher-dark": "The Flick bar in the dark theme, showing app results and a detail pane.",
  "launcher-light": "The Flick bar in the light theme, showing app results and a detail pane.",
  "ask-snip": "The Flick bar in Ask with text from Explain this, previewed before sending.",
  "settings-snip": "The Snip page in Flick Settings, with the capture folder and each function.",
} as const;

export type ShotName = keyof typeof SHOTS;
