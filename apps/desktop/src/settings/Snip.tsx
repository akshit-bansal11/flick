import { useCallback, useEffect, useState } from "react";
import { displayCombo, validateCombo } from "../firstrun/hotkeyRules";
import { Keycaps } from "../Keycaps";
import { capsOf } from "../shortcuts";
import * as api from "./api";
import { HotkeyField } from "./HotkeyField";
import { OnOff } from "./OnOff";
import { SettingRow } from "./Row";
import { PageHeader, Section } from "./Section";
import { errorText, type FeatureView } from "./types";

const SNIP = "snip";
const HOTKEYS = ["copy_hotkey", "translate_hotkey", "ask_hotkey", "colour_hotkey"];

/** Settings > Snip: the module switch, its four hotkeys, the translate language and text-only. */
export function Snip() {
  const [feature, setFeature] = useState<FeatureView | null>(null);
  const [errors, setErrors] = useState<Record<string, string | null>>({});
  const err = useCallback(
    (k: string, e: unknown) => setErrors((p) => ({ ...p, [k]: e ? errorText(e) : null })),
    [],
  );

  const refresh = useCallback(async () => {
    try {
      setFeature((await api.listFeatures()).features.find((f) => f.id === SNIP) ?? null);
    } catch (e) {
      err("page", e);
    }
  }, [err]);

  useEffect(() => {
    void refresh();
    const un = api.onFeaturesChanged(() => void refresh());
    return () => void un.then((f) => f());
  }, [refresh]);

  const fail = (k: string) =>
    errors[k] && (
      <div className="s-error" role="alert">
        {errors[k]}
      </div>
    );

  if (!feature) {
    return (
      <>
        <PageHeader icon="snip" title="Snip" />
        <Section title="Snip">
          <p className="sr" role={errors.page ? "alert" : "status"}>
            {errors.page ?? "Loading…"}
          </p>
        </Section>
      </>
    );
  }

  const fields = feature.schema.fields;
  const field = (k: string) => fields.find((f) => f.key === k);
  const value = (k: string) => feature.options[k] ?? field(k)?.default;
  const text = (k: string) => {
    const v = value(k);
    return typeof v === "string" ? v : "";
  };
  const hotkeys = HOTKEYS.flatMap((k) => field(k) ?? []);
  const language = field("target_language");
  const textOnly = field("text_only");

  const toggle = async (enabled: boolean) => {
    try {
      setFeature(await api.setFeatureEnabled(feature.id, enabled));
      err("enabled", null);
    } catch (e) {
      err("enabled", e);
    }
  };

  // The whole options object goes in, like the generic form: unset keys take their defaults.
  const save = async (key: string, next: unknown) => {
    const current = Object.fromEntries(fields.map((f) => [f.key, value(f.key)]));
    const options = { ...current, [key]: next };
    try {
      setFeature(await api.setFeatureOptions(feature.id, options));
      err(key, null);
    } catch (e) {
      err(key, e);
    }
  };

  const shown = (combo: string) =>
    combo ? (
      <Keycaps caps={capsOf(displayCombo(combo))} />
    ) : (
      <span className="s-muted">Not set</span>
    );

  const setHotkey = (key: string, combo: string) => {
    const bad = combo && validateCombo(combo, "");
    if (bad) err(key, bad);
    else void save(key, combo);
  };

  return (
    <>
      <PageHeader icon="snip" title="Snip">
        {feature.description}
      </PageHeader>

      <Section title="Feature">
        <SettingRow
          label="Snip"
          description="Turns the hotkeys and the commands on or off."
          body={fail("enabled")}
        >
          <OnOff checked={feature.enabled} label="Snip" onChange={(on) => void toggle(on)} />
        </SettingRow>
      </Section>

      <Section title="Hotkeys" description={hotkeys[0]?.help}>
        {hotkeys.map((f) => {
          const combo = text(f.key);
          return (
            <SettingRow key={f.key} label={f.label} value={shown(combo)} body={fail(f.key)}>
              <HotkeyField
                label={f.label}
                value={combo}
                clearable
                onCombo={(c) => setHotkey(f.key, c)}
              />
            </SettingRow>
          );
        })}
      </Section>

      {(language || textOnly) && (
        <Section title="Translation">
          {language?.kind.type === "select" && (
            <SettingRow
              label={language.label}
              description="Translate and Ask about this snip need a provider. Add one in Providers."
              body={fail(language.key)}
            >
              <select
                className="s-select"
                aria-label={language.label}
                value={text(language.key)}
                onChange={(e) => void save(language.key, e.target.value)}
              >
                {language.kind.options.map((o) => (
                  <option key={o} value={o}>
                    {o}
                  </option>
                ))}
              </select>
            </SettingRow>
          )}
          {textOnly && (
            <SettingRow
              label={textOnly.label}
              description={textOnly.help}
              body={fail(textOnly.key)}
            >
              <OnOff
                checked={value(textOnly.key) === true}
                label={textOnly.label}
                onChange={(on) => void save(textOnly.key, on)}
              />
            </SettingRow>
          )}
        </Section>
      )}
    </>
  );
}
