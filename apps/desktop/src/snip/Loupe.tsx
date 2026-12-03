import { useEffect, useRef, useState } from "react";
import { loupePosition, type Point, type Size } from "./geometry";
import * as ipc from "./snipIpc";

/** Cells in the 9 by 9 grid; the middle one is the pixel under the point. */
const MIDDLE = 40;
const cellIds = Array.from({ length: 81 }, (_, i) => i);

const warn = (e: unknown) => console.error(e);

/** A 9 by 9 magnified grid beside the point, read from the frozen capture once per frame. */
export function Loupe({ point, screen }: { point: Point; screen: Size }) {
  const [cells, setCells] = useState<string[]>([]);
  const sent = useRef(0);
  const shown = useRef(0);

  useEffect(() => {
    // A new point cancels a frame still pending, so a fast pointer costs one call per frame.
    const frame = requestAnimationFrame(() => {
      const id = ++sent.current;
      ipc
        .loupe(point)
        .then((c) => {
          if (id <= shown.current) return;
          shown.current = id;
          setCells(c);
        })
        .catch(warn);
    });
    return () => cancelAnimationFrame(frame);
  }, [point]);

  const at = loupePosition(point, screen);
  return (
    <div className="snip-loupe" aria-hidden="true" style={{ left: at.x, top: at.y }}>
      <div className="snip-loupe-grid">
        {cellIds.map((i) => (
          <span
            key={i}
            className={i === MIDDLE ? "snip-loupe-cell snip-loupe-cell--mid" : "snip-loupe-cell"}
            style={{ background: cells[i] || undefined }}
          />
        ))}
      </div>
      <span className="snip-loupe-hex">{cells[MIDDLE] ?? ""}</span>
    </div>
  );
}
