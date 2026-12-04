import type { Rgb } from "./colour";
import type { Point, Rect } from "./geometry";

export type SnipMode = "copy" | "translate" | "ask" | "colour" | "image";

/** Tab order. */
export const MODES: readonly SnipMode[] = ["copy", "translate", "ask", "colour", "image"];

export const MODE_LABEL: Record<SnipMode, string> = {
  copy: "Copy text",
  translate: "Translate",
  ask: "Ask about this",
  colour: "Pick colour",
  image: "Copy image",
};

/** `snip://start` and `snip_session()`. The theme comes from `get_appearance`. */
export interface SnipSession {
  mode: SnipMode;
  width: number;
  height: number;
  scale: number;
}

/** What every command rejects with; `message` is the copy to show. */
export interface SnipError {
  code: string;
  message: string;
}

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
  | { kind: "copy"; lines: number }
  | { kind: "image" }
  | { kind: "asked" }
  | ({ kind: "translate" } & Translation)
  | { kind: "colour"; hex: string; rgb: Rgb };

/** One piece of work for the shell; the reducer makes it, the app runs it. */
export interface Job {
  id: number;
  mode: SnipMode;
  rect: Rect | null;
  point: Point | null;
  force: boolean;
}
