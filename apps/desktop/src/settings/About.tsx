import { useEffect, useState } from "react";
import { APP_DISPLAY_NAME, SUPPORT_EMAIL } from "../brand";
import * as api from "./api";
import { SettingRow } from "./Row";
import { PageHeader, Section } from "./Section";
import { type About as AboutInfo, errorText } from "./types";

/** Version, license and links; links open through Rust, which validates http/https. */
export function About() {
  const [about, setAbout] = useState<AboutInfo | null>(null);
  const [err, setErr] = useState<string | null>(null);
  useEffect(() => {
    api.getAbout().then(setAbout, (e) => setErr(errorText(e)));
  }, []);
  const alert = err && (
    <p className="s-error" role="alert">
      {err}
    </p>
  );
  if (!about) {
    return (
      <>
        <PageHeader icon="about" title="About" />
        {alert}
      </>
    );
  }
  const links: [string, string, string][] = [
    ["Source code", about.links.repo, "The source code of every release."],
    ["Docs", about.links.docs, "Setup guides and reference."],
    ["Changelog", about.links.changelog, "What changed in each release."],
    ["Theme credits", about.links.themes, "Authors and licences of the bundled theme ports."],
  ];
  return (
    <>
      <PageHeader icon="about" title="About">
        {`${APP_DISPLAY_NAME} is free and open source.`}
      </PageHeader>
      {alert}

      <Section title="Version and licence">
        <SettingRow
          label="Version"
          description={`The installed ${APP_DISPLAY_NAME} version.`}
          value={<span className="s-mono">{about.version}</span>}
        />
        <SettingRow
          label="Licence"
          description={`${APP_DISPLAY_NAME} is released under this licence.`}
          value={<span className="s-mono">{about.license}</span>}
        />
        <SettingRow
          label="Emoji and symbol data"
          description="Names from emojibase (MIT) and the Unicode Character Database (Unicode License v3)."
          value={<span className="s-mono">MIT, Unicode v3</span>}
        />
      </Section>

      <Section title="Links" description="Some themes are ports of editor themes; see the credits.">
        {links.map(([label, url, body]) => (
          <SettingRow
            key={label}
            label={label}
            description={body}
            value={<span className="s-mono">{url}</span>}
          >
            <button
              type="button"
              className="btn"
              aria-label={`Open ${label.toLowerCase()}`}
              onClick={() =>
                api.openLink(url).then(
                  () => setErr(null),
                  (e) => setErr(errorText(e)),
                )
              }
            >
              Open
            </button>
          </SettingRow>
        ))}
        <SettingRow
          label="Support"
          description="Questions and bug reports by email."
          value={<span className="s-mono">{SUPPORT_EMAIL}</span>}
        />
      </Section>
    </>
  );
}
