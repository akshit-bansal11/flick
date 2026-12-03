import { Keycaps } from "../Keycaps";
import type { Attachment as AttachmentData } from "../launcher/reducer";
import { caps } from "../shortcuts";

interface Props {
  attachment: AttachmentData;
  /** Label of the provider the next Enter sends to; named in a snip's hint. */
  provider?: string;
  onRemove: () => void;
}

const SNIP_BLOCKED =
  "This snip contains text that looks like a secret or API key, so it was not attached. Snip a smaller area.";

/** What the head line says: the captured text, or a snip's size and how much text was read. */
function summary(a: AttachmentData): string {
  if (a.image) {
    const { width, height, lines } = a.image;
    return `Snip ${width} × ${height} · ${lines} ${lines === 1 ? "line" : "lines"} of text read`;
  }
  return `${a.sourceApp ? `From ${a.sourceApp} · ` : ""}${a.length} characters`;
}

/** The captured text or snip, shown before anything is sent. Blocked content shows why instead of a preview. */
export function Attachment({ attachment: a, provider, onRemove }: Props) {
  const to = provider ?? "your AI";
  return (
    <section className="attach" aria-label={a.image ? "Attached snip" : "Attached text"}>
      <div className="attach-head">
        <span className={a.image ? "attach-chip" : undefined}>{summary(a)}</span>
        <button type="button" className="attach-remove" tabIndex={-1} onClick={onRemove}>
          Remove
          <Keycaps caps={caps("removeAttachment")} />
        </button>
      </div>
      {a.blocked ? (
        <p className="attach-blocked" role="alert">
          {a.reason ?? (a.image ? SNIP_BLOCKED : "This text cannot be sent.")}
        </p>
      ) : (
        <>
          {a.preview !== "" && <pre className="attach-text">{a.preview}</pre>}
          {a.image && (
            <p className="attach-hint">Enter sends the image to {to} · Esc cancels</p>
          )}
        </>
      )}
    </section>
  );
}
