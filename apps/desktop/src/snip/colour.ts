import type { ColourFormat } from "./types";

export type Rgb = readonly [number, number, number];

const linear = (c: number) => {
  const v = c / 255;
  return v <= 0.04045 ? v / 12.92 : ((v + 0.055) / 1.055) ** 2.4;
};
const round = (v: number, digits: number) => Number(v.toFixed(digits));

/** `rgb(r, g, b)`. */
export const rgbText = ([r, g, b]: Rgb) => `rgb(${r}, ${g}, ${b})`;

/** An sRGB colour as a CSS `oklch(L C H)` string (Ottosson's OKLab, H in degrees). */
export function oklchText([r, g, b]: Rgb): string {
  const [lr = 0, lg = 0, lb = 0] = [r, g, b].map(linear);
  const l = Math.cbrt(0.4122214708 * lr + 0.5363325363 * lg + 0.0514459929 * lb);
  const m = Math.cbrt(0.2119034982 * lr + 0.6806995451 * lg + 0.1073969566 * lb);
  const s = Math.cbrt(0.0883024619 * lr + 0.2817188376 * lg + 0.6299787005 * lb);
  const lightness = 0.2104542553 * l + 0.793617785 * m - 0.0040720468 * s;
  const a = 1.9779984951 * l - 2.428592205 * m + 0.4505937099 * s;
  const bAxis = 0.0259040371 * l + 0.7827717662 * m - 0.808675766 * s;
  const chroma = Math.hypot(a, bAxis);
  const hue = chroma < 0.0004 ? 0 : ((Math.atan2(bAxis, a) * 180) / Math.PI + 360) % 360;
  return `oklch(${round(lightness, 3)} ${round(chroma, 3)} ${round(hue, 1)})`;
}

/** The colour as Copy colour writes it in `format`: `#RRGGBB`, `rgb(r, g, b)` or `oklch(L C H)`. */
export function colourText(format: ColourFormat, hex: string, rgb: Rgb): string {
  if (format === "rgb") return rgbText(rgb);
  if (format === "oklch") return oklchText(rgb);
  return hex;
}
