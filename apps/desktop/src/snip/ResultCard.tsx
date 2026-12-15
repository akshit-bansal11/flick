import { type Dispatch, useEffect, useLayoutEffect, useRef, useState } from "react";
import * as launcher from "../ipc";
import { Keycaps } from "../Keycaps";
import { errorCopy, type FixKind, toastText } from "./copy";
import { cardPosition, centred, morphFrom } from "./geometry";
import { type Event, type State, TOAST_MS } from "./reducer";

const warn = (e: unknown) => console.error(e);

/** What the error card's button does. "provider" opens Settings > Providers; the rest snip again. */
function fix(kind: FixKind, dispatch: Dispatch<Event>) {
  if (kind === "provider") {
    launcher.openSettings("providers").then(() => dispatch({ type: "close" }), warn);
  } else {
    dispatch({ type: "again" });
  }
}

/** The card the selection grows into: a toast for a finished snip, a dialog for an error. */
export function ResultCard({ state, dispatch }: { state: State; dispatch: Dispatch<Event> }) {
  const { phase, result, error, rect, screen } = state;
  const ref = useRef<HTMLElement>(null);
  const [held, setHeld] = useState(false);
  const toast = phase === "result" && result !== null;
  const button = error ? errorCopy(error).fix : undefined;
  const primary = useRef<(() => void) | null>(null);
  primary.current = button ? () => fix(button.kind, dispatch) : null;

  // A toast closes itself unless the pointer or focus is on it.
  useEffect(() => {
    if (!toast || held) return;
    const timer = setTimeout(() => dispatch({ type: "close" }), TOAST_MS);
    return () => clearTimeout(timer);
  }, [toast, held, dispatch]);

  // Below the selection if it fits, else above; keeps the morph's start in step with the size.
  useLayoutEffect(() => {
    const el = ref.current;
    if (!el) return;
    const place = () => {
      const sel = rect ?? centred(screen);
      const size = { w: el.offsetWidth, h: el.offsetHeight };
      const at = cardPosition(sel, size, screen);
      const from = morphFrom(sel, { ...at, ...size });
      el.style.left = `${at.x}px`;
      el.style.top = `${at.y}px`;
      el.style.setProperty("--snip-dx", `${from.dx}px`);
      el.style.setProperty("--snip-dy", `${from.dy}px`);
      el.style.setProperty("--snip-sx", `${from.sx}`);
      el.style.setProperty("--snip-sy", `${from.sy}`);
    };
    place();
    const watch = new ResizeObserver(place);
    watch.observe(el);
    return () => watch.disconnect();
  }, [rect, screen]);

  // Enter runs the error card's button; a focused button keeps its own Enter.
  useEffect(() => {
    const onKey = (e: KeyboardEvent) => {
      if (e.key !== "Enter" || e.target instanceof HTMLButtonElement || !primary.current) return;
      e.preventDefault();
      primary.current();
    };
    window.addEventListener("keydown", onKey);
    return () => window.removeEventListener("keydown", onKey);
  }, []);

  // A toast must not take focus; a dialog does, so Enter and Tab work at once.
  useEffect(() => {
    if (!toast) ref.current?.focus({ preventScroll: true });
  }, [toast]);

  const shared = {
    ref,
    role: "dialog",
    "aria-modal": false,
    "aria-labelledby": "card-title",
    tabIndex: -1,
    onPointerEnter: () => setHeld(true),
    onPointerLeave: () => setHeld(false),
    onFocus: () => setHeld(true),
    onBlur: () => setHeld(false),
  } as const;

  if (toast) {
    return (
      <section {...shared} className="snip-card snip-card--toast">
        <p id="card-title" role="status" className="snip-toast">
          {result.kind === "colour" && (
            <span className="snip-swatch" aria-hidden="true" style={{ background: result.hex }} />
          )}
          {toastText(result)}
        </p>
      </section>
    );
  }

  return (
    <section {...shared} className="snip-card">
      <header className="snip-card-head">
        <h2 id="card-title">Snip did not finish</h2>
        <button
          type="button"
          className="snip-btn snip-btn--ghost"
          aria-keyshortcuts="Escape"
          onClick={() => dispatch({ type: "close" })}
        >
          Close <Keycaps caps={["esc"]} decorative />
        </button>
      </header>
      <div className="snip-card-body" aria-live="polite">
        {error && <p className="snip-card-text">{errorCopy(error).text}</p>}
      </div>
      {button && (
        <footer className="snip-card-foot">
          <div className="snip-card-actions">
            <button
              type="button"
              className="snip-btn snip-btn--primary"
              aria-keyshortcuts="Enter"
              onClick={() => fix(button.kind, dispatch)}
            >
              {button.label}
              <Keycaps caps={["enter"]} decorative />
            </button>
          </div>
        </footer>
      )}
    </section>
  );
}
