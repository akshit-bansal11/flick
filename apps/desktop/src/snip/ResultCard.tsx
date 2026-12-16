import { type Dispatch, useEffect, useLayoutEffect, useRef, useState } from "react";
import * as launcher from "../ipc";
import { Keycaps } from "../Keycaps";
import { AiBody, Disclosure } from "./CardBody";
import { errorCopy, type FixKind, toastText } from "./copy";
import { cardPosition, centred, morphFrom } from "./geometry";
import { type Event, type State, TOAST_MS } from "./reducer";
import { copyText } from "./snipIpc";
import { isAi, KIND_LABEL } from "./types";

const warn = (e: unknown) => console.error(e);
/** How long a Copy button shows "Copied". */
const COPIED_MS = 1200;

/** What the error card's button does: open a Settings page, send again, or snip again. */
function fix(kind: FixKind, dispatch: Dispatch<Event>) {
  if (kind === "provider" || kind === "models") {
    const page = kind === "models" ? "models" : "providers";
    launcher.openSettings(page).then(() => dispatch({ type: "close" }), warn);
  } else if (kind === "force" || kind === "retry") {
    dispatch({ type: "rerun", force: kind === "force" });
  } else {
    dispatch({ type: "again" });
  }
}

interface CloseProps {
  dispatch: Dispatch<Event>;
  label?: string;
}

function CloseButton({ dispatch, label = "Close" }: CloseProps) {
  return (
    <button
      type="button"
      className="snip-btn snip-btn--ghost"
      aria-keyshortcuts="Escape"
      onClick={() => dispatch({ type: "close" })}
    >
      {label} <Keycaps caps={["esc"]} decorative />
    </button>
  );
}

/** The card the selection grows into: a toast for a finished snip, the original next to the
 * answer for an AI function, a dialog for an error. */
export function ResultCard({ state, dispatch }: { state: State; dispatch: Dispatch<Event> }) {
  const { phase, kind, result, error, rect, screen, video, stage } = state;
  const ref = useRef<HTMLElement>(null);
  const [held, setHeld] = useState(false);
  const [copied, setCopied] = useState(false);
  const ai = result?.kind === "ai" ? result.ai : null;
  const working = phase === "working" && (isAi(kind) || video !== null);
  const aiCard = working || ai !== null;
  const toast = phase === "result" && result !== null && ai === null;
  const fixed = error ? errorCopy(error).fix : undefined;
  // A recording's card has no job to run again; only its Settings buttons stay.
  const opensSettings = fixed?.kind === "provider" || fixed?.kind === "models";
  const button = video && !opensSettings ? undefined : fixed;
  const copyResult = () => {
    if (ai) copyText(ai.result).then(() => setCopied(true), warn);
  };
  const primary = useRef<(() => void) | null>(null);
  primary.current = button ? () => fix(button.kind, dispatch) : ai ? copyResult : null;

  // A toast closes itself unless the pointer or focus is on it.
  useEffect(() => {
    if (!toast || held) return;
    const timer = setTimeout(() => dispatch({ type: "close" }), TOAST_MS);
    return () => clearTimeout(timer);
  }, [toast, held, dispatch]);

  useEffect(() => {
    if (!copied) return;
    const timer = setTimeout(() => setCopied(false), COPIED_MS);
    return () => clearTimeout(timer);
  }, [copied]);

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

  // Enter runs the card's main button; a focused button keeps its own Enter.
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

  if (aiCard) {
    const copy = { name: "Copy result", run: copyResult, copied };
    return (
      <section {...shared} className="snip-card snip-card--ai" aria-busy={ai === null}>
        <header className="snip-card-head">
          <h2 id="card-title">{KIND_LABEL[kind]}</h2>
          <CloseButton dispatch={dispatch} label={video && working ? "Cancel" : "Close"} />
        </header>
        <div className="snip-card-body" aria-live="polite">
          <AiBody kind={kind} ai={ai} copy={copy} video={video} stage={stage} />
        </div>
        {ai && (
          <footer className="snip-card-foot">
            <Disclosure t={ai} />
          </footer>
        )}
      </section>
    );
  }

  return (
    <section {...shared} className="snip-card">
      <header className="snip-card-head">
        <h2 id="card-title">Snip did not finish</h2>
        <CloseButton dispatch={dispatch} />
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
