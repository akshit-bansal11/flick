import type { Point, Rect } from "./geometry";

/** The Snip function the overlay runs (Rust `SnipFn`). */
export type SnipKind = "text" | "shot" | "colour" | "record" | "ai_text" | "ai_shot" | "ai_video";

/** The functions that show their answer card while they work (Recording to AI records first). */
export const isAi = (k: SnipKind) => k === "ai_text" || k === "ai_shot";

/** Which part of the screen a snip takes. */
export type Area = "rectangle" | "window" | "screen";

/** The text Copy colour writes. */
export type ColourFormat = "hex" | "rgb" | "oklch";

export const KIND_LABEL: Record<SnipKind, string> = {
  text: "Copy text",
  shot: "Screenshot",
  colour: "Copy colour",
  record: "Record",
  ai_text: "Text to AI",
  ai_shot: "Screenshot to AI",
  ai_video: "Recording to AI",
};

/** A finished recording sent by Recording to AI. */
export interface VideoFile {
  name: string;
  path: string;
  bytes: number;
  durationMs: number;
}

/** `snip://ai-progress`: the recording is being read, then sent. */
export interface VideoProgress {
  stage: "reading" | "sending";
  file: VideoFile;
}

/** `snip://ai-result`: the answer or the error for a recording; one of the two is null. */
export interface VideoResult {
  file: VideoFile;
  result: AiResult | null;
  error: SnipError | null;
}

/** `snip://start` and `snip_session()`. The theme comes from `get_appearance`. */
export interface SnipSession {
  kind: SnipKind;
  area: Area;
  width: number;
  height: number;
  scale: number;
  colourFormat: ColourFormat;
  /** Capturable windows, front first, clipped to the monitor; empty for colour. */
  windows: Rect[];
}

/** What every command rejects with; `message` is the copy to show. */
export interface SnipError {
  code: string;
  message: string;
}

/** A translation, shown by Translate (`?=`) with the cards in CardBody.tsx. */
export interface Translation {
  /** The text read from the image, else the language model's transcription. */
  source: string;
  sourceLanguage: string;
  target: string;
  strict: string;
  conversational: string;
  provider: string;
  model: string;
}

export type SnipResult =
  | { kind: "text"; lines: number }
  | { kind: "shot"; path: string }
  | { kind: "colour"; hex: string; text: string }
  | { kind: "record" }
  | { kind: "ai"; ai: AiResult };

/** What `snip_ai_text` and `snip_ai_shot` return: the original next to the model's answer. */
export interface AiResult {
  /** The text read from the area (Text to AI); empty otherwise. */
  original: string;
  /** A PNG data URL of the area, at most 480 px long (Screenshot to AI); empty otherwise. */
  thumbnail: string;
  /** The answer: untrusted text, shown and copied, never acted on. */
  result: string;
  provider: string;
  /** Empty after a fallback. */
  model: string;
  /** True for the cheapest capable model, false for the user's pick. */
  auto: boolean;
}

/** What `snip_shot` and `snip_record_start` take: a selection, an index into `windows`, or the
 * whole screen. */
export type Target = { rect: Rect } | { window: number } | "screen";

/** One piece of work for the shell; the reducer makes it, the app runs it. */
export interface Job {
  id: number;
  kind: SnipKind;
  /** Text, screenshot and record: what to take. */
  target: Target | null;
  /** The area on screen (a selection, a window's frame or the screen); text reads it. */
  rect: Rect | null;
  /** Colour: the pixel. */
  point: Point | null;
  colourFormat: ColourFormat;
  /** AI: send after a protected or unchecked warning. */
  force: boolean;
}
