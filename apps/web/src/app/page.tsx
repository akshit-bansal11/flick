import type { Metadata } from "next";
import Link from "next/link";
import { APP_DISPLAY_NAME, REPO_URL, SUBLINE, siteUrl, TAGLINE, VERSION } from "@/brand";
import { Download } from "@/components/Download";
import { Shot } from "@/components/Shot";

export const metadata: Metadata = { alternates: { canonical: "/" } };

// Deliberately absent: star counts, download counts, user counts, testimonials, logos and
// benchmark numbers. Nothing here can be verified at build time, so none is shown (UX-21, UX-22).

const PREFIXES = [
  { key: "/", name: "Open", line: "Apps, programs, files and folders." },
  {
    key: ">",
    name: "Commands",
    line: "System commands, web shortcuts, media, ports and processes, quick capture.",
  },
  { key: "=", name: "Calc", line: "Math, units, currency, time zones and number bases." },
  {
    key: "?",
    name: "Ask",
    line: "Answers from the AI provider you choose, labelled with its name.",
  },
];

const SNIPS = [
  {
    key: "Ctrl Alt C",
    name: "Copy text",
    line: "Read the text in an area and copy it. Works offline.",
  },
  {
    key: "Ctrl Alt T",
    name: "Translate",
    line: "Translate the text in an area into the language you pick.",
  },
  {
    key: "Ctrl Alt A",
    name: "Ask about this snip",
    line: "Ask a question about an area. You see what will be sent first.",
  },
  {
    key: "Bar",
    name: "Pick colour",
    line: "Point at a pixel and copy its hex. The card shows rgb and oklch too.",
  },
];

const PRIVACY = [
  "No telemetry, no account and no sign-in.",
  "Nothing AI-related is on by default, and Flick ships no models or keys. You choose every provider.",
  "API keys live in Windows Credential Manager. The settings screen can write a key but never shows one back.",
  "Snip reads screen pixels inside the app. The interface never receives them.",
  "Text that looks like a secret or API key is blocked before anything is sent.",
];

const jsonLd = {
  "@context": "https://schema.org",
  "@type": "SoftwareApplication",
  name: APP_DISPLAY_NAME,
  description: SUBLINE,
  applicationCategory: "UtilitiesApplication",
  operatingSystem: "Windows 10, Windows 11",
  softwareVersion: VERSION,
  url: siteUrl,
  downloadUrl: `${REPO_URL}/releases/latest`,
  license: `${REPO_URL}/blob/main/LICENSE`,
  offers: { "@type": "Offer", price: "0", priceCurrency: "USD" },
};

export default function Home() {
  return (
    <>
      <script
        type="application/ld+json"
        // The payload is built from constants above; "<" is escaped so it cannot close the tag.
        // biome-ignore lint/security/noDangerouslySetInnerHtml: JSON-LD needs raw script text
        dangerouslySetInnerHTML={{ __html: JSON.stringify(jsonLd).replace(/</g, "\\u003c") }}
      />

      <section className="wrap hero" aria-labelledby="hero-title">
        <h1 id="hero-title">{TAGLINE}</h1>
        <p className="lead">{SUBLINE}</p>
        <p className="actions">
          <a className="btn" href="#download">
            Download for Windows
          </a>
          <Link className="link" href="#snip">
            See what Snip does
          </Link>
        </p>
        <Shot name="launcher-dark" light="launcher-light" priority />
      </section>

      <section id="features" aria-labelledby="features-title" className="section">
        <div className="wrap split">
          <div>
            <h2 id="features-title">Four prefixes, one bar</h2>
            <p className="lead">
              Type a prefix to narrow the search, or type plain text to search apps and commands.
              Everything is free and runs on your machine.
            </p>
          </div>
          <ul className="keys">
            {PREFIXES.map((p) => (
              <li key={p.name}>
                <span className="k" aria-hidden="true">
                  {p.key}
                </span>
                <div>
                  <strong>
                    {p.name} <kbd>{p.key}</kbd>
                  </strong>
                  <span>{p.line}</span>
                </div>
              </li>
            ))}
          </ul>
        </div>
      </section>

      <section id="snip" aria-labelledby="snip-title" className="section field">
        <div className="wrap split wide-right">
          <div className="stack">
            <h2 id="snip-title">Snip the text on your screen</h2>
            <p className="lead">
              Drag over anything visible and Flick reads it. Four things you can do with the area,
              each rebindable in Settings.
            </p>
            <ul className="keys">
              {SNIPS.map((s) => (
                <li key={s.name}>
                  <kbd>{s.key}</kbd>
                  <div>
                    <strong>{s.name}</strong>
                    <span>{s.line}</span>
                  </div>
                </li>
              ))}
            </ul>
          </div>
          <Shot name="snip-select" />
        </div>
      </section>

      <section id="how-snip" aria-labelledby="how-snip-title" className="section">
        <div className="wrap split">
          <div className="stack">
            <h2 id="how-snip-title">How Snip works</h2>
            <ol className="steps">
              <li>
                Press the hotkey. Flick captures the monitor under your cursor and keeps the pixels
                in the app.
              </li>
              <li>
                Drag a rectangle, or use the keyboard: arrows move it 8 px (with Ctrl, 1 px), Shift
                and arrows resize it, Tab changes mode, Enter snips, Esc cancels.
              </li>
              <li>
                Windows reads the text on your machine with the language packs you have installed.
                No network is used.
              </li>
              <li>A card shows the result with Copy, Copy image, Save PNG and Ask about this.</li>
            </ol>
            <p>
              <strong>What is sent, and when.</strong> Copy text and Pick colour never send
              anything. Translate sends the text, or the image if your model can read images and you
              have not chosen text only, to the provider you set up, after you start it. Ask shows
              the captured text first and sends nothing until you press Enter.
            </p>
            <p>
              <Link className="link" href="/docs/feature-snip">
                Read the Snip guide
              </Link>
            </p>
          </div>
          <div className="stack">
            <Shot name="ask-snip" />
            <Shot name="snip-translate" />
          </div>
        </div>
      </section>

      <section id="privacy" aria-labelledby="privacy-title" className="section field">
        <div className="wrap split">
          <div className="stack">
            <h2 id="privacy-title">Private by default</h2>
            <ul className="plain">
              {PRIVACY.map((p) => (
                <li key={p}>{p}</li>
              ))}
            </ul>
          </div>
          <Shot name="settings-snip" />
        </div>
      </section>

      <Download />

      <section id="open-source" aria-labelledby="oss-title" className="section">
        <div className="wrap">
          <h2 id="oss-title">Open source, MIT licensed</h2>
          <p className="lead">
            Read the code, build it, or send a fix. The decisions behind it are written down.
          </p>
          <p className="actions">
            <a className="btn" href={REPO_URL}>
              Source on GitHub
            </a>
            <Link className="link" href="/docs">
              Read the docs
            </Link>
          </p>
        </div>
      </section>
    </>
  );
}
