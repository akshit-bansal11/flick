import { useEffect, useState } from "react";
import { APP_DISPLAY_NAME } from "../brand";
import { type UpdateAction, type UpdateStatus, updateView } from "../update";
import * as api from "./api";
import { SettingRow } from "./Row";
import { errorText } from "./types";

const RUN: Record<UpdateAction, () => Promise<void>> = {
  check: () => api.checkForUpdates(),
  install: () => api.installUpdate(),
  page: () => api.openUpdatePage(),
};

/** The version row of the Updates section: status, and what can be done about it. */
export function UpdateRow() {
  const [status, setStatus] = useState<UpdateStatus | null>(null);
  const [version, setVersion] = useState("");
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    let live = true;
    let unlisten: (() => void) | undefined;
    const fail = (e: unknown) => live && setError(errorText(e));
    // Listen first: an event that beats the reply is newer than the reply.
    api
      .onUpdateStatus((s) => live && setStatus(s))
      .then((stop) => {
        if (!live) return stop();
        unlisten = stop;
        return api.getUpdateStatus().then((s) => {
          if (live) setStatus((seen) => seen ?? s);
        });
      })
      .catch(fail);
    api
      .getAbout()
      .then((a) => live && setVersion(a.version))
      .catch(fail);
    return () => {
      live = false;
      unlisten?.();
    };
  }, []);

  const view = status && updateView(status, new Date());
  const run = async (action: UpdateAction) => {
    setError(null);
    try {
      await RUN[action]();
    } catch (e) {
      setError(errorText(e));
    }
  };

  return (
    <SettingRow
      label={`${APP_DISPLAY_NAME} ${version}`}
      description={view?.text}
      body={
        <>
          <span className="s-vh" role="status">
            {view?.announce}
          </span>
          {error && (
            <div className="s-error" role="alert">
              {error}
            </div>
          )}
        </>
      }
    >
      {view && (
        <span className="s-add">
          {view.buttons.map((b, i) => (
            // Keyed by place so focus stays put when the label changes; aria-disabled, not
            // disabled, for the same reason.
            <button
              // biome-ignore lint/suspicious/noArrayIndexKey: the position is the identity here
              key={i}
              type="button"
              className="btn"
              aria-disabled={b.disabled}
              onClick={() => !b.disabled && void run(b.action)}
            >
              {b.label}
            </button>
          ))}
        </span>
      )}
    </SettingRow>
  );
}
