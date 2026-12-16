import { useCallback, useEffect, useState } from "react";
import { chordFromCombo } from "../firstrun/hotkeyRules";
import { Keycaps } from "../Keycaps";
import { capsOf, REBINDABLE, SHORTCUTS, setBindings, validateBinding } from "../shortcuts";
import * as api from "./api";
import { HotkeyField } from "./HotkeyField";
import { SettingRow } from "./Row";
import { errorText } from "./types";

const LABEL: Record<(typeof REBINDABLE)[number], string> = {
  model: "Next model",
  effort: "Next effort",
  tabPrev: "Previous mode tab",
};

const defaultOf = (id: string): string => SHORTCUTS.find((s) => s.id === id)?.keys ?? "";

/** Rows for the three rebindable Ask keys; saved through `set_key_bindings`. */
export function AskKeys() {
  const [saved, setSaved] = useState<Record<string, string>>({});
  const [errors, setErrors] = useState<Record<string, string>>({});

  const load = useCallback(() => {
    api.getKeyBindings().then(
      (m) => {
        setBindings(m);
        setSaved(m);
      },
      (e: unknown) => setErrors({ model: errorText(e) }),
    );
  }, []);
  useEffect(load, [load]);

  const save = async (id: string, chord: string) => {
    const bad = chord === "" ? null : validateBinding(id, chord);
    if (bad) {
      setErrors((p) => ({ ...p, [id]: bad }));
      return;
    }
    try {
      const next = await api.setKeyBindings({ ...saved, [id]: chord });
      setBindings(next);
      setSaved(next);
      setErrors((p) => ({ ...p, [id]: "" }));
    } catch (e) {
      setErrors((p) => ({ ...p, [id]: errorText(e) }));
    }
  };

  return (
    <>
      {REBINDABLE.map((id) => {
        const label = LABEL[id];
        const current = saved[id] ?? defaultOf(id);
        return (
          <SettingRow
            key={id}
            label={label}
            value={<Keycaps caps={capsOf(current)} />}
            body={
              errors[id] ? (
                <p className="s-error" role="alert">
                  {errors[id]}
                </p>
              ) : undefined
            }
          >
            <HotkeyField label={label} onCombo={(c) => void save(id, c && chordFromCombo(c))} />
            {saved[id] && (
              <button
                type="button"
                className="btn"
                aria-label={`Reset ${label}`}
                onClick={() => void save(id, "")}
              >
                Reset
              </button>
            )}
          </SettingRow>
        );
      })}
    </>
  );
}
