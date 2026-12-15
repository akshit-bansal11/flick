// The Snip page's sections: one per function, in order, with the option keys each owns. Later
// functions (record, ai_text, ai_shot, ai_video) add one entry each.

export interface SnipGroup {
  /** The function's id, also the prefix of its keys. */
  id: string;
  title: string;
  description: string;
  /** Its option keys: the switch, the hotkey, then its other fields in display order. */
  keys: readonly string[];
}

export const SNIP_GROUPS: readonly SnipGroup[] = [
  {
    id: "text",
    title: "Copy text",
    description: "Reads the text in an area or a window and copies it. Works offline.",
    keys: ["text_enabled", "text_hotkey"],
  },
  {
    id: "shot",
    title: "Screenshot",
    description: "Copies an area, a window or the screen and saves it to the capture folder.",
    keys: ["shot_enabled", "shot_hotkey", "shot_area", "shot_format", "shot_quality"],
  },
  {
    id: "colour",
    title: "Copy colour",
    description: "Copies the colour of the pixel you click.",
    keys: ["colour_enabled", "colour_hotkey", "colour_format"],
  },
];
