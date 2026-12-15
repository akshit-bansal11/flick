import { useCallback, useEffect, useState } from "react";
import { displayCombo, validateCombo } from "../firstrun/hotkeyRules";
import { Keycaps } from "../Keycaps";
import { capsOf } from "../shortcuts";
import { colourText } from "../snip/colour";
import type { ColourFormat } from "../snip/types";
import * as api from "./api";
import { HotkeyField } from "./HotkeyField";
import { OnOff } from "./OnOff";
import { SettingRow } from "./Row";
import { PageHeader, Section } from "./Section";
import { SNIP_GROUPS } from "./snipGroups";
import { type CaptureFolderInfo, errorText, type FeatureView, type Field } from "./types";

const SNIP = "snip";
/** The colour the Copy colour examples are written in (dodger blue). */
const SAMPLE: readonly [number, number, number] = [30, 144, 255];
const SAMPLE_HEX = "#1E90FF";

const INSIDE_INSTALL =
  "This folder is inside the app's install folder. Uninstalling deletes it with your captures.";

const isColourFormat = (o: string): o is ColourFormat =>
  o === "hex" || o === "rgb" || o === "oklch";

/** A select option's text; colour formats show an example. */
const optionText = (key: string, o: string) =>
  key === "colour_format" && isColourFormat(o) ? `${o}: ${colourText(o, SAMPLE_HEX, SAMPLE)}` : o;

/** Settings > Snip: the module switch, the capture folder, then one section per function. */
export function Snip() {
  const [feature, setFeature] = useState<FeatureView | null>(null);
  const [folder, setFolder] = useState<CaptureFolderInfo | null>(null);
  const [errors, setErrors] = useState<Record<string, string | null>>({});
  const err = useCallback(
    (k: string, e: unknown) => setErrors((p) => ({ ...p, [k]: e ? errorText(e) : null })),
    [],
  );

  const refresh = useCallback(async () => {
    try {
      setFeature((await api.listFeatures()).features.find((f) => f.id === SNIP) ?? null);
      setFolder(await api.captureFolderInfo());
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
  const language = field("target_language");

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
      return true;
    } catch (e) {
      err(key, e);
      return false;
    }
  };

  const changeFolder = async () => {
    try {
      const picked = await api.pickCaptureFolder();
      if (picked !== null && (await save("folder", picked))) {
        setFolder(await api.captureFolderInfo());
      }
    } catch (e) {
      err("folder", e);
    }
  };

  const openFolder = () =>
    api.openCaptureFolder().then(
      () => err("folder", null),
      (e) => err("folder", e),
    );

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

  /** One field's row, by its kind: switch, hotkey, select, prompt or number. */
  const row = (f: Field, title: string) => {
    if (f.key.endsWith("_enabled")) {
      return (
        <SettingRow key={f.key} label={title} description={f.help} body={fail(f.key)}>
          <OnOff
            checked={value(f.key) === true}
            label={title}
            onChange={(on) => void save(f.key, on)}
          />
        </SettingRow>
      );
    }
    if (f.key.endsWith("_hotkey")) {
      const combo = text(f.key);
      return (
        <SettingRow key={f.key} label="Hotkey" value={shown(combo)} body={fail(f.key)}>
          <HotkeyField label={title} value={combo} clearable onCombo={(c) => setHotkey(f.key, c)} />
        </SettingRow>
      );
    }
    if (f.kind.type === "select") {
      return (
        <SettingRow key={f.key} label={f.label} description={f.help} body={fail(f.key)}>
          <select
            className="s-select"
            aria-label={f.label}
            value={text(f.key)}
            onChange={(e) => void save(f.key, e.target.value)}
          >
            {f.kind.options.map((o) => (
              <option key={o} value={o}>
                {optionText(f.key, o)}
              </option>
            ))}
          </select>
        </SettingRow>
      );
    }
    if (f.kind.type === "longText") {
      return (
        <SettingRow key={f.key} label={f.label} description={f.help} body={fail(f.key)}>
          <textarea
            className="s-input s-textarea"
            aria-label={`${title} prompt`}
            placeholder={f.kind.placeholder}
            rows={3}
            defaultValue={text(f.key)}
            onBlur={(e) => {
              if (e.target.value !== text(f.key)) void save(f.key, e.target.value);
            }}
          />
        </SettingRow>
      );
    }
    if (f.kind.type === "number") {
      const { min, max, step } = f.kind;
      const v = value(f.key);
      return (
        <SettingRow key={f.key} label={f.label} description={f.help} body={fail(f.key)}>
          <input
            type="number"
            className="s-input"
            aria-label={f.label}
            min={min}
            max={max}
            step={step}
            defaultValue={typeof v === "number" ? v : undefined}
            onBlur={(e) => {
              const n = Number(e.target.value);
              if (e.target.value !== "" && n >= min && n <= max) void save(f.key, n);
            }}
          />
        </SettingRow>
      );
    }
    return null;
  };

  return (
    <>
      <PageHeader icon="snip" title="Snip">
        {feature.description}
      </PageHeader>

      <Section title="Feature">
        <SettingRow
          label="Snip"
          description="Turns every Snip function, its hotkey and its command on or off."
          body={fail("enabled")}
        >
          <OnOff checked={feature.enabled} label="Snip" onChange={(on) => void toggle(on)} />
        </SettingRow>
      </Section>

      <Section title="Capture folder">
        <SettingRow
          label="Saves to"
          description={folder?.path ?? text("folder")}
          body={
            <>
              {folder?.insideInstall && (
                <p className="s-error" role="status">
                  {INSIDE_INSTALL}
                </p>
              )}
              {fail("folder")}
            </>
          }
        >
          <button type="button" className="btn" onClick={() => void changeFolder()}>
            Change
          </button>
          <button type="button" className="btn" onClick={() => void openFolder()}>
            Open
          </button>
        </SettingRow>
      </Section>

      {SNIP_GROUPS.map((g) => (
        <Section key={g.id} title={g.title} description={g.description}>
          {g.keys
            .flatMap((k) => field(k) ?? [])
            .map((f) => {
              // JPEG quality only matters for JPEG.
              if (f.key === "shot_quality" && text("shot_format") !== "jpg") return null;
              return row(f, g.title);
            })}
        </Section>
      ))}

      {language?.kind.type === "select" && (
        <Section title="Translate">
          <SettingRow
            label={language.label}
            description="Used by Translate (?=) and as {language} in the AI prompts. They need a provider; add one in Providers."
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
        </Section>
      )}
    </>
  );
}
