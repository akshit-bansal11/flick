import { Keycaps } from "../Keycaps";
import { oklchText, type Rgb, rgbText } from "./colour";
import type { Translation } from "./types";

const SKELETON_LINES = ["a", "b", "c", "d", "e", "f"];

/** Placeholder lines at the real line height, so the card does not jump when text arrives. */
export function Skeleton({ label }: { label: string }) {
  return (
    <>
      <p className="snip-card-status">{label}</p>
      <div aria-hidden="true">
        {SKELETON_LINES.map((id) => (
          <span key={id} className="snip-skeleton" />
        ))}
      </div>
    </>
  );
}

interface Copyable {
  /** Accessible name, such as "Copy natural". */
  name: string;
  run: () => void;
}

interface SectionProps {
  title: string;
  text: string;
  copy: Copyable;
  primary?: boolean;
}

function Section({ title, text, copy, primary }: SectionProps) {
  return (
    <section className="snip-sec">
      <div className="snip-sec-head">
        <h3 className="snip-card-label">{title}</h3>
        <button
          type="button"
          className={primary ? "snip-btn snip-btn--primary" : "snip-btn"}
          aria-label={copy.name}
          aria-keyshortcuts={primary ? "Enter" : undefined}
          onClick={copy.run}
        >
          Copy
          {primary && <Keycaps caps={["enter"]} decorative />}
        </button>
      </div>
      <p className="snip-card-text">{text}</p>
    </section>
  );
}

interface TranslatedProps {
  t: Translation;
  natural: Copyable;
  literal: Copyable;
}

/** What was read, then the natural and literal renderings, each with its own Copy. */
export function Translated({ t, natural, literal }: TranslatedProps) {
  return (
    <>
      <section className="snip-sec">
        <h3 className="snip-card-label">Original</h3>
        {t.source ? (
          <p className="snip-source">{t.source}</p>
        ) : (
          <p className="snip-source snip-source--empty">Read from the image.</p>
        )}
      </section>
      <Section title="Natural" text={t.conversational} copy={natural} primary />
      <Section title="Literal" text={t.strict} copy={literal} />
    </>
  );
}

/** The disclosure (UX-09) and the text-only notice (decision 8). */
export function Disclosure({ t }: { t: Translation }) {
  return (
    <div className="snip-card-meta">
      <p className="snip-card-note">
        AI generated · {t.provider}
        {t.model && (
          <>
            {" · "}
            <span className="snip-mono">{t.model}</span>
          </>
        )}
      </p>
      {t.textOnly && (
        <p className="snip-card-note">Sent as text: this model does not read images.</p>
      )}
    </div>
  );
}

/** The picked colour in the three notations designers paste. */
export function ColourRows({ hex, rgb }: { hex: string; rgb: Rgb }) {
  const rows: [string, string][] = [
    ["Hex", hex],
    ["RGB", rgbText(rgb)],
    ["OKLCH", oklchText(rgb)],
  ];
  return (
    <div className="snip-colour">
      <span className="snip-swatch" aria-hidden="true" style={{ background: hex }} />
      <dl className="snip-colour-rows">
        {rows.map(([name, value]) => (
          <div key={name}>
            <dt>{name}</dt>
            <dd>{value}</dd>
          </div>
        ))}
      </dl>
    </div>
  );
}
