import { useEffect, useReducer, useRef } from "react";
import { applyTheme } from "../theme";
import { Loupe } from "./Loupe";
import { ResultCard } from "./ResultCard";
import { initialState, reduce, showsCard } from "./reducer";
import { Frame, Scrim } from "./Selection";
import * as ipc from "./snipIpc";
import { MODE_LABEL, type SnipError, type SnipSession } from "./types";

const warn = (e: unknown) => console.error(e);

const AREA_HINT =
  "Drag to select · Arrows move · Shift+Arrows resize · Enter snips · Tab changes mode · Esc cancels";
const COLOUR_HINT =
  "Move to a pixel · Click or Enter copies its colour · Arrows nudge · Tab changes mode · Esc cancels";

/** The transparent full-monitor overlay: a scrim over the live desktop, a selection, then a card. */
export function SnipApp() {
  const [state, dispatch] = useReducer(reduce, initialState);
  const latest = useRef(state);
  latest.current = state;
  const { phase, mode, rect, point, screen, job, closing } = state;
  const picking = phase === "idle" || phase === "selecting";

  useEffect(() => {
    const begin = (s: SnipSession) => {
      dispatch({ type: "start", mode: s.mode, screen: { w: s.width, h: s.height } });
    };
    const fail = (error: SnipError) => dispatch({ type: "fail", error });
    ipc
      .appearance()
      .then((a) => applyTheme(document.documentElement, a.active))
      .catch((e: unknown) => console.warn("get_appearance failed", e));
    const unlisten = [ipc.onStart(begin), ipc.onError(fail)];
    // A page loaded after snip://start asks for the capture instead; a bare page has none yet.
    ipc
      .session()
      .then((s) => latest.current.phase === "waiting" && begin(s))
      .catch((e) => {
        const error = ipc.asError(e);
        if (error.code !== "no_capture") fail(error);
      });
    return () => {
      for (const u of unlisten) u.then((fn) => fn()).catch(warn);
    };
  }, []);

  useEffect(() => {
    // A key the reducer acts on is ours; anything else (Tab on a card, Enter on a button) stays native.
    const onKey = (e: KeyboardEvent) => {
      const key = { key: e.key, ctrl: e.ctrlKey, shift: e.shiftKey };
      if (reduce(latest.current, { type: "key", key }) === latest.current) return;
      e.preventDefault();
      dispatch({ type: "key", key });
    };
    const at = (e: PointerEvent) => ({ x: e.clientX, y: e.clientY });
    const onDown = (e: PointerEvent) => e.button === 0 && dispatch({ type: "down", point: at(e) });
    const onMove = (e: PointerEvent) => dispatch({ type: "move", point: at(e) });
    const onUp = () => dispatch({ type: "up" });
    window.addEventListener("keydown", onKey);
    window.addEventListener("pointerdown", onDown);
    window.addEventListener("pointermove", onMove);
    window.addEventListener("pointerup", onUp);
    return () => {
      window.removeEventListener("keydown", onKey);
      window.removeEventListener("pointerdown", onDown);
      window.removeEventListener("pointermove", onMove);
      window.removeEventListener("pointerup", onUp);
    };
  }, []);

  useEffect(() => {
    if (!closing) return;
    // Hide only after an empty frame has painted: WebView2 keeps the last frame of a hidden window
    // and shows it again on the next snip, so a frame or card painted now would flash back then.
    let frame = requestAnimationFrame(() => {
      frame = requestAnimationFrame(() => ipc.close().catch(warn));
    });
    return () => cancelAnimationFrame(frame);
  }, [closing]);

  useEffect(() => {
    if (!job) return;
    ipc.run(job).then(
      (result) => dispatch({ type: "done", id: job.id, result }),
      (e) => dispatch({ type: "fail", id: job.id, error: ipc.asError(e) }),
    );
  }, [job]);

  const card = showsCard(state);
  const hint = mode === "colour" ? COLOUR_HINT : AREA_HINT;
  if (closing) return <main className="snip" aria-label={`Snip: ${MODE_LABEL[mode]}`} />;
  return (
    <main className={card ? "snip snip--card" : "snip"} aria-label={`Snip: ${MODE_LABEL[mode]}`}>
      <Scrim key={state.epoch} rect={rect} screen={screen} />
      <p role="status" className="snip-hint">
        {picking ? hint : ""}
      </p>
      {rect && phase !== "waiting" && <Frame rect={rect} />}
      {picking && mode === "colour" && point && <Loupe point={point} screen={screen} />}
      {card && <ResultCard key={state.epoch} state={state} dispatch={dispatch} />}
    </main>
  );
}
