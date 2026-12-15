// The Snip page's sections: one per function, in order, with the option keys each owns.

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
  {
    id: "record",
    title: "Record",
    description:
      "Records an area, a window or the screen to the capture folder. The same hotkey or Esc stops it.",
    keys: ["record_enabled", "record_hotkey", "record_area", "record_sound", "record_format"],
  },
  {
    id: "ai_text",
    title: "Text to AI",
    description:
      "Reads the text in an area, then sends it with your prompt to your model. Off until you turn it on.",
    keys: ["ai_text_enabled", "ai_text_hotkey", "ai_text_prompt"],
  },
  {
    id: "ai_shot",
    title: "Screenshot to AI",
    description:
      "Sends the image of an area, as captured, with your prompt to your model. Off until you turn it on.",
    keys: ["ai_shot_enabled", "ai_shot_hotkey", "ai_shot_prompt", "ai_shot_area"],
  },
  {
    id: "ai_video",
    title: "Recording to AI",
    description:
      "Records like Record, then sends the whole recording to your model when you stop. The whole recording goes to the provider: video cannot be checked for secrets. Off until you turn it on.",
    keys: ["ai_video_enabled", "ai_video_hotkey", "ai_video_prompt", "ai_video_area"],
  },
];
