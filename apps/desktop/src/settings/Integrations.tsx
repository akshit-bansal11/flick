import { useCallback, useEffect, useId, useState } from "react";
import { AddKeyDialog } from "./AddKeyDialog";
import * as api from "./api";
import { ConfirmRemove } from "./ConfirmRemove";
import { OnOff } from "./OnOff";
import { SettingRow } from "./Row";
import { PageHeader, Section } from "./Section";
import {
  errorText,
  type IntegrationPatch,
  type IntegrationsView,
  type IntegrationTarget,
} from "./types";
import "./features.css";

const NOTION_HOST = "api.notion.com";
const YOUTUBE_HOST = "www.googleapis.com";

interface Pending {
  title: string;
  host: string;
  name: string;
  replace: boolean;
}

/** Saves a patch; true when it was saved, false when the error is now shown. */
type Apply = (target: IntegrationTarget, patch: IntegrationPatch) => Promise<boolean>;

interface FieldProps {
  label: string;
  value: string;
  save: (v: string) => void;
  help?: string;
  /** A path or other literal value: shown in the monospace face. */
  mono?: boolean;
  placeholder?: string;
}

/** Labelled text field with its own Save button, shown only once the value differs. */
function Field({ label, value, save, help, mono, placeholder }: FieldProps) {
  const id = useId();
  const [v, setV] = useState(value);
  useEffect(() => setV(value), [value]);
  return (
    <div className="f-field">
      <label htmlFor={id}>{label}</label>
      <div className="s-add">
        <input
          id={id}
          className={mono ? "s-input s-mono" : "s-input"}
          value={v}
          placeholder={placeholder}
          onChange={(ev) => setV(ev.target.value)}
        />
        {v !== value && (
          <button
            type="button"
            className="btn"
            aria-label={`Save ${label.toLowerCase()}`}
            onClick={() => save(v)}
          >
            Save
          </button>
        )}
      </div>
      {help && <p className="sr-desc">{help}</p>}
    </div>
  );
}

/** A muted literal (path or host) in the monospace face; nothing when empty. */
const mono = (text: string) => (text ? <span className="s-mono s-muted">{text}</span> : undefined);

/** "Stored for host" status, shown once a secret exists. */
const stored = (present: boolean, host: string) =>
  present ? (
    <span className="s-muted">
      Stored for <span className="s-mono">{host}</span>
    </span>
  ) : undefined;

interface KeyButtonsProps {
  title: string;
  present: boolean;
  onAdd: () => void;
  onDelete: () => void;
}

/** Add or replace, plus remove when a key is stored. Buttons only; the row shows the status. */
function KeyButtons({ title, present, onAdd, onDelete }: KeyButtonsProps) {
  return (
    <>
      <button
        type="button"
        className="btn"
        aria-label={`${present ? "Replace" : "Add"} key for ${title}`}
        onClick={onAdd}
      >
        {present ? "Replace key" : "Add key"}
      </button>
      {present && <ConfirmRemove what={`key for ${title}`} text="Remove" onConfirm={onDelete} />}
    </>
  );
}

/** Runs test_capture_target and shows the outcome next to the button. */
function TestButton({ id, label, name }: { id: string; label: string; name: string }) {
  const [res, setRes] = useState<{ ok: boolean; text: string } | null>(null);
  const [busy, setBusy] = useState(false);
  const run = async () => {
    setBusy(true);
    try {
      setRes({ ok: true, text: (await api.testCaptureTarget(id)).message });
    } catch (e) {
      setRes({ ok: false, text: errorText(e) });
    } finally {
      setBusy(false);
    }
  };
  return (
    <>
      <button
        type="button"
        className="btn"
        aria-label={`${label} ${name}`}
        disabled={busy}
        onClick={run}
      >
        {label}
      </button>
      {res && (
        <span className={res.ok ? "s-muted" : "s-error"} role={res.ok ? "status" : "alert"}>
          {res.text}
        </span>
      )}
    </>
  );
}

function Spotify({ v, apply }: { v: IntegrationsView["spotify"]; apply: Apply }) {
  const [connected, setConnected] = useState(v.connected);
  const [name, setName] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const [err, setErr] = useState<string | null>(null);
  useEffect(() => setConnected(v.connected), [v.connected]);
  useEffect(() => {
    const un = api.onSpotifyState((s) => {
      setConnected(s.connected);
      setName(s.name);
    });
    return () => {
      un.then((f) => f());
    };
  }, []);
  const connect = async () => {
    setBusy(true);
    setErr(null);
    try {
      const s = await api.connectSpotify();
      setConnected(s.connected);
      setName(s.name);
    } catch (e) {
      setErr(
        typeof e === "object" && e !== null && "code" in e && e.code === "port_busy"
          ? `Port ${portOf(v.redirect_uri)} is in use — close the app using it and retry`
          : errorText(e),
      );
    } finally {
      setBusy(false);
    }
  };
  const disconnect = () =>
    api.disconnectSpotify().then(
      () => setName(null),
      (e) => setErr(errorText(e)),
    );
  return (
    <SettingRow
      label="Spotify"
      value={
        connected ? (
          <span className="s-muted">{name ? `Connected as ${name}` : "Connected"}</span>
        ) : undefined
      }
      description="Playing, queueing and moving playback need Spotify Premium."
      body={
        <>
          <ol className="sr-desc">
            <li>Open the Spotify developer dashboard and create an app.</li>
            <li>
              Add this redirect URI: <code className="s-mono">{v.redirect_uri}</code>
            </li>
            <li>Copy the app's Client ID and paste it below.</li>
          </ol>
          <Field
            label="Spotify Client ID"
            value={v.client_id}
            mono
            save={(x) => apply("spotify", { clientId: x })}
          />
          {err && (
            <p className="s-error" role="alert">
              {err}
            </p>
          )}
        </>
      }
    >
      {connected ? (
        <button type="button" className="btn" aria-label="Disconnect Spotify" onClick={disconnect}>
          Disconnect
        </button>
      ) : (
        <button
          type="button"
          className="btn pri"
          aria-label={busy ? undefined : "Connect Spotify"}
          disabled={!v.client_id || busy}
          onClick={connect}
        >
          {busy ? "Waiting for the browser…" : "Connect"}
        </button>
      )}
    </SettingRow>
  );
}

function portOf(uri: string): string {
  return new URL(uri).port;
}

/** Settings page for integrations. Every one is optional and uses your own credentials. */
export function Integrations() {
  const [v, setV] = useState<IntegrationsView | null>(null);
  const [err, setErr] = useState<string | null>(null);
  const [dialog, setDialog] = useState<Pending | null>(null);
  const [hook, setHook] = useState({ name: "", host: "" });
  // Bumped when a key or URL is saved or removed, so Test results from before are dropped.
  const [keyRev, setKeyRev] = useState(0);

  const reload = useCallback(() => {
    api.getIntegrations().then(setV, (e) => setErr(errorText(e)));
  }, []);
  useEffect(reload, [reload]);

  const apply: Apply = async (target, patch) => {
    try {
      setV(await api.setIntegration(target, patch));
      setErr(null);
      return true;
    } catch (e) {
      setErr(errorText(e));
      return false;
    }
  };
  const del = (name: string) =>
    api.deleteSecret(name).then(
      () => {
        setKeyRev((r) => r + 1);
        reload();
      },
      (e) => setErr(errorText(e)),
    );

  if (!v) {
    return (
      <>
        <PageHeader icon="integrations" title="Integrations" />
        <Section title="Integrations">
          <p className="sr" role={err ? "alert" : "status"}>
            {err ?? "Loading…"}
          </p>
        </Section>
      </>
    );
  }
  const notion = `integration.notion@${NOTION_HOST}`;
  const youtube = `integration.youtube@${YOUTUBE_HOST}`;
  const hookName = (name: string, host: string) => `integration.webhook.${name}@${host}`;

  return (
    <>
      <PageHeader icon="integrations" title="Integrations">
        Nothing here is required. Each integration uses your own account and credentials, which are
        stored in Windows Credential Manager and sent only to their own host.
      </PageHeader>
      {err && (
        <p className="s-error" role="alert">
          {err}
        </p>
      )}

      <Section title="Media">
        <Spotify v={v.spotify} apply={apply} />
        <SettingRow
          label="YouTube"
          value={stored(v.youtube_key_present, YOUTUBE_HOST)}
          description="Optional. Add your own YouTube API key, then switch on the API."
        >
          <KeyButtons
            title="YouTube"
            present={v.youtube_key_present}
            onAdd={() =>
              setDialog({
                title: "YouTube",
                host: YOUTUBE_HOST,
                name: youtube,
                replace: v.youtube_key_present,
              })
            }
            onDelete={() => del(youtube)}
          />
          <OnOff
            checked={v.youtube_use_api}
            label="Use the YouTube API"
            onChange={(on) => void apply("youtube", { enabled: on })}
          />
        </SettingRow>
      </Section>

      <Section title="Quick capture">
        <SettingRow
          label="Obsidian"
          value={mono(v.obsidian_vault)}
          description="Append notes to your vault's daily note."
          body={
            <div className="s-roots">
              <Field
                label="Vault folder"
                value={v.obsidian_vault}
                mono
                save={(x) => apply("obsidian", { vault: x })}
                help="An existing folder on this PC."
              />
              <Field
                label="Daily note folder"
                value={v.obsidian_daily_folder}
                mono
                save={(x) => apply("obsidian", { dailyFolder: x })}
                help="Relative to the vault. Leave empty for the vault root."
              />
              <Field
                label="Daily note format"
                value={v.obsidian_daily_format}
                mono
                save={(x) => apply("obsidian", { dailyFormat: x })}
              />
            </div>
          }
        >
          {v.obsidian_vault && (
            <TestButton
              key={`${v.obsidian_vault}|${v.obsidian_daily_folder}|${v.obsidian_daily_format}`}
              id="obsidian"
              label="Test"
              name="Obsidian"
            />
          )}
        </SettingRow>
        <SettingRow
          label="Markdown file"
          value={mono(v.markdown_file)}
          description="Append notes to one Markdown file."
          body={
            <div className="s-roots">
              <Field
                label="File path"
                value={v.markdown_file}
                mono
                save={(x) => apply("markdown", { file: x })}
                help="Notes are appended here. The file's folder must exist."
              />
            </div>
          }
        >
          {v.markdown_file && (
            <TestButton key={v.markdown_file} id="markdown" label="Test" name="Markdown file" />
          )}
        </SettingRow>
        <SettingRow
          label="Notion"
          value={stored(v.notion_token_present, NOTION_HOST)}
          description="Add notes to a Notion database with your own integration token."
          body={
            <div className="s-roots">
              <Field
                label="Notion database ID"
                value={v.notion_database_id}
                mono
                save={(x) => apply("notion", { databaseId: x })}
              />
            </div>
          }
        >
          <KeyButtons
            title="Notion"
            present={v.notion_token_present}
            onAdd={() =>
              setDialog({
                title: "Notion",
                host: NOTION_HOST,
                name: notion,
                replace: v.notion_token_present,
              })
            }
            onDelete={() => del(notion)}
          />
          {v.notion_token_present && v.notion_database_id && (
            <TestButton
              key={`${v.notion_database_id}#${keyRev}`}
              id="notion"
              label="Test"
              name="Notion"
            />
          )}
        </SettingRow>
      </Section>

      <Section
        title="Webhooks"
        description="The webhook URL is a secret, so it is stored like a key. Enter the host first, then add the URL. Send test posts one test message to it."
      >
        {v.webhooks.map((w) => (
          <SettingRow
            key={w.name}
            label={w.name}
            value={mono(w.host)}
            description={w.url_present ? "URL stored." : "No URL yet."}
          >
            <button
              type="button"
              className="btn"
              aria-label={`${w.url_present ? "Replace" : "Add"} URL for ${w.name}`}
              onClick={() =>
                setDialog({
                  title: `webhook ${w.name}`,
                  host: w.host,
                  name: hookName(w.name, w.host),
                  replace: w.url_present,
                })
              }
            >
              {w.url_present ? "Replace URL" : "Add URL"}
            </button>
            {w.url_present && w.enabled && (
              <TestButton
                key={`${w.host}#${keyRev}`}
                id={`webhook.${w.name}`}
                label="Send test"
                name={w.name}
              />
            )}
            <ConfirmRemove
              what={`webhook ${w.name}`}
              text="Remove"
              onConfirm={() => apply("webhook", { name: w.name, remove: true })}
            />
            <OnOff
              checked={w.enabled}
              label={`Enable webhook ${w.name}`}
              onChange={(on) => void apply("webhook", { name: w.name, enabled: on })}
            />
          </SettingRow>
        ))}
        <SettingRow
          label="Add a webhook"
          description="Give it a name and the host it posts to."
          body={
            <div className="s-roots">
              <div className="f-field">
                <label htmlFor="hook-name">Webhook name</label>
                <input
                  id="hook-name"
                  className="s-input"
                  value={hook.name}
                  onChange={(ev) => setHook({ ...hook, name: ev.target.value })}
                />
              </div>
              <div className="f-field">
                <label htmlFor="hook-host">Webhook host</label>
                <input
                  id="hook-host"
                  className="s-input s-mono"
                  value={hook.host}
                  placeholder="hooks.example.com"
                  onChange={(ev) => setHook({ ...hook, host: ev.target.value })}
                />
              </div>
              <div className="s-add">
                <button
                  type="button"
                  className="btn pri"
                  disabled={!hook.name.trim() || !hook.host.trim()}
                  onClick={async () => {
                    const name = hook.name.trim();
                    // The same name with another host would move that webhook and delete its URL.
                    if (v.webhooks.some((w) => w.name === name)) {
                      setErr(
                        `A webhook named ${name} exists. Remove it first or pick another name.`,
                      );
                    } else if (await apply("webhook", { name, host: hook.host.trim() })) {
                      setHook({ name: "", host: "" });
                    }
                  }}
                >
                  Add webhook
                </button>
              </div>
            </div>
          }
        />
      </Section>

      {dialog && (
        <AddKeyDialog
          providerName={dialog.title}
          host={dialog.host}
          keyless={false}
          mode={dialog.replace ? "replace" : "add"}
          onCancel={() => setDialog(null)}
          onSave={async (value, acknowledged) => {
            await api.setSecret(dialog.name, value, acknowledged);
            setDialog(null);
            setKeyRev((r) => r + 1);
            reload();
          }}
        />
      )}
    </>
  );
}
