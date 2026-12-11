import type { TranslatePart, TranslateState } from "../launcher/reducer";
import { Disclosure, Skeleton, Translated } from "../snip/CardBody";
import "../snip/card.css";
import "./translate.css";

/** Shown before the first Enter. */
export const TRANSLATE_HINT = "Press Enter to translate. Nothing is sent while you type.";

interface Props {
  translate: TranslateState;
  /** True while the "Copied" confirmation shows. */
  copied: boolean;
  onCopy: (part: TranslatePart) => void;
}

/** Translate's body: the hint, the request in flight, the error as a sentence, or the result. */
export function TranslateView({ translate: t, copied, onCopy }: Props) {
  const r = t.result;
  const copy = (part: TranslatePart, name: string) => ({
    name,
    run: () => onCopy(part),
    copied: copied && t.copiedPart === part,
  });
  return (
    <div className="translate-view" aria-live="polite">
      {t.status === "idle" && <p className="snip-card-note">{TRANSLATE_HINT}</p>}
      {t.status === "busy" && <Skeleton label="Translating…" />}
      {t.status === "error" && <p className="snip-card-text">{t.error}</p>}
      {r && (
        <>
          <p className="snip-card-note">Into {r.target}</p>
          <Translated
            t={r}
            natural={copy("natural", "Copy natural")}
            literal={copy("literal", "Copy literal")}
          />
          <Disclosure t={r} />
        </>
      )}
    </div>
  );
}
