import { useCallback, useEffect, useState } from "react";
import * as api from "./api";
import { AskKeys } from "./AskKeys";
import {
  cheapestFirst,
  find,
  lacks,
  NEED,
  NONE_REASON,
  optionText,
  priceText,
} from "./modelOptions";
import type { PageId } from "./Nav";
import { SettingRow } from "./Row";
import { PageHeader, Section } from "./Section";
import { errorText, type ModelList, type ModelRole, type ProviderView } from "./types";
import "./models.css";

interface RoleRow {
  role: ModelRole;
  label: string;
  description: string;
}

const SECTIONS: { title: string; rows: RoleRow[] }[] = [
  {
    title: "Ask (?)",
    rows: [{ role: "ask", label: "Ask model", description: "Answers typed after ? in the bar." }],
  },
  {
    title: "Translate (?=)",
    rows: [
      {
        role: "translate",
        label: "Translate model",
        description: "Translates text typed after ?= in the bar.",
      },
    ],
  },
  {
    title: "Snip AI",
    rows: [
      { role: "snip_text", label: "Text", description: "Used by Snip functions that send text." },
      {
        role: "snip_image",
        label: "Image",
        description: "Used by Snip functions that send a screenshot.",
      },
      {
        role: "snip_video",
        label: "Video",
        description: "Used by Snip functions that send a recording.",
      },
    ],
  },
];

interface Props {
  /** Opens another settings page (the empty state links to Providers). */
  onNavigate?: (id: PageId) => void;
}

/** Models page: one picker per role, cheapest model by default, plus per-provider refresh. */
export function Models({ onNavigate }: Props) {
  const [list, setList] = useState<ModelList | null>(null);
  const [enabled, setEnabled] = useState<ProviderView[]>([]);
  const [err, setErr] = useState<string | null>(null);

  const reload = useCallback(() => {
    Promise.all([api.listModels(), api.listProviders()]).then(
      ([l, p]) => {
        setList(l);
        setEnabled(p.filter((x) => x.enabled));
        setErr(null);
      },
      (e: unknown) => setErr(errorText(e)),
    );
  }, []);
  useEffect(reload, [reload]);
  useEffect(() => {
    const un = api.onSettingsChanged((p) => {
      if (p.section === "models" || p.section === "providers") reload();
    });
    return () => {
      un.then((f) => f());
    };
  }, [reload]);

  const run = async (job: Promise<unknown>) => {
    try {
      await job;
      reload();
    } catch (e) {
      setErr(errorText(e));
    }
  };

  const choose = (role: ModelRole, id: string) =>
    run(api.setModelPick(role, id === "" ? null : id));

  const on = new Set(enabled.map((p) => p.id));
  const providers = (list?.providers ?? []).filter((p) => on.has(p.id));

  const autoText = (role: ModelRole): string => {
    const r = list?.picks.find((x) => x.role === role)?.resolved;
    if (!r) return `Auto: none. ${NONE_REASON[NEED[role]]}`;
    const p = providers.find((x) => x.id === r.providerId);
    const m = p?.models.find((x) => x.id === r.model);
    return `Auto: ${p?.title ?? r.providerId} · ${r.model}${m ? ` (${priceText(m)})` : ""}`;
  };

  const detected = (p: { models: unknown[]; fetchedAt: string | null }): string =>
    `${p.models.length} models${p.fetchedAt ? `, updated ${p.fetchedAt.slice(0, 10)}` : ""}.`;

  return (
    <>
      <PageHeader icon="models" title="Models">
        Pick which model answers each job. Auto uses the cheapest model that can do it.
      </PageHeader>
      {err && (
        <p className="s-error" role="alert">
          {err}
        </p>
      )}
      {list && providers.length === 0 && (
        <Section title="Models">
          <SettingRow
            label="Add a provider first"
            description="Models appear here once a provider is added and its models are detected."
          >
            <button type="button" className="btn pri" onClick={() => onNavigate?.("providers")}>
              Open Providers
            </button>
          </SettingRow>
        </Section>
      )}
      {list &&
        providers.length > 0 &&
        SECTIONS.map((s) => (
          <Section key={s.title} title={s.title}>
            {s.rows.map((r) => {
              const stored = list.picks.find((x) => x.role === r.role)?.id ?? null;
              const chosen = stored ? find(providers, stored) : undefined;
              return (
                <SettingRow key={r.role} label={r.label} description={r.description}>
                  <select
                    className="s-select m-select"
                    aria-label={r.label}
                    value={chosen && stored ? stored : ""}
                    onChange={(e) => void choose(r.role, e.target.value)}
                  >
                    <option value="">{autoText(r.role)}</option>
                    {providers.map((p) => (
                      <optgroup key={p.id} label={p.title}>
                        {cheapestFirst(p.models).map((m) => (
                          <option key={m.id} value={`${p.id}/${m.id}`}>
                            {optionText(m)}
                          </option>
                        ))}
                      </optgroup>
                    ))}
                  </select>
                  {lacks(NEED[r.role], chosen) && (
                    <p className="m-warn" role="note">
                      This model may not read {NEED[r.role] === "image" ? "images" : "video"}. It is
                      sent anyway; failures come from the provider.
                    </p>
                  )}
                </SettingRow>
              );
            })}
            {s.title === "Ask (?)" && <AskKeys />}
          </Section>
        ))}
      {list && providers.length > 0 && (
        <Section title="Detected models">
          {providers.map((p) => (
            <SettingRow key={p.id} label={p.title} description={detected(p)}>
              <button
                type="button"
                className="btn"
                aria-label={`Refresh ${p.title} models`}
                onClick={() => void run(api.refreshProviderModels(p.id))}
              >
                Refresh models
              </button>
            </SettingRow>
          ))}
        </Section>
      )}
    </>
  );
}
