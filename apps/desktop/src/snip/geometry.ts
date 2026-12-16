// Pure selection geometry in CSS px, relative to the overlay's top-left.

export interface Point {
  x: number;
  y: number;
}
export interface Size {
  w: number;
  h: number;
}
export interface Rect extends Point, Size {}

/** Selections smaller than this in either direction are ignored. */
export const MIN_SIDE = 4;
/** Arrow step, and the fine step with Ctrl. */
export const STEP = 8;
export const STEP_FINE = 1;
/** Gap between the selection and its card. */
export const CARD_GAP = 8;

const clamp = (v: number, lo: number, hi: number) => Math.min(Math.max(v, lo), hi);

export const isUsable = (r: Rect) => r.w >= MIN_SIDE && r.h >= MIN_SIDE;

export const clampPoint = (p: Point, screen: Size): Point => ({
  x: clamp(p.x, 0, screen.w - 1),
  y: clamp(p.y, 0, screen.h - 1),
});

/** The rectangle between a drag's anchor and its current point, both kept on the screen. */
export function rectBetween(a: Point, b: Point, screen: Size): Rect {
  const p = clampPoint(a, screen);
  const q = clampPoint(b, screen);
  return {
    x: Math.min(p.x, q.x),
    y: Math.min(p.y, q.y),
    w: Math.abs(p.x - q.x),
    h: Math.abs(p.y - q.y),
  };
}

/** A rectangle of `share` of each side, centred: what Enter snips with no drag. */
export function centred(screen: Size, share = 0.5): Rect {
  const w = Math.round(screen.w * share);
  const h = Math.round(screen.h * share);
  return { x: Math.round((screen.w - w) / 2), y: Math.round((screen.h - h) / 2), w, h };
}

/** Moves the rectangle by (dx, dy), keeping it whole on the screen. */
export const moved = (r: Rect, dx: number, dy: number, screen: Size): Rect => ({
  ...r,
  x: clamp(r.x + dx, 0, screen.w - r.w),
  y: clamp(r.y + dy, 0, screen.h - r.h),
});

/** Grows or shrinks the right and bottom edges, between MIN_SIDE and the screen edge. */
export const resized = (r: Rect, dw: number, dh: number, screen: Size): Rect => ({
  ...r,
  w: clamp(r.w + dw, MIN_SIDE, screen.w - r.x),
  h: clamp(r.h + dh, MIN_SIDE, screen.h - r.y),
});

/**
 * Where a card of `card` size goes: below the selection when it fits, else above, left edge
 * aligned and clamped to the screen. The same rule as `result_position` in crates/snip
 * (geometry.rs); no command exposes it, so it is repeated here.
 */
export function cardPosition(sel: Rect, card: Size, screen: Size): Point {
  const x = Math.max(Math.min(sel.x, screen.w - card.w), 0);
  const below = sel.y + sel.h + CARD_GAP;
  const y = below + card.h <= screen.h ? below : Math.max(sel.y - card.h - CARD_GAP, 0);
  return { x, y };
}

/** The FLIP start of the card: translate and scale (from its top-left) that put it on the selection. */
export const morphFrom = (sel: Rect, card: Rect) => ({
  dx: sel.x - card.x,
  dy: sel.y - card.y,
  sx: sel.w / card.w,
  sy: sel.h / card.h,
});

/** The loupe's box (9 cells, padding, hex line) and its gap from the pointer; mirrors snip.css. */
export const LOUPE_BOX: Size = { w: 160, h: 184 };
const LOUPE_GAP = 24;

const beside = (v: number, size: number, max: number) =>
  Math.max(v + LOUPE_GAP + size > max ? v - LOUPE_GAP - size : v + LOUPE_GAP, 0);

/** Beside the pointer, flipped to the other side near the right and bottom edges. */
export const loupePosition = (p: Point, screen: Size): Point => ({
  x: beside(p.x, LOUPE_BOX.w, screen.w),
  y: beside(p.y, LOUPE_BOX.h, screen.h),
});

const contains = (r: Rect, p: Point) =>
  p.x >= r.x && p.x < r.x + r.w && p.y >= r.y && p.y < r.y + r.h;

/** Index of the first (frontmost) rectangle containing `p`, or null. */
export function windowAt(windows: readonly Rect[], p: Point): number | null {
  const i = windows.findIndex((r) => contains(r, p));
  return i < 0 ? null : i;
}
