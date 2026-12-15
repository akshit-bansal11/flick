import { useCallback, useEffect, useState } from "react";
import { AddKeyDialog } from "./AddKeyDialog";
import * as api from "./api";
import { MaskedKey, StatusPill } from "./MaskedKey";
import { OnOff } from "./OnOff";
import { SettingRow } from "./Row";
import { PageHeader, Section } from "./Section";
import {
  errorText,
  type ModelView,
  type ProbeResult,
  type ProviderGroup,
  type ProviderModels,
  type ProviderView,
} from "./types";
import "./providers.css";

const GROUPS: [ProviderGroup, string][] = [
  ["local", "Local"],
  ["free", "Free gateways"],
  ["own_key", "Your own key"],
];

function hostOf(url: string): string {
  try {
    return new URL(url).hostname;
  } catch {
    return "";
  }
}

/** Secret name for a provider key: provider.<id>@<host>, host from the base URL (Rust re-validates). */
const secretName = (p: ProviderView) => `provider.${p.id}@${hostOf(p.base_url)}`;

function statusText(p: ProviderView, probe?: ProbeResult): string {
  if (p.key_required) return p.key ? "Key saved" : "No key";
  if (!probe) return "Not probed";
  return probe.reachable ? "Detected" : "Not running";
}

function describe(p: ProviderView): string {
  const host = hostOf(p.base_url);
  if (p.key_required) return `Uses your own API key, sent only to ${host}.`;
  if (p.group === "local") return `Runs on this computer at ${host}.`;
  return `Free gateway at ${host}. No key needed.`;
}

/** Plain words for a failed model fetch. */
const FETCH_ERROR: Record<string, string> = {
  no_key: "Models could not be read: add the key first.",
  network: "Models could not be read: the server did not answer.",
  host_mismatch: "Models could not be read: the key is saved for a different host.",
};

const fetchErrorText = (code: string): string =>
  FETCH_ERROR[code] ?? `Models could not be read (${code}).`;

/** "N models detected, X read images, Y read video" from the model index; null before any fetch. */
export function detectionText(models: ModelView[] | undefined): string | null {
  if (!models || models.length === 0) return null;
  const image = models.filter((m) => m.image).length;
  const video = models.filter((m) => m.video).length;
  return `${models.length} models detected, ${image} read images, ${video} read video.`;
}

interface RowProps {
  p: ProviderView;
  /** The provider's indexed models, once listed. */
  indexed?: ModelView[];
  /** Code of the last failed model fetch. */
  fetchError?: string;
  probe?: ProbeResult;
  canUp: boolean;
  canDown: boolean;
  onMove: (dir: -1 | 1) => void;
  reload: () => void;
}

function Row({ p, indexed, fetchError, probe, canUp, canDown, onMove, reload }: RowProps) {
  const [open, setOpen] = useState(false);
  const [url, setUrl] = useState(p.base_url);
  const [model, setModel] = useState(p.model);
  useEffect(() => setUrl(p.base_url), [p.base_url]);
  useEffect(() => setModel(p.model), [p.model]);
  // The saved list as text: a reload hands over a new array with the same models, which must not
  // overwrite what is being typed.
  const savedExtra = p.models.join(", ");
  const [extra, setExtra] = useState(savedExtra);
  useEffect(() => setExtra(savedExtra), [savedExtra]);
  const [dialog, setDialog] = useState<"add" | "replace" | null>(null);
  const [err, setErr] = useState<string | null>(null);
  const [index, setIndex] = useState<ProviderModels[]>([]);
  const [fetchErrors, setFetchErrors] = useState<Record<string, string>>({});

  const reload = useCallback(() => {
    api.listProviders().then(
      (l) => {
        setList(l);
        setErr(null);
      },
      (e) => setErr(errorText(e)),
    );
    api
      .listModels()
      .then((m) => setIndex(m.providers))
      .catch((e: unknown) => console.warn("list_models failed", e));
  }, []);
  useEffect(reload, [reload]);
  // Detection runs in the background: a changed index reloads, a failed fetch names its code.
  useEffect(() => {
    const un = api.onSettingsChanged((p) => {
      if (p.section !== "models" && p.section !== "providers") return;
      if (p.section === "models") {
        setFetchErrors((prev) => {
          if (p.provider && p.error) return { ...prev, [p.provider]: p.error };
          return p.provider ? prev : {};
        });
      }
      reload();
    });
    return () => {
      un.then((f) => f());
    };
  }, [reload]);
| null>(null);
  const [busy, setBusy] = useState(false);
  const [note, setNote] = useState<string | null>(null);
  const hostChanged = hostOf(url) !== hostOf(p.base_url);

  const refresh = async () => {
    setBusy(true);
    setNote(null);
    try {
      const v = await api.refreshProviderModels(p.id);
      setErr(null);
      setNote(`${v.models.length + (v.model ? 1 : 0)} models`);
      reload();
    } catch (e) {
      setErr(errorText(e));
    } finally {
      setBusy(false);
    }
  };

  const run = async (f: () => Promise<unknown>) => {
    try {
      await f();
      setErr(null);
      reload();
    } catch (e) {
      setErr(errorText(e));
    }
  };

  const ok = p.key_required ? !!p.key : !!probe?.reachable;
  const detected = !p.key_required && probe?.reachable ? probe.models[0] : undefined;
  const shownModel = p.model || detected;

  const body = (open || err || fetchError) && (
    <>
      {open && (
        <div className="pv-form">
          <label className="pv-field">
            Base URL
            <input className="s-input" value={url} onChange={(e) => setUrl(e.target.value)} />
          </label>
          {hostChanged && p.key && (
            <p className="pv-warn" role="alert">
              Changing the host deletes the stored key for this provider when you save.
            </p>
          )}
          <label className="pv-field">
            Model
            <input className="s-input" value={model} onChange={(e) => setModel(e.target.value)} />
          </label>
          <label className="pv-field">
            Extra models
            <input
              className="s-input"
              value={extra}
              placeholder="comma-separated"
              onChange={(e) => setExtra(e.target.value)}
            />
          </label>
          <div className="pv-actions">
            <button
              type="button"
              className="btn pri"
              aria-label={`Save options for ${p.title}`}
              onClick={() =>
                run(() =>
                  api.setProvider(p.id, {
                    baseUrl: url,
                    model,
                    models: extra
                      .split(",")
                      .map((m) => m.trim())
                      .filter(Boolean),
                  }),
                )
              }
            >
              Save options
            </button>
            <button
              type="button"
              className="btn"
              aria-label={`Move ${p.title} up`}
              disabled={!canUp}
              onClick={() => onMove(-1)}
            >
              ↑
            </button>
            <button
              type="button"
              className="btn"
              aria-label={`Move ${p.title} down`}
              disabled={!canDown}
              onClick={() => onMove(1)}
            >
              ↓
            </button>
            <span className="s-help">Fallback order</span>
          </div>
          <div className="pv-actions">
            <button
              type="button"
              className="btn"
              aria-label={`Refresh models for ${p.title}`}
              disabled={busy}
              onClick={refresh}
            >
              {busy ? "Refreshing…" : "Refresh models"}
            </button>
            {note && (
              <span className="s-help" role="status">
                {note}
              </span>
            )}
            <span className="s-help">
              Extra models is the Ctrl+T shortlist; it is refreshed automatically when models are
              detected.
            </span>
          </div>
        </div>
      )}
      {fetchError && (
        <p className="s-help" role="status">
          {fetchErrorText(fetchError)}
        </p>
      )}
      {err && (
        <p className="s-error" role="alert">
          {err}
        </p>
      )}
    </>
  );

  return (
    <>
      <SettingRow
        label={p.title}
        description={[describe(p), detectionText(indexed)].filter(Boolean).join(" ")}
        value={
          <>
            {shownModel && <span className="s-mono">{shownModel}</span>}
            <StatusPill ok={ok}>{statusText(p, probe)}</StatusPill>
          </>
        }
        body={body}
      >
        {p.key_required && !p.key && (
          <button
            type="button"
            className="btn"
            aria-label={`Add key for ${p.title}`}
            onClick={() => setDialog("add")}
          >
            Add key
          </button>
        )}
        <button
          type="button"
          className="btn"
          aria-label={`Options for ${p.title}`}
          aria-expanded={open}
          onClick={() => setOpen(!open)}
        >
          Options
        </button>
        <OnOff
          checked={p.enabled}
          label={`Enable ${p.title}`}
          onChange={(v) => void run(() => api.setProvider(p.id, { enabled: v }))}
        />
      </SettingRow>
      {p.key && (
        <MaskedKey
          // A replaced key (new added_at) or host starts without the old Test result.
          key={`${p.key.host}@${p.key.added_at}`}
          title={p.title}
          info={p.key}
          onReplace={() => setDialog("replace")}
          onDeleted={reload}
        />
      )}
      {dialog && (
        <AddKeyDialog
          providerName={p.title}
          host={hostOf(p.base_url)}
          keyless={!p.key_required}
          mode={dialog}
          onCancel={() => setDialog(null)}
          onSave={async (value, acknowledged) => {
            await api.setSecret(p.key?.name ?? secretName(p), value, acknowledged);
            setDialog(null);
            reload();
            void refresh();
          }}
        />
      )}
    </>
  );
}

/** AI providers page: grouped list, key metadata, probe, fallback order. */
export function Providers() {
  const [list, setList] = useState<ProviderView[]>([]);
  const [probes, setProbes] = useState<Record<string, ProbeResult>>({});
  const [err, setErr] = useState<string | null>(null);

  const reload = useCallback(() => {
    api.listProviders().then(
      (l) => {
        setList(l);
        setErr(null);
      },
      (e) => setErr(errorText(e)),
    );
  }, []);
  useEffect(reload, [reload]);

  const probe = async () => {
    try {
      const r = await api.probeProviders();
      setProbes(Object.fromEntries(r.map((x) => [x.id, x])));
      setErr(null);
    } catch (e) {
      setErr(errorText(e));
    }
  };

  const move = async (i: number, dir: -1 | 1) => {
    const g = list[i]?.group;
    let j = i + dir;
    while (list[j] && list[j]?.group !== g) j += dir;
    if (!list[j]) return;
    const ids = list.map((p) => p.id);
    const [id] = ids.splice(i, 1);
    if (id === undefined) return;
    ids.splice(j, 0, id);
    try {
      await api.setProviderOrder(ids);
      reload();
    } catch (e) {
      setErr(errorText(e));
    }
  };

  return (
    <>
      <PageHeader icon="providers" title="AI providers">
        Choose where answers come from. Keys stay in Windows Credential Manager.
      </PageHeader>
      {err && (
        <p className="s-error" role="alert">
          {err}
        </p>
      )}
      <Section title="Detection">
        <SettingRow
          label="Detect local servers"
          description="Checks which of the local providers are running on this computer."
        >
          <button type="button" className="btn pri" onClick={probe}>
            Probe local servers
          </button>
        </SettingRow>
      </Section>
      {GROUPS.map(([g, label]) =>
        list.some((p) => p.group === g) ? (
          <Section key={g} title={label}>
            {list.map((p, i) =>
              p.group === g ? (
                <Row
                  key={p.id}
                  p={p}
                  indexed={index.find((x) => x.id === p.id)?.models}
                  fetchError={fetchErrors[p.id]}
                  probe={probes[p.id]}
                  canUp={list.slice(0, i).some((x) => x.group === g)}
                  canDown={list.slice(i + 1).some((x) => x.group === g)}
                  onMove={(d) => move(i, d)}
                  reload={reload}
                />
              ) : null,
            )}
          </Section>
        ) : null,
      )}
    </>
  );
}
