import type { Metadata } from "next";
import Link from "next/link";
import { APP_DISPLAY_NAME, REPO_URL, SUBLINE, siteUrl, TAGLINE, VERSION } from "@/brand";
import { Download } from "@/components/Download";
import { DemoVideo, FilmStill } from "@/components/Film";
import { Shot } from "@/components/Shot";

export const metadata: Metadata = { alternates: { canonical: "/" } };

// Deliberately absent: star counts, download counts, user counts, testimonials, logos and
// benchmark numbers. Nothing here can be verified at build time, so none is shown (UX-21, UX-22).

const PREFIXES = [
  { key: "/", name: "Open", line: "Apps, programs, files and folders." },
  {
    key: ">",
    name: "Commands",
    line: "Dark mode, lock, Windows Settings pages, ports, media and web shortcuts.",
  },
  {
    key: "=",
    name: "Calc",
    line: "Math, units, currency, time zones and developer utilities.",
  },
  { key: "@", name: "Windows", line: "Jump to an open window, or close it." },
  { key: ";", name: "Snippets", line: "Paste text you saved." },
  { key: ":", name: "Emoji", line: "Find an emoji or symbol by name and paste it." },
  {
    key: "<",
    name: "Clipboard",
    line: "Paste something you copied earlier. Off by default, kept on your PC.",
  },
  { key: "?", name: "Ask", line: "Answers from the AI provider you add." },
  { key: "?=", name: "Translate", line: "Translates the text you type, with your provider." },
];

const SNIPS = [
  {
    key: "Alt Shift T",
    name: "Copy text",
    line: "Read the text in an area or a window and copy it. Works offline.",
  },
  {
    key: "Alt Shift S",
    name: "Screenshot",
    line: "Copy an area, a window or the whole screen and save it as PNG, JPEG, WebP or BMP.",
  },
  {
    key: "Alt Shift C",
    name: "Copy colour",
    line: "Point at a pixel and copy its colour as hex, rgb or oklch.",
  },
  {
    key: "Alt Shift R",
    name: "Record",
    line: "Record an area, a window or the whole screen, with or without sound.",
  },
];

const PRIVACY = [
  "No telemetry, no account and no sign-in.",
  "Nothing AI-related is on by default, and Flick ships no models or keys. You choose every provider.",
  "API keys live in Windows Credential Manager. The settings screen can write a key but never shows one back.",
  "Snip reads screen pixels inside the app. The interface never receives them.",
  "Text that looks like a secret or API key is blocked before it is sent.",
];

const LIMITS = [
  "The installer is not code-signed, so Windows SmartScreen may warn the first time. The steps to check the file are below.",
  "The Mac and Linux apps are new. They pass their automated tests, but nobody has run them on a real machine yet.",
  "File search looks at names, not at what is inside your files.",
  "Copy text reads only the languages whose packs are installed in Windows.",
  "Ask and Translate do nothing until you add a provider or a local model. Until then their tabs stay hidden.",
  "Alt Space replaces the Windows window menu. You can pick another hotkey in Settings.",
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
          <Link className="link" href="#demo">
            Watch the demo
          </Link>
          <a className="link" href={REPO_URL}>
            Source on GitHub
          </a>
        </p>
        <Shot name="launcher-dark" light="launcher-light" priority />
      </section>

      <section id="demo" aria-labelledby="demo-title" className="section field">
        <div className="wrap stack">
          <h2 id="demo-title">See it in two minutes</h2>
          <DemoVideo />
        </div>
      </section>

      <section id="features" aria-labelledby="features-title" className="section">
        <div className="wrap stack">
          <h2 id="features-title">Nine prefixes, one bar</h2>
          <p className="lead">
            Press Alt Space and type to search apps and commands. Start with a symbol to go straight
            to one mode. Each feature has a switch, and one that is off runs nothing.
          </p>
          <ul className="keys cols">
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
          <p>
            <Link className="link" href="/docs/quick-start">
              Six things to try first
            </Link>
          </p>
        </div>
      </section>

      <section id="snip" aria-labelledby="snip-title" className="section field">
        <div className="wrap split wide-right">
          <div className="stack">
            <h2 id="snip-title">Copy, capture and record your screen</h2>
            <p className="lead">
              Snip is built in. Drag over anything visible and Flick reads it, saves it or records
              it. Each function has its own switch and hotkey.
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
          <FilmStill
            src="/media/snip-area-1.jpg"
            alt="Two lines of a note selected on a dimmed screen, under the words Alt+Shift+S screenshot."
          />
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
                and arrows resize it, Tab switches to picking a window, Enter snips, Esc cancels.
              </li>
              <li>
                Windows reads the text on your machine with the language packs you have installed.
                No network is used.
              </li>
              <li>A toast confirms what was copied, and where a screenshot was saved.</li>
            </ol>
            <p>
              <strong>What is sent, and when.</strong> These four functions never send anything.
              Screenshots go to the clipboard and to your capture folder, recordings to the folder.
            </p>
            <p>
              <Link className="link" href="/docs/feature-snip">
                Read the Snip guide
              </Link>
            </p>
          </div>
          <div className="stack">
            <Shot name="ask-snip" />
            <FilmStill
              src="/media/snip-record-1.jpg"
              alt="A red frame around the area being recorded, with a timer, under the words Alt+Shift+R record."
            />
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

      <section id="limits" aria-labelledby="limits-title" className="section">
        <div className="wrap split">
          <div>
            <h2 id="limits-title">What to know first</h2>
            <p className="lead">The limits of this version, before you download it.</p>
          </div>
          <ul className="plain">
            {LIMITS.map((l) => (
              <li key={l}>{l}</li>
            ))}
          </ul>
        </div>
      </section>

      <Download />

      <section id="open-source" aria-labelledby="oss-title" className="section">
        <div className="wrap">
          <h2 id="oss-title">Open source, MIT licensed</h2>
          <p className="lead">
            Read the code, build it, or send a fix. If Flick saves you time, a star on GitHub helps
            other people find it.
          </p>
          <p className="actions">
            <a className="btn" href={REPO_URL}>
              Star on GitHub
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
