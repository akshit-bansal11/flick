// The snip window's Tauri calls; allowed by capabilities/snip.json. Arguments are camelCase and
// flat, as src/ipc.ts documents. Rectangles are CSS px from the overlay's top-left.
import { invoke } from "@tauri-apps/api/core";
import { listen, type UnlistenFn } from "@tauri-apps/api/event";
import type { Appearance } from "../theme";
import type { Rgb } from "./colour";
import type { Point, Rect } from "./geometry";
import type { Job, SnipError, SnipResult, SnipSession, Translation } from "./types";

export const session = () => invoke<SnipSession>("snip_session");

/** The saved theme, the same command Settings uses. */
export const appearance = () => invoke<Appearance>("get_appearance");

export const onStart = (cb: (s: SnipSession) => void): Promise<UnlistenFn> =>
  listen<SnipSession>("snip://start", (e) => cb(e.payload));

export const onError = (cb: (e: SnipError) => void): Promise<UnlistenFn> =>
  listen<SnipError>("snip://error", (e) => cb(e.payload));

export const close = () => invoke<void>("snip_close");

export const copyText = (text: string) => invoke<void>("snip_copy_text", { text });

export const copyImage = (rect: Rect) => invoke<void>("snip_copy_image", { rect });

export const savePng = (rect: Rect) => invoke<string>("snip_save_png", { rect });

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

/** Runs one job against the shell and returns what the card shows. */
export async function run(job: Job): Promise<SnipResult> {
  switch (job.mode) {
    case "copy": {
      const { lines } = await invoke<{ lines: number }>("snip_ocr", { rect: need(job.rect) });
      return { kind: "copy", lines };
    }
    case "translate": {
      const t = await invoke<Translation>("snip_translate", {
        rect: need(job.rect),
        force: job.force,
      });
      return { kind: "translate", ...t };
    }
    case "ask":
      await invoke<void>("snip_ask", { rect: need(job.rect) });
      return { kind: "asked" };
    case "image":
      await copyImage(need(job.rect));
      return { kind: "image" };
    case "colour": {
      const { x, y } = need(job.point);
      const c = await invoke<{ hex: string; rgb: Rgb }>("snip_colour", { x, y });
      await copyText(c.hex);
      return { kind: "colour", ...c };
    }
  }
}
