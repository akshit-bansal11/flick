import { useState } from "react";
import { displayCombo, validateCombo } from "../firstrun/hotkeyRules";
import { Keycaps } from "../Keycaps";
import { capsOf } from "../shortcuts";
import * as api from "./api";
import { HotkeyField } from "./HotkeyField";
import { OnOff } from "./OnOff";
import { SettingRow } from "./Row";
import { PageHeader, Section } from "./Section";
import { errorText, type GeneralPatch, type SettingsView } from "./types";
import { UpdateRow } from "./Updates";
import { useSwapFocus } from "./useSwapFocus";

interface Props {
  settings: SettingsView;
  onChange: (s: SettingsView) => void;
  onTour?: () => void;
}

const DRIVE_RE = /^[A-Za-z]:\\?$/;
const sameDrive = (a: string, b: string) =>
  DRIVE_RE.test(a) && a.charAt(0).toUpperCase() === b.charAt(0).toUpperCase();

export function General({ settings, onChange, onTour }: Props) {
  const [errors, setErrors] = useState<Record<string, string | null>>({});
  const [rootInput, setRootInput] = useState("");
  const [skipInput, setSkipInput] = useState("");
  const [editing, setEditing] = useState<"skip" | "roots" | null>(null);
  const [confirming, setConfirming] = useState(false);
  const swap = useSwapFocus(confirming);
  const [cleared, setCleared] = useState(false);
  const [reindexing, setReindexing] = useState(false);
  // reindex only starts the rebuild; Rust runs it in the background and reports no progress.
  const [reindexStarted, setReindexStarted] = useState(false);

  const setError = (k: string, e: unknown) =>
    setErrors((p) => ({ ...p, [k]: e ? errorText(e) : null }));

  const run = async (k: string, p: Promise<SettingsView>): Promise<boolean> => {
    try {
      onChange(await p);
      setError(k, null);
      return true;
    } catch (e) {
      setError(k, e);
      return false;
    }
  };
  const patch = (k: string, g: GeneralPatch) => run(k, api.setGeneral(g));

  const onCombo = (c: string) => {
    const bad = validateCombo(c, settings.hotkeyExplain);
    if (bad) return setError("hotkey", bad);
    void patch("hotkey", { hotkeyLauncher: c });
  };

  const addRoot = async () => {
    const path = rootInput.trim();
    if (!path || settings.extraRoots.includes(path)) return;
    if (await run("roots", api.setRoots([...settings.extraRoots, path]))) setRootInput("");
  };

  const toggleDrives = async (on: boolean) => {
    onChange({ ...settings, includeDrives: on });
    if (!(await run("drives", api.setIncludeDrives(on)))) onChange(settings);
  };

  const editSkip = async (k: string, next: string[]): Promise<boolean> => {
    onChange({ ...settings, programSkip: next });
    const ok = await run(k, api.setProgramSkip(next));
    if (!ok) onChange(settings);
    return ok;
  };

  const addSkip = async () => {
    const entry = skipInput.trim();
    if (!entry || settings.programSkip.includes(entry)) return;
    if (await editSkip("skip", [...settings.programSkip, entry])) setSkipInput("");
  };

  const clear = async () => {
    try {
      await api.clearHistory("all");
      setError("history", null);
      setCleared(true);
    } catch (e) {
      setError("history", e);
    }
    swap.arm();
    setConfirming(false);
  };

  const reindex = async () => {
    setReindexing(true);
    setReindexStarted(false);
    try {
      await api.reindex("apps");
      if (settings.findEnabled) await api.reindex("files");
      setError("reindex", null);
      setReindexStarted(true);
    } catch (e) {
      setError("reindex", e);
    }
    setReindexing(false);
  };

  const fail = (k: string) =>
    errors[k] && (
      <div className="s-error" role="alert">
        {errors[k]}
      </div>
    );
  /** Focus the next remove button (or the add input) before this row unmounts. */
  const focusAfterRemove = (btn: HTMLButtonElement) => {
    const box = btn.closest(".s-roots");
    const all = [...(box?.querySelectorAll<HTMLButtonElement>("ul button") ?? [])];
    const next = all[all.indexOf(btn) + 1] ?? box?.querySelector<HTMLInputElement>("input");
    next?.focus();
  };
  const toggleEdit = (k: "skip" | "roots") => setEditing(editing === k ? null : k);
  const skipFolders = settings.programSkip.filter((s) => !DRIVE_RE.test(s));
  const folderValue = (k: "skip" | "roots", list: string[]) => {
    if (editing === k) return null;
    return list.length ? (
      <span className="s-mono">{list.join("  ")}</span>
    ) : (
      <span className="s-muted">None</span>
    );
  };
  const programsNote = `${settings.programsCount} found.${settings.programsCapped ? " A drive hit its limit, so some programs are missing." : ""}`;
  const programsHelp = `Scans every fixed and removable drive for exe, msi, apk and other installers. Network and optical drives are never touched. ${programsNote}`;

  return (
    <>
      <PageHeader icon="general" title="General">
        The launcher hotkey, startup, and where Find looks.
      </PageHeader>

      <Section title="Launcher">
        <SettingRow
          label="Hotkey"
          description="Opens the launcher from anywhere. Press Change, then the new keys."
          value={<Keycaps caps={capsOf(displayCombo(settings.hotkeyLauncher))} />}
          body={fail("hotkey")}
        >
          <HotkeyField label="Launcher hotkey" onCombo={onCombo} />
        </SettingRow>
      </Section>

      <Section title="Startup">
        <SettingRow
          label="Launch at startup"
          description="Starts the launcher in the background when you sign in to Windows."
          body={fail("startup")}
        >
          <OnOff
            label="Launch at startup"
            checked={settings.launchAtStartup}
            onChange={(on) => void patch("startup", { launchAtStartup: on })}
          />
        </SettingRow>
      </Section>

      <Section title="Updates">
        <UpdateRow />
        <SettingRow
          label="Check for updates daily"
          description="Asks GitHub whether a newer release exists. Nothing else is sent, and nothing installs without a click."
          body={fail("updates")}
        >
          <OnOff
            label="Check for updates daily"
            checked={settings.checkUpdates}
            onChange={(on) => void patch("updates", { checkUpdates: on })}
          />
        </SettingRow>
      </Section>

      <Section title="Where Find looks">
        <SettingRow
          label="Index all drives"
          description="Fixed, non-system drives. System folders like Windows and Program Files are skipped."
          body={fail("drives")}
        >
          <OnOff
            label="Index all drives"
            checked={settings.includeDrives}
            onChange={(on) => void toggleDrives(on)}
          />
        </SettingRow>
        <SettingRow
          label="Find programs on all drives"
          description={programsHelp}
          body={fail("programs")}
        >
          <OnOff
            label="Find programs on all drives"
            checked={settings.scanPrograms}
            onChange={(on) => void patch("programs", { scanPrograms: on })}
          />
        </SettingRow>
        <SettingRow
          label="Drives"
          description="Untick a drive and the program scan skips it. Needs program scanning on."
          body={
            <>
              <ul className="s-list">
                {settings.drives.map((d) => (
                  <li key={d.root} className="s-list-item">
                    <label className="s-path">
                      <input
                        type="checkbox"
                        disabled={!settings.scanPrograms}
                        checked={!settings.programSkip.some((s) => sameDrive(s, d.root))}
                        onChange={(e) =>
                          void editSkip(
                            "skipDrives",
                            e.target.checked
                              ? settings.programSkip.filter((s) => !sameDrive(s, d.root))
                              : [...settings.programSkip, d.root],
                          )
                        }
                      />{" "}
                      {d.root} · {d.kind}
                      {d.present ? "" : " (not connected)"}
                    </label>
                  </li>
                ))}
              </ul>
              {fail("skipDrives")}
            </>
          }
        />
        <SettingRow
          label="Excluded folders"
          description="Folders the program scan never looks inside."
          value={folderValue("skip", skipFolders)}
          body={
            <>
              {editing === "skip" && (
                <div className="s-roots">
                  <ul className="s-list">
                    {skipFolders.map((s) => (
                      <li key={s} className="s-list-item">
                        <span className="s-path">{s}</span>
                        <button
                          type="button"
                          className="btn"
                          aria-label={`Remove ${s}`}
                          disabled={!settings.scanPrograms}
                          onClick={(ev) => {
                            focusAfterRemove(ev.currentTarget);
                            void editSkip(
                              "skip",
                              settings.programSkip.filter((x) => x !== s),
                            );
                          }}
                        >
                          Remove
                        </button>
                      </li>
                    ))}
                  </ul>
                  <div className="s-add">
                    <input
                      className="s-input s-mono"
                      aria-label="Exclude"
                      placeholder="D:\Games"
                      disabled={!settings.scanPrograms}
                      value={skipInput}
                      onChange={(e) => setSkipInput(e.target.value)}
                      onKeyDown={(e) => e.key === "Enter" && void addSkip()}
                    />
                    <button
                      type="button"
                      className="btn"
                      disabled={!settings.scanPrograms}
                      onClick={() => void addSkip()}
                    >
                      Add folder
                    </button>
                  </div>
                </div>
              )}
              {fail("skip")}
            </>
          }
        >
          <button
            type="button"
            className="btn"
            aria-label="Edit excluded folders"
            aria-expanded={editing === "skip"}
            onClick={() => toggleEdit("skip")}
          >
            Edit
          </button>
        </SettingRow>
        <SettingRow
          label="Indexed folders"
          description="Extra folders Find indexes besides your drives."
          value={folderValue("roots", settings.extraRoots)}
          body={
            <>
              {editing === "roots" && (
                <div className="s-roots">
                  <ul className="s-list">
                    {settings.extraRoots.map((r) => (
                      <li key={r} className="s-list-item">
                        <span className="s-path">{r}</span>
                        <button
                          type="button"
                          className="btn"
                          aria-label={`Remove ${r}`}
                          onClick={(ev) => {
                            focusAfterRemove(ev.currentTarget);
                            void run(
                              "roots",
                              api.setRoots(settings.extraRoots.filter((x) => x !== r)),
                            );
                          }}
                        >
                          Remove
                        </button>
                      </li>
                    ))}
                  </ul>
                  <div className="s-add">
                    <input
                      className="s-input s-mono"
                      aria-label="Folder path"
                      placeholder="C:\Projects"
                      value={rootInput}
                      onChange={(e) => setRootInput(e.target.value)}
                      onKeyDown={(e) => e.key === "Enter" && void addRoot()}
                    />
                    <button type="button" className="btn" onClick={() => void addRoot()}>
                      Add folder
                    </button>
                  </div>
                </div>
              )}
              {fail("roots")}
            </>
          }
        >
          <button
            type="button"
            className="btn"
            aria-label="Edit indexed folders"
            aria-expanded={editing === "roots"}
            onClick={() => toggleEdit("roots")}
          >
            Edit
          </button>
        </SettingRow>
      </Section>

      <Section title="Maintenance">
        <SettingRow
          label="History"
          description={cleared ? "History cleared." : "Forgets which results you picked."}
          body={fail("history")}
        >
          {confirming ? (
            <span className="s-add">
              <button
                type="button"
                className="btn danger"
                ref={swap.whenOn}
                onClick={() => void clear()}
              >
                Confirm clear
              </button>
              <button
                type="button"
                className="btn"
                onClick={() => {
                  swap.arm();
                  setConfirming(false);
                }}
              >
                Cancel
              </button>
            </span>
          ) : (
            <button
              type="button"
              className="btn danger"
              ref={swap.whenOff}
              onClick={() => {
                setCleared(false);
                swap.arm();
                setConfirming(true);
              }}
            >
              Clear history
            </button>
          )}
        </SettingRow>
        <SettingRow
          label="Indexes"
          description="Rebuilds the app index, and the file index when Find is on."
          body={
            <>
              {fail("reindex")}
              {reindexStarted && (
                <p className="s-help" role="status">
                  Rebuild started. It runs in the background, and results update as it finishes.
                </p>
              )}
            </>
          }
        >
          <button
            type="button"
            className="btn"
            disabled={reindexing}
            onClick={() => void reindex()}
          >
            Rebuild index
          </button>
        </SettingRow>
      </Section>

      <Section title="Help">
        <SettingRow label="Tour" description="A 2-minute tour of every mode.">
          <button type="button" className="btn" onClick={onTour}>
            Take the tour
          </button>
        </SettingRow>
      </Section>
    </>
  );
}
