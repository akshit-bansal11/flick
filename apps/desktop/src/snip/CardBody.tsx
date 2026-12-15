import type { ReactNode } from "react";
import { Keycaps } from "../Keycaps";
import { videoFacts } from "./copy";
import type { AiResult, SnipKind, Translation, VideoFile, VideoProgress } from "./types";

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
  /** True for a moment after this action copied. */
  copied: boolean;
}

/** A button's face: its content, or a check and "Copied". Both share one grid cell, so the button never resizes. */
export function CopyFace({ copied, children }: { copied: boolean; children: ReactNode }) {
  return (
    <span className="snip-face">
      <span className={copied ? "snip-face-part snip-face-part--off" : "snip-face-part"}>
        {children}
      </span>
      <span
        className={copied ? "snip-face-part" : "snip-face-part snip-face-part--off"}
        aria-hidden="true"
      >
        <svg
          className="snip-check"
          viewBox="0 0 24 24"
          fill="none"
          stroke="currentColor"
          strokeWidth="2"
          strokeLinecap="round"
          strokeLinejoin="round"
          aria-hidden="true"
          focusable="false"
        >
          <polyline points="20 6 9 17 4 12" />
        </svg>
        Copied
      </span>
    </span>
  );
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
          <CopyFace copied={copy.copied}>
            Copy
            {primary && <Keycaps caps={["enter"]} decorative />}
          </CopyFace>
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
        <h3 className="snip-card-label">
          {t.sourceLanguage ? `Original · ${t.sourceLanguage}` : "Original"}
        </h3>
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

/** The disclosure (UX-09): who answered. */
export function Disclosure({ t }: { t: { provider: string; model: string } }) {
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
    </div>
  );
}

interface AiProps {
  kind: SnipKind;
  /** Null while the model works. */
  ai: AiResult | null;
  copy: Copyable;
  /** Recording to AI: the file, and whether it is being read or sent. */
  video: VideoFile | null;
  stage: VideoProgress["stage"] | null;
}

/** What the answer column says while the model works. */
function waiting(stage: AiProps["stage"]): string {
  if (stage === "reading") return "Reading the recording…";
  if (stage === "sending") return "Sending the recording to your model…";
  return "Waiting for the answer…";
}

/** An AI function's card body: the original on the left, the model's answer on the right. */
export function AiBody({ kind, ai, copy, video, stage }: AiProps) {
  let original: ReactNode;
  if (video) {
    original = (
      <>
        <p className="snip-card-text">{video.name}</p>
        <p className="snip-card-note">{videoFacts(video)}</p>
        <p className="snip-card-note snip-mono">{video.path}</p>
      </>
    );
  } else if (!ai) {
    const doing = kind === "ai_shot" ? "Sending the image…" : "Reading the text…";
    original = <Skeleton label={doing} />;
  } else if (ai.thumbnail) {
    original = <img className="snip-ai-thumb" src={ai.thumbnail} alt="The area that was sent" />;
  } else {
    original = <p className="snip-source">{ai.original}</p>;
  }
  return (
    <div className="snip-ai">
      <section className="snip-sec snip-ai-col">
        <h3 className="snip-card-label">Original</h3>
        {original}
      </section>
      <div className="snip-ai-col">
        {ai ? (
          <Section title="Result" text={ai.result} copy={copy} primary />
        ) : (
          <Skeleton label={waiting(stage)} />
        )}
      </div>
    </div>
  );
}
