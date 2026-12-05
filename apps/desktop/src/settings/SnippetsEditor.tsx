import { useCallback, useEffect, useState } from "react";
import * as api from "./api";
import { SettingRow } from "./Row";
import { errorText } from "./types";

interface Draft {
  id: number;
  name: string;
  text: string;
  keywords: string;
}

const PLACEHOLDERS = "{date} {time} {clipboard} {cursor}";

const split = (s: string): string[] =>
  s
    .split(",")
    .map((w) => w.trim())
    .filter(Boolean);

/** The snippet list in Settings > Prefixes: edit and save to snippets.toml. Takes no props. */
export function SnippetsEditor() {
  const [path, setPath] = useState("");
  const [rows, setRows] = useState<Draft[]>([]);
  const [next, setNext] = useState(0);
  const [error, setError] = useState<string | null>(null);
  const [saved, setSaved] = useState(false);

  const load = useCallback(async () => {
    try {
      const v = await api.snippetsGet();
      setPath(v.path);
      setRows(
        v.snippets.map((s, i) => ({
          id: i,
          name: s.name,
          text: s.text,
          keywords: (s.keywords ?? []).join(", "),
        })),
      );
      setNext(v.snippets.length);
    } catch (e) {
      setError(errorText(e));
    }
  }, []);

  useEffect(() => {
    void load();
  }, [load]);

  const edit = (id: number, patch: Partial<Draft>) => {
    setSaved(false);
    setRows((l) => l.map((r) => (r.id === id ? { ...r, ...patch } : r)));
  };

  const save = async () => {
    if (rows.some((r) => !r.name.trim() || !r.text.trim())) {
      setError("Every snippet needs a name and text.");
      return;
    }
    try {
      await api.snippetsSave(
        rows.map((r) => ({ name: r.name.trim(), text: r.text, keywords: split(r.keywords) })),
      );
      setError(null);
      setSaved(true);
    } catch (e) {
      setError(errorText(e));
    }
  };

  const reveal = async () => {
    try {
      await api.snippetsReveal();
    } catch (e) {
      setError(errorText(e));
    }
  };

  return (
    <SettingRow
      label="Snippets"
      description={`Saved text pasted by ;. Placeholders: ${PLACEHOLDERS}.`}
      value={path && <span className="s-path">{path}</span>}
      body={
        <div className="s-roots">
          <ul className="s-list">
            {rows.map((r, i) => (
              <li key={r.id} className="s-list-item sn-item">
                <input
                  className="s-input"
                  aria-label={`Snippet ${i + 1} name`}
                  value={r.name}
                  onChange={(e) => edit(r.id, { name: e.target.value })}
                />
                <input
                  className="s-input"
                  aria-label={`Snippet ${i + 1} keywords`}
                  placeholder="Keywords, separated by commas"
                  value={r.keywords}
                  onChange={(e) => edit(r.id, { keywords: e.target.value })}
                />
                <textarea
                  className="s-input sn-text"
                  rows={3}
                  aria-label={`Snippet ${i + 1} text`}
                  value={r.text}
                  onChange={(e) => edit(r.id, { text: e.target.value })}
                />
                <button
                  type="button"
                  className="btn"
                  aria-label={`Delete snippet ${i + 1}`}
                  onClick={() => {
                    setSaved(false);
                    setRows((l) => l.filter((x) => x.id !== r.id));
                  }}
                >
                  Delete
                </button>
              </li>
            ))}
          </ul>
          {error && (
            <div className="s-error" role="alert">
              {error}
            </div>
          )}
          {saved && <div className="s-help">Saved.</div>}
          <div className="sn-actions">
            <button
              type="button"
              className="btn"
              onClick={() => {
                setSaved(false);
                setRows((l) => [...l, { id: next, name: "", text: "", keywords: "" }]);
                setNext(next + 1);
              }}
            >
              Add snippet
            </button>
            <button type="button" className="btn pri" onClick={() => void save()}>
              Save snippets
            </button>
            <button type="button" className="btn" onClick={() => void reveal()}>
              Open snippets.toml
            </button>
          </div>
        </div>
      }
    />
  );
}
