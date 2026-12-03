import { oklchText, type Rgb, rgbText } from "./colour";
import type { Translation } from "./types";

const SKELETON_LINES = ["a", "b", "c"];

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

/** The two renderings, then the disclosure (UX-09) and the text-only notice (decision 8). */
export function Translated({ t }: { t: Translation }) {
  return (
    <>
      <h3 className="snip-card-label">Strict</h3>
      <p className="snip-card-text">{t.strict}</p>
      <h3 className="snip-card-label">Natural</h3>
      <p className="snip-card-text">{t.conversational}</p>
      <p className="snip-card-note">
        AI generated · {t.provider}
        {t.model ? ` · ${t.model}` : ""}
      </p>
      {t.textOnly && (
        <p className="snip-card-note">Sent as text: this model does not read images.</p>
      )}
    </>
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
