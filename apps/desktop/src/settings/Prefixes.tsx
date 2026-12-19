import { useCallback, useEffect, useState } from "react";
import { applyPrefixes, type Entered, MODES } from "../launcher/reducer";
import * as api from "./api";
import { ClearClipboard } from "./ClearClipboard";
import "./features.css";
import { OnOff } from "./OnOff";
import { PrefixRow } from "./PrefixRow";
import { OTHER_GROUP, OWN_PAGE, PREFIX_GROUPS, type PrefixGroup } from "./prefixGroups";
import { SettingRow } from "./Row";
import { SchemaForm } from "./SchemaForm";
import { PageHeader } from "./Section";
import { SnippetsEditor } from "./SnippetsEditor";
import { errorText, type FeatureView, type ModeToggle } from "./types";

const sentence = (s: string) => s.charAt(0).toUpperCase() + s.slice(1);

/** Settings > Prefixes: one section per launcher prefix, with its mode switch and its modules. Takes no props. */
export function Prefixes() {
  const [features, setFeatures] = useState<FeatureView[]>([]);
  const [modes, setModes] = useState({ find: false, query: false });
  const [prefixes, setPrefixes] = useState<Record<string, string>>({});
  const [open, setOpen] = useState<string | null>(null);
  const [errors, setErrors] = useState<Record<string, string | null>>({});
  const err = useCallback(
    (k: string, e: unknown) => setErrors((p) => ({ ...p, [k]: e ? errorText(e) : null })),
    [],
  );

  const refresh = useCallback(async () => {
    try {
      const [list, s, changed] = await Promise.all([
        api.listFeatures(),
        api.getSettings(),
        api.getPrefixes(),
      ]);
      applyPrefixes(changed);
      setPrefixes(changed);
      setFeatures(list.features);
      setModes({ find: s.findEnabled, query: s.queryEnabled });
    } catch (e) {
      err("page", e);
    }
  }, [err]);

  useEffect(() => {
    void refresh();
    const un = api.onFeaturesChanged(() => void refresh());
    return () => void un.then((f) => f());
  }, [refresh]);

  const patch = (id: string, p: Partial<FeatureView>) =>
    setFeatures((l) => l.map((x) => (x.id === id ? { ...x, ...p } : x)));

  const toggleFeature = async (f: FeatureView, enabled: boolean) => {
    patch(f.id, { enabled });
    try {
      const v = await api.setFeatureEnabled(f.id, enabled);
      setFeatures((l) => l.map((x) => (x.id === f.id ? v : x)));
      err(f.id, null);
    } catch (e) {
      patch(f.id, { enabled: f.enabled });
      err(f.id, e);
    }
  };

  const toggleMode = async (mode: ModeToggle, enabled: boolean) => {
    setModes((m) => ({ ...m, [mode]: enabled }));
    try {
      await api.setModeEnabled(mode, enabled);
      err(mode, null);
    } catch (e) {
      setModes((m) => ({ ...m, [mode]: !enabled }));
      err(mode, e);
    }
  };

  const savePrefix = async (mode: Entered, prefix: string) => {
    const changed = await api.setPrefixes({ ...prefixes, [mode]: prefix });
    applyPrefixes(changed);
    setPrefixes(changed);
  };

  const saveOptions = async (id: string, options: Record<string, unknown>) => {
    const v = await api.setFeatureOptions(id, options);
    setFeatures((l) => l.map((x) => (x.id === id ? v : x)));
  };

  const grouped = new Set([...PREFIX_GROUPS.flatMap((g) => g.features), ...OWN_PAGE]);
  const other = features.filter((f) => !grouped.has(f.id));
  const groups = other.length > 0 ? [...PREFIX_GROUPS, OTHER_GROUP] : PREFIX_GROUPS;
  const itemsOf = (g: PrefixGroup) =>
    g.id === OTHER_GROUP.id
      ? other
      : g.features.flatMap((id) => features.find((f) => f.id === id) ?? []);

  const fail = (k: string) =>
    errors[k] && (
      <div className="s-error" role="alert">
        {errors[k]}
      </div>
    );

  const modeRow = (label: string, key: ModeToggle) => (
    <SettingRow
      label={label}
      description="Turns this search on or off. Off stops it completely."
      body={fail(key)}
    >
      <OnOff checked={modes[key]} label={label} onChange={(v) => void toggleMode(key, v)} />
    </SettingRow>
  );

  return (
    <>
      <PageHeader icon="prefixes" title="Prefixes">
        Each prefix searches its own modules. Type another symbol to change a prefix. A module that
        is off stops completely.
      </PageHeader>
      {errors.page && (
        <div className="s-error" role="alert">
          {errors.page}
        </div>
      )}
      {groups.map((g) => {
        const items = itemsOf(g);
        if (items.length === 0 && !g.toggle) return null;
        const def = g.mode ? MODES[g.mode] : null;
        const id = `f-head-${g.id}`;
        return (
          <section key={g.id} className="s-sec" aria-labelledby={id}>
            <h2 id={id} className="s-h2 f-head">
              {def && (
                <span className="s-mono f-key" aria-hidden="true">
                  {def.prefix}
                </span>
              )}
              {def?.label ?? g.title ?? g.id}
            </h2>
            <p className="s-cap">{sentence(def?.desc ?? g.desc ?? "")}</p>
            <div className="s-card">
              {g.mode && (
                <PrefixRow mode={g.mode} changed={prefixes[g.mode]} onSave={savePrefix} />
              )}
              {g.toggle && modeRow(g.toggle.label, g.toggle.key)}
              {items.map((f) => (
                <SettingRow
                  key={f.id}
                  label={f.title}
                  description={sentence(f.description)}
                  body={
                    <>
                      {fail(f.id)}
                      {open === f.id && (
                        <SchemaForm
                          fields={f.schema.fields}
                          options={f.options}
                          onSave={(o) => saveOptions(f.id, o)}
                        />
                      )}
                    </>
                  }
                >
                  {f.schema.fields.length > 0 && (
                    <button
                      type="button"
                      className="btn"
                      aria-expanded={open === f.id}
                      aria-label={`Options for ${f.title}`}
                      onClick={() => setOpen(open === f.id ? null : f.id)}
                    >
                      Options
                    </button>
                  )}
                  <OnOff
                    checked={f.enabled}
                    label={`Enable ${f.title}`}
                    onChange={(v) => void toggleFeature(f, v)}
                  />
                </SettingRow>
              ))}
              {g.id === "clipboard" && items.length > 0 && <ClearClipboard />}
              {g.id === "snippets" && items.length > 0 && <SnippetsEditor />}
            </div>
          </section>
        );
      })}
    </>
  );
}
