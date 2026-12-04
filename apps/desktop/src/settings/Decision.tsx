import { useCallback, useEffect, useState } from "react";
import { AddKeyDialog } from "./AddKeyDialog";
import * as api from "./api";
import { keyHelp, StatusPill } from "./MaskedKey";
import { OnOff } from "./OnOff";
import { SettingRow } from "./Row";
import { PageHeader, Section } from "./Section";
import { type EnginePatch, type EngineProbe, type EngineView, errorText } from "./types";
import "./providers.css";

const STATUS: Record<EngineProbe["status"], string> = {
  reachable: "Reachable",
  not_running: "Not running",
  no_key: "No key",
  no_provider: "No provider",
};

/** What each engine does, shown under the engine name. */
const ABOUT: Record<string, string> = {
  llm: "Uses your Query provider (AI providers page). Receives file names only.",
  laya: "Runs locally: start laya-serve from the Laya package (see the docs page for setup), then point this at it. Default http://localhost:8000.",
  custom:
    "Any server that implements /v1/systemone. Set its URL, then optionally add a key (sent only to that host).",
};

/** Secret name for an engine key: engine.<id>@<host> (Rust re-validates). */
const secretName = (e: EngineView) => `engine.${e.id}@${e.key_host ?? ""}`;

function statusText(e: EngineView, probe?: EngineProbe): string {
  if (e.needs_key && !e.key_present) return STATUS.no_key;
  if (!probe) return e.enabled ? "Checking…" : "Off";
  return STATUS[probe.status];
}

interface RowProps {
  e: EngineView;
  probe?: EngineProbe;
  apply: (id: string, patch: EnginePatch) => Promise<void>;
  reload: () => void;
}

function Row({ e, probe, apply, reload }: RowProps) {
  const [url, setUrl] = useState(e.base_url);
  useEffect(() => setUrl(e.base_url), [e.base_url]);
  const [dialog, setDialog] = useState(false);
  const hasUrl = e.id !== "llm";
  const canKey = hasUrl && !!e.key_host;

  return (
    <>
      <SettingRow
        label={e.title}
        description={ABOUT[e.id]}
        value={<StatusPill ok={probe?.status === "reachable"}>{statusText(e, probe)}</StatusPill>}
      >
        {canKey && !e.key_present && (
          <button
            type="button"
            className="btn"
            aria-label={`Add key for ${e.title}`}
            onClick={() => setDialog(true)}
          >
            Add key
          </button>
        )}
        <OnOff
          checked={e.enabled}
          label={`Enable ${e.title}`}
          onChange={(v) => void apply(e.id, { enabled: v })}
        />
      </SettingRow>
      {hasUrl && (
        <SettingRow label={`${e.title} base URL`}>
          <input
            className="s-input s-mono"
            aria-label={`${e.title} base URL`}
            value={url}
            onChange={(ev) => setUrl(ev.target.value)}
          />
          {url !== e.base_url && (
            <button
              type="button"
              className="btn pri"
              aria-label={`Save ${e.title} URL`}
              onClick={() => apply(e.id, { baseUrl: url })}
            >
              Save URL
            </button>
          )}
        </SettingRow>
      )}
      {e.key_present && (
        <SettingRow
          label="API key"
          value={<span className="s-mono">{`Key stored for ${e.key_host}`}</span>}
          description={keyHelp(e.key_host ?? "")}
        >
          <button
            type="button"
            className="btn"
            aria-label={`Replace key for ${e.title}`}
            onClick={() => setDialog(true)}
          >
            Replace key
          </button>
          <button
            type="button"
            className="btn danger"
            aria-label={`Remove key for ${e.title}`}
            onClick={() => api.deleteSecret(secretName(e)).then(reload, () => undefined)}
          >
            Remove key
          </button>
        </SettingRow>
      )}
      {dialog && (
        <AddKeyDialog
          providerName={e.title}
          host={e.key_host ?? ""}
          keyless={false}
          mode={e.key_present ? "replace" : "add"}
          onCancel={() => setDialog(false)}
          onSave={async (value, acknowledged) => {
            await api.setSecret(secretName(e), value, acknowledged);
            setDialog(false);
            reload();
          }}
        />
      )}
    </>
  );
}

/** Decision engine page: the offline parser plus opt-in engines for ambiguous requests. */
export function Decision() {
  const [list, setList] = useState<EngineView[]>([]);
  const [probes, setProbes] = useState<Record<string, EngineProbe>>({});
  const [err, setErr] = useState<string | null>(null);
  const [cand, setCand] = useState("");
  const [thr, setThr] = useState("");

  const sync = useCallback((l: EngineView[]) => {
    setList(l);
    setCand(String(l[0]?.candidates ?? ""));
    setThr(String(l[0]?.threshold ?? ""));
  }, []);
  const reload = useCallback(() => {
    api.listEngines().then(sync, (e) => setErr(errorText(e)));
    api.probeDecisionEngines().then(
      (r) => setProbes(Object.fromEntries(r.map((x) => [x.id, x]))),
      (e) => setErr(errorText(e)),
    );
  }, [sync]);
  useEffect(reload, [reload]);

  const apply = async (id: string, patch: EnginePatch) => {
    try {
      sync(await api.setEngine(id, patch));
      setErr(null);
      api.probeDecisionEngines().then(
        (r) => setProbes(Object.fromEntries(r.map((x) => [x.id, x]))),
        () => undefined,
      );
    } catch (e) {
      setErr(errorText(e));
    }
  };

  return (
    <>
      <PageHeader icon="engine" title="Decision engine">
        The built-in parser always runs, offline. Engines are only asked about ambiguous requests,
        and receive file names and parent folders only, never file contents or keys.
      </PageHeader>
      {err && (
        <p className="s-error" role="alert">
          {err}
        </p>
      )}
      <Section title="Engines">
        <SettingRow
          label="Built-in parser"
          description="Always runs, offline. Engines are only asked when it cannot decide."
          value={<StatusPill ok>Always on</StatusPill>}
        >
          <OnOff checked label="Enable Built-in parser" disabled onChange={() => undefined} />
        </SettingRow>
        {[...list]
          .sort((a, b) => a.order - b.order)
          .map((e) => (
            <Row key={e.id} e={e} probe={probes[e.id]} apply={apply} reload={reload} />
          ))}
      </Section>
      <Section title="Limits">
        <SettingRow
          label="Candidates"
          description="How many matches an engine is asked to rank, 1 to 8."
        >
          <input
            className="s-input"
            aria-label="Candidates (1 to 8)"
            value={cand}
            inputMode="numeric"
            onChange={(ev) => setCand(ev.target.value)}
          />
        </SettingRow>
        <SettingRow
          label="Threshold"
          description="The lowest engine score that counts as a match, 0 to 1."
        >
          <input
            className="s-input"
            aria-label="Threshold (0 to 1)"
            value={thr}
            inputMode="decimal"
            onChange={(ev) => setThr(ev.target.value)}
          />
        </SettingRow>
        <SettingRow label="Apply limits" description="Saves both values.">
          <button
            type="button"
            className="btn pri"
            onClick={() => apply("laya", { candidates: Number(cand), threshold: Number(thr) })}
          >
            Save limits
          </button>
        </SettingRow>
      </Section>
    </>
  );
}
