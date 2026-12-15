import { type CSSProperties, useEffect, useRef } from "react";
import { APP_DISPLAY_NAME } from "../brand";
import { Keycaps } from "../Keycaps";
import { MODES } from "../launcher/reducer";
import { Logo } from "../tour/Logo";
import "./firstrun.css";

const CHIPS = Object.values(MODES);

interface Props {
  /** Show the "no problem" note instead of the tour question. */
  note: boolean;
  onTour: () => void;
  onSkip: () => void;
  onContinue: () => void;
}

/** Primary button that takes focus when it appears. */
function Primary({ onClick, children }: { onClick: () => void; children: string }) {
  const ref = useRef<HTMLButtonElement>(null);
  useEffect(() => ref.current?.focus(), []);
  return (
    <button type="button" ref={ref} className="btn pri" onClick={onClick}>
      {children}
    </button>
  );
}

/** First screen of first run: logo, the prefixes, and the tour question. */
export function Welcome({ note, onTour, onSkip, onContinue }: Props) {
  if (note) {
    return (
      <main className="fr-shell">
        <div className="fr-card fr-welcome">
          <p className="s-h1 fr-rise">
            No problem. You can take the tour any time from Settings &gt; General &gt; Take the
            tour.
          </p>
          <div className="fr-actions">
            <Primary onClick={onContinue}>Continue</Primary>
          </div>
        </div>
      </main>
    );
  }
  return (
    <main className="fr-shell">
      <div className="fr-card fr-welcome">
        <Logo size={96} animated />
        <h1 className="s-h1 fr-rise">{APP_DISPLAY_NAME} to anything.</h1>
        <p className="s-muted">
          Apps, files, answers and the text on your screen, one keystroke away.
        </p>
        <div className="fr-chips">
          {CHIPS.map((m, i) => (
            <span key={m.prefix} className="fr-chip" style={{ "--i": i + 1 } as CSSProperties}>
              <Keycaps caps={[m.prefix]} /> {m.label}
            </span>
          ))}
        </div>
        <p className="s-muted">Alt+Shift+T copies text from anywhere on screen, offline.</p>
        <p>Take a 2-minute interactive tour?</p>
        <div className="fr-actions">
          <button type="button" className="btn" onClick={onSkip}>
            Not now
          </button>
          <Primary onClick={onTour}>Take the tour</Primary>
        </div>
      </div>
    </main>
  );
}
