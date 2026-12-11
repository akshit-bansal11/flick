import { useEffect, useRef, useState } from "react";
import { type ActiveTheme, applyTheme, type Scheme, type ThemeView } from "../theme";
import * as api from "./api";
import { ImportTheme } from "./ImportTheme";
import { SettingRow } from "./Row";
import { PageHeader, Section } from "./Section";
import { ThemeList } from "./ThemeList";
import type { ThemeSlot } from "./themePicker";
import { type AppearancePatch, type AppearanceView, errorText } from "./types";

const SCHEMES: Scheme[] = ["system", "dark", "light"];
const SCHEME_LABEL: Record<Scheme, string> = { system: "System", dark: "Dark", light: "Light" };
const nameOf = (themes: ThemeView[], id: string) => themes.find((t) => t.id === id)?.name ?? id;

/** Settings > Appearance: colour scheme, the theme for each scheme, and the theme picker. */
export function Appearance() {
  const [a, setA] = useState<AppearanceView | null>(null);
  const [themes, setThemes] = useState<ThemeView[]>([]);
  const [error, setError] = useState<string | null>(null);
  const [picking, setPicking] = useState<ThemeSlot | null>(null);
  /** Bumps on import and delete so the picker reopens on the fresh list; `id` is the new row. */
  const [fresh, setFresh] = useState<{ n: number; id?: string }>({ n: 0 });
  /** Saves run one after another so a slow reply never lands after a newer one. */
  const chain = useRef<Promise<void>>(Promise.resolve());

  useEffect(() => {
    Promise.all([api.getAppearance(), api.listThemes()])
      .then(([view, list]) => {
        setA(view);
        setThemes(list);
      })
      .catch((e: unknown) => setError(errorText(e)));
  }, []);

  // Whenever the picker closes or changes slot (Esc, unmount, `change` toggled off, a save),
  // the saved theme is what stays painted: an unapplied preview never outlives its picker.
  const saved = useRef<ActiveTheme | null>(null);
  saved.current = a?.active ?? null;
  useEffect(() => {
    if (!picking) return;
    return () => applyTheme(document.documentElement, saved.current);
  }, [picking]);

  if (!a) {
    return (
      <>
        <PageHeader icon="appearance" title="Appearance" />
        <Section title="Appearance">
          <p className="sr" role={error ? "alert" : "status"}>
            {error ?? "Loading…"}
          </p>
        </Section>
      </>
    );
  }

  /** Saves a patch, applies the returned theme, and resolves true when it was stored. */
  const save = (patch: AppearancePatch): Promise<boolean> => {
    const prev = a;
    setA({ ...a, ...patch });
    const done = chain.current.then(async () => {
      try {
        const next = await api.setAppearance(patch);
        setA(next);
        applyTheme(document.documentElement, next.active);
        setError(null);
        return true;
      } catch (e) {
        setA(prev);
        applyTheme(document.documentElement, prev.active);
        setError(errorText(e));
        return false;
      }
    });
    chain.current = done.then(() => undefined);
    return done;
  };

  /** Takes the list an import or delete returned; paints the imported row, else the saved theme. */
  const onThemes = (list: ThemeView[], id?: string) => {
    setThemes(list);
    setFresh((f) => ({ n: f.n + 1, id }));
    const t = list.find((x) => x.id === id);
    if (t) {
      applyTheme(document.documentElement, { id: t.id, dark: t.dark, roles: t.roles });
      // The imported theme is only previewed: open its picker so Esc or a save settles it.
      setPicking(t.dark ? "darkTheme" : "lightTheme");
    } else applyTheme(document.documentElement, saved.current);
  };

  const picker = (slot: ThemeSlot, title: string) =>
    picking === slot && (
      <Section title={title}>
        <ThemeList
          key={`${picking}-${fresh.n}`}
          themes={themes}
          slot={slot}
          darkId={a.darkTheme}
          lightId={a.lightTheme}
          saved={a.active}
          selectId={fresh.id}
          onSave={save}
          onThemes={onThemes}
          onClose={() => setPicking(null)}
        />
      </Section>
    );

  const slotSection = (slot: ThemeSlot, title: string, id: string) => (
    <>
      <Section title={title}>
        <SettingRow
          label="Current theme"
          value={nameOf(themes, id)}
          description={`Used when the colour scheme is ${slot === "darkTheme" ? "dark" : "light"}. Change opens a filterable list with a live preview.`}
        >
          <button
            type="button"
            className="btn"
            aria-expanded={picking === slot}
            onClick={() => setPicking(picking === slot ? null : slot)}
          >
            Change
          </button>
        </SettingRow>
      </Section>
      {picker(slot, `Choose ${slot === "darkTheme" ? "dark" : "light"} theme`)}
    </>
  );

  return (
    <>
      <PageHeader icon="appearance" title="Appearance">
        {themes.length} themes. Pick one, or one for dark and one for light.
      </PageHeader>
      {error && (
        <div className="s-error" role="alert">
          {error}
        </div>
      )}

      <Section title="Mode">
        <SettingRow
          label="Colour scheme"
          description="System follows the Windows setting; dark and light force one of the two themes below."
        >
          <fieldset className="seg">
            <legend className="seg-legend">Colour scheme</legend>
            {SCHEMES.map((s) => (
              <label key={s} className="seg-opt">
                <input
                  type="radio"
                  name="scheme"
                  value={s}
                  checked={a.scheme === s}
                  onChange={() => {
                    if (a.scheme !== s) void save({ scheme: s });
                  }}
                />
                <span>{SCHEME_LABEL[s]}</span>
              </label>
            ))}
          </fieldset>
        </SettingRow>
      </Section>

      {slotSection("darkTheme", "Dark theme", a.darkTheme)}
      {slotSection("lightTheme", "Light theme", a.lightTheme)}

      <Section title="Import">
        <SettingRow
          label="VS Code theme"
          description="Reads a theme file, shows how each colour maps, and saves it after you confirm."
        >
          <ImportTheme onImported={onThemes} />
        </SettingRow>
      </Section>
    </>
  );
}
