import type { Rect, Size } from "./geometry";

const HANDLES = ["nw", "n", "ne", "e", "se", "s", "sw", "w"] as const;
/** Room a size label needs above the frame; closer to the top edge it moves inside. */
const LABEL_ROOM = 24;

const box = (x: number, y: number, w: number, h: number) => ({
  left: x,
  top: y,
  width: w,
  height: h,
});

/** The screen tinted around the selection: four rects, so the selection itself stays clear. */
export function Scrim({ rect, screen }: { rect: Rect | null; screen: Size }) {
  const { x, y, w, h } = rect ?? { x: 0, y: 0, w: 0, h: 0 };
  return (
    <div className="snip-scrim" aria-hidden="true">
      <div style={box(0, 0, screen.w, y)} />
      <div style={box(0, y, x, h)} />
      <div style={box(x + w, y, screen.w - x - w, h)} />
      <div style={box(0, y + h, screen.w, screen.h - y - h)} />
    </div>
  );
}

/** The selection: an accent outline, eight handles for the eye, and its size. */
export function Frame({ rect }: { rect: Rect }) {
  const [w, h] = [Math.round(rect.w), Math.round(rect.h)];
  const at = `${Math.round(rect.x)}, ${Math.round(rect.y)}`;
  const label = rect.y < LABEL_ROOM ? "snip-size snip-size--in" : "snip-size";
  return (
    <div
      className="snip-frame"
      role="img"
      aria-label={`Selection ${w} by ${h} pixels at ${at}`}
      style={box(rect.x, rect.y, rect.w, rect.h)}
    >
      {HANDLES.map((side) => (
        <span key={side} className={`snip-handle snip-handle--${side}`} aria-hidden="true" />
      ))}
      <span className={label} aria-hidden="true">
        {w} × {h}
      </span>
    </div>
  );
}
