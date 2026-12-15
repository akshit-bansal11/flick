import type { Point, Rect } from "./geometry";

/** The Snip function the overlay runs (Rust `SnipFn`). */
export type SnipKind = "text" | "shot" | "colour" | "record";

/** Which part of the screen a snip takes. */
export type Area = "rectangle" | "window" | "screen";

/** The text Copy colour writes. */
export type ColourFormat = "hex" | "rgb" | "oklch";

export const KIND_LABEL: Record<SnipKind, string> = {
  text: "Copy text",
  shot: "Screenshot",
  colour: "Copy colour",
  record: "Record",
};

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
  textOnly: boolean;
}

export type SnipResult =
  | { kind: "text"; lines: number }
  | { kind: "shot"; path: string }
  | { kind: "colour"; hex: string; text: string }
  | { kind: "record" };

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
}
