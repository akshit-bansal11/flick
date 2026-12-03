import { Fragment, useCallback, useEffect, useState } from "react";
import { displayCombo, validateCombo } from "../firstrun/hotkeyRules";
import * as api from "./api";
import "./features.css";
import { HotkeyField } from "./HotkeyField";
import { OnOff } from "./OnOff";
import { SettingRow } from "./Row";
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
      <section>
        <h1 className="s-title">Snip</h1>
        <p className="s-help" role={errors.page ? "alert" : undefined}>
          {errors.page ?? "Loading…"}
        </p>
      </section>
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

  const setHotkey = (key: string, combo: string) => {
    const bad = combo && validateCombo(combo, "");
    if (bad) err(key, bad);
    else void save(key, combo);
  };

  return (
    <section>
      <h1 className="s-title">Snip</h1>
      <p className="s-desc">{feature.description}</p>
      <SettingRow label="Snip" hint="switches the hotkeys and the commands">
        <OnOff checked={feature.enabled} label="Snip" onChange={(on) => void toggle(on)} />
      </SettingRow>
      {fail("enabled")}

      <fieldset className="s-fields">
        <legend className="sec">Hotkeys</legend>
        <p className="s-help s-editor">{hotkeys[0]?.help}</p>
        {hotkeys.map((f) => {
          const combo = text(f.key);
          return (
            <Fragment key={f.key}>
              <SettingRow label={f.label} value={combo && displayCombo(combo)} hint="Not set">
                <HotkeyField
                  label={f.label}
                  value={combo}
                  clearable
                  onCombo={(c) => setHotkey(f.key, c)}
                />
              </SettingRow>
              {fail(f.key)}
            </Fragment>
          );
        })}
      </fieldset>

      {language?.kind.type === "select" && (
        <>
          <SettingRow
            label={language.label}
            help="Translate and Ask about this snip need a provider. Add one in Providers."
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
          {fail(language.key)}
        </>
      )}

      {textOnly && (
        <>
          <SettingRow label={textOnly.label} help={textOnly.help}>
            <OnOff
              checked={value(textOnly.key) === true}
              label={textOnly.label}
              onChange={(on) => void save(textOnly.key, on)}
            />
          </SettingRow>
          {fail(textOnly.key)}
        </>
      )}
    </section>
  );
}
