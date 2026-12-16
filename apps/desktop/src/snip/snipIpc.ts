// The snip window's Tauri calls; allowed by capabilities/snip.json. Arguments are camelCase and
// flat, as src/ipc.ts documents. Rectangles are CSS px from the overlay's top-left.
import { invoke } from "@tauri-apps/api/core";
import { listen, type UnlistenFn } from "@tauri-apps/api/event";
import type { Appearance } from "../theme";
import { colourText, type Rgb } from "./colour";
import type { Point } from "./geometry";
import type {
  AiResult,
  Job,
  SnipError,
  SnipResult,
  SnipSession,
  VideoProgress,
  VideoResult,
} from "./types";

export const session = () => invoke<SnipSession>("snip_session");

/** The saved theme, the same command Settings uses. */
export const appearance = () => invoke<Appearance>("get_appearance");

export const onStart = (cb: (s: SnipSession) => void): Promise<UnlistenFn> =>
  listen<SnipSession>("snip://start", (e) => cb(e.payload));

export const onError = (cb: (e: SnipError) => void): Promise<UnlistenFn> =>
  listen<SnipError>("snip://error", (e) => cb(e.payload));

export const onAiProgress = (cb: (p: VideoProgress) => void): Promise<UnlistenFn> =>
  listen<VideoProgress>("snip://ai-progress", (e) => cb(e.payload));

export const onAiResult = (cb: (r: VideoResult) => void): Promise<UnlistenFn> =>
  listen<VideoResult>("snip://ai-result", (e) => cb(e.payload));

export const close = () => invoke<void>("snip_close");

export const copyText = (text: string) => invoke<void>("snip_copy_text", { text });

/** The 81 hex colours around a point, row by row; "" outside the image. */
export const loupe = ({ x, y }: Point) => invoke<string[]>("snip_loupe", { x, y });

/** Narrows whatever a rejected command threw to `{ code, message }`. */
export function asError(e: unknown): SnipError {
  if (typeof e === "object" && e !== null && "code" in e && "message" in e) {
    return { code: String(e.code), message: String(e.message) };
  }
  return { code: "unknown", message: typeof e === "string" ? e : "" };
}

const need = <T>(v: T | null): T => {
  if (v === null) {
    throw Object.assign(new Error("Select an area first."), { code: "no_selection" });
  }
  return v;
};

/** Runs one job against the shell and returns what the toast shows. */
export async function run(job: Job): Promise<SnipResult> {
  switch (job.kind) {
    case "text": {
      const { lines } = await invoke<{ lines: number }>("snip_text", { rect: need(job.rect) });
      return { kind: "text", lines };
    }
    case "shot": {
      const { path } = await invoke<{ path: string }>("snip_shot", { target: need(job.target) });
      return { kind: "shot", path };
    }
    case "colour": {
      const { x, y } = need(job.point);
      const { hex, rgb } = await invoke<{ hex: string; rgb: Rgb }>("snip_colour", { x, y });
      const text = colourText(job.colourFormat, hex, rgb);
      await copyText(text);
      return { kind: "colour", hex, text };
    }
    case "record":
    case "ai_video": {
      // Resolves once recording runs; the shell has hidden the overlay by then. Recording to AI
      // sends the file when it stops (snip://ai-progress, snip://ai-result).
      await invoke<void>("snip_record_start", { target: need(job.target) });
      return { kind: "record" };
    }
    case "ai_text": {
      const ai = await invoke<AiResult>("snip_ai_text", { rect: need(job.rect) });
      return { kind: "ai", ai };
    }
    case "ai_shot": {
      const target = need(job.target);
      const ai = await invoke<AiResult>("snip_ai_shot", { target, force: job.force });
      return { kind: "ai", ai };
    }
  }
}
