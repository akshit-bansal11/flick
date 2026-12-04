import { type Dispatch, useEffect, useLayoutEffect, useRef, useState } from "react";
import * as launcher from "../ipc";
import { Keycaps } from "../Keycaps";
import { ColourRows, CopyFace, Disclosure, Skeleton, Translated } from "./CardBody";
import { oklchText, rgbText } from "./colour";
import { errorCopy, type FixKind } from "./copy";
import { cardPosition, centred, morphFrom } from "./geometry";
import { COPIED_MS, type Event, type State, TOAST_MS } from "./reducer";
import * as ipc from "./snipIpc";
import type { SnipResult } from "./types";

interface Action {
  label: string;
  run: () => void;
}

const warn = (e: unknown) => console.error(e);

/** The card's actions; the first is Enter's. `say` puts an outcome in the live region. */
type Say = (p: Promise<string>, copied?: string) => void;

function actionsFor(state: State, dispatch: Dispatch<Event>, say: Say) {
  const { result, error, rect } = state;
  const copy = (label: string, text: string): Action => ({
    label,
    run: () =>
      say(
        ipc.copyText(text).then(() => "Copied."),
        label,
      ),
  });
  const fix = (kind: FixKind) => {
    if (kind === "provider") {
      launcher.openSettings("providers").then(() => dispatch({ type: "close" }), warn);
    } else if (kind === "again") {
      dispatch({ type: "again" });
    } else {
      dispatch({ type: "retry", force: kind === "force" });
    }
  };

  if (error) {
    const f = errorCopy(error).fix;
    return f ? [{ label: f.label, run: () => fix(f.kind) }] : [];
  }
  if (result?.kind === "colour") {
    const { hex, rgb } = result;
    return [
      copy("Copy hex", hex),
      copy("Copy rgb", rgbText(rgb)),
      copy("Copy oklch", oklchText(rgb)),
    ];
  }
  if (result?.kind !== "translate" || !rect) return [];
  return [
    copy("Copy natural", result.conversational),
    copy("Copy literal", result.strict),
    {
      label: "Copy image",
      run: () =>
        say(
          ipc.copyImage(rect).then(() => "Image copied."),
          "Copy image",
        ),
    },
    { label: "Save PNG", run: () => say(ipc.savePng(rect).then((p) => `Saved to ${p}`)) },
    { label: "Ask about this", run: () => dispatch({ type: "ask" }) },
  ];
}

function toastText(result: SnipResult | null) {
  if (result?.kind !== "copy") return "Image copied.";
  return `Copied ${result.lines} ${result.lines === 1 ? "line" : "lines"}.`;
}

function titleOf({ phase, result, error }: State) {
  if (error) return "Snip did not finish";
  if (phase === "working") return "Translate";
  return result?.kind === "colour" ? `Picked ${result.hex}` : "Translation";
}

/** The card the selection frame grows into: a toast for Copy text and Copy image, else a dialog. */
export function ResultCard({ state, dispatch }: { state: State; dispatch: Dispatch<Event> }) {
  const { phase, result, error, rect, screen } = state;
  const ref = useRef<HTMLElement>(null);
  const [held, setHeld] = useState(false);
  const [note, setNote] = useState("");
  const [copied, setCopied] = useState<string | null>(null);
  const toast = phase === "result" && (result?.kind === "copy" || result?.kind === "image");
  const say: Say = (p, label) =>
    p.then(
      (n) => {
        setNote(n);
        if (label) setCopied(label);
      },
      (e) => setNote(ipc.asError(e).message),
    );
  const actions = actionsFor(state, dispatch, say);
  const primary = useRef(actions[0]);
  primary.current = actions[0];

  // A toast closes itself unless the pointer or focus is on it.
  useEffect(() => {
    if (!toast || held) return;
    const timer = setTimeout(() => dispatch({ type: "close" }), TOAST_MS);
    return () => clearTimeout(timer);
  }, [toast, held, dispatch]);

  // The "Copied" face reverts on its own.
  useEffect(() => {
    if (!copied) return;
    const timer = setTimeout(() => setCopied(null), COPIED_MS);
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

  // Enter runs the first action; a focused button keeps its own Enter.
  useEffect(() => {
    const onKey = (e: KeyboardEvent) => {
      if (e.key !== "Enter" || e.target instanceof HTMLButtonElement || !primary.current) return;
      e.preventDefault();
      primary.current.run();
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
        <p id="card-title" role="status">
          {toastText(result)}
        </p>
      </section>
    );
  }

  const t = result?.kind === "translate" ? result : null;
  // A translation puts its two copies inside the sections; the footer keeps the rest.
  const footer = t ? actions.slice(2) : actions;
  const copyOf = (i: number) => ({
    name: actions[i].label,
    run: actions[i].run,
    copied: copied === actions[i].label,
  });

  return (
    <section {...shared} className="snip-card">
      <header className="snip-card-head">
        <div className="snip-card-title">
          <h2 id="card-title">{titleOf(state)}</h2>
          {t?.target && <span className="snip-pill">Into {t.target}</span>}
        </div>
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
        {phase === "working" && <Skeleton label="Translating…" />}
        {error && <p className="snip-card-text">{errorCopy(error).text}</p>}
        {t && <Translated t={t} natural={copyOf(0)} literal={copyOf(1)} />}
        {result?.kind === "colour" && <ColourRows hex={result.hex} rgb={result.rgb} />}
        {note && <p className="snip-card-note">{note}</p>}
      </div>
      {(t || footer.length > 0) && (
        <footer className="snip-card-foot">
          {t && <Disclosure t={t} />}
          <div className="snip-card-actions">
            {footer.map((a, i) => (
              <button
                key={a.label}
                type="button"
                className={!t && i === 0 ? "snip-btn snip-btn--primary" : "snip-btn"}
                aria-keyshortcuts={!t && i === 0 ? "Enter" : undefined}
                aria-label={a.label}
                onClick={a.run}
              >
                <CopyFace copied={copied === a.label}>
                  {a.label}
                  {!t && i === 0 && <Keycaps caps={["enter"]} decorative />}
                </CopyFace>
              </button>
            ))}
          </div>
        </footer>
      )}
    </section>
  );
}
