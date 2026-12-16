import { Keycaps } from "../Keycaps";
import type { Attachment as AttachmentData } from "../launcher/reducer";
import { caps } from "../shortcuts";

interface Props {
  attachment: AttachmentData;
  onRemove: () => void;
}

/** The captured text, shown before anything is sent. Blocked content shows why instead of a preview. */
export function Attachment({ attachment: a, onRemove }: Props) {
  return (
    <section className="attach" aria-label="Attached text">
      <div className="attach-head">
        <span>{`${a.sourceApp ? `From ${a.sourceApp} · ` : ""}${a.length} characters`}</span>
        <button
          type="button"
          className="attach-remove"
          tabIndex={-1}
          onMouseDown={(e) => e.preventDefault()}
          onClick={onRemove}
        >
          Remove
          <Keycaps caps={caps("removeAttachment")} />
        </button>
      </div>
      {a.blocked && (
        <p className="attach-blocked" role="alert">
          {a.reason ?? "This text cannot be sent."}
        </p>
      )}
      {!a.blocked && a.preview !== "" && <pre className="attach-text">{a.preview}</pre>}
    </section>
  );
}
