import { readFileSync } from "node:fs";
import path from "node:path";

export const DOC_GROUPS = [
  "Start here",
  "Features",
  "How it works",
  "Project",
  "Decisions",
] as const;
export type DocGroup = (typeof DOC_GROUPS)[number];| "Project" | "Decisions";
export type Doc = {
  slug: string;
  title: string;
  description: string;
  group: DocGroup;
  file: string;
};

const adr = (n: string, name: string, title: string, description: string): Doc => ({
  slug: `adr-${n}-${name}`,
  title: `ADR-${n}: ${title}`,
  description,
  group: "Decisions",
  file: `docs/adr/ADR-${n}-${name}.md`,
});

const feature = (name: string, title: string, description: string): Doc => ({
  slug: `feature-${name}`,
  title,
  description,
  group: "Features",
  file: `docs/features/${name}.md`,
});

/** Fixed allow-list: slugs map to repo files only through this table. */
export const DOCS: Doc[] = [
  {
    slug: "quick-start",
    title: "Quick start",
    description:
      "Install Flick, try six things, set it up your way, and fix the problems people meet first.",
    group: "Start here",
    file: "docs/QUICK-START.md",
  },
  {
    slug: "user-guide",
    title: "User guide",
    description: "Every Flick feature, key and setting, mode by mode.",
    group: "Start here",
    file: "docs/USER-GUIDE.md",
  },
  {
    slug: "data-and-permissions",
    title: "Data and permissions",
    description:
      "What Flick reads, stores and sends, feature by feature, and where each thing is kept.",
    group: "Start here",
    file: "docs/DATA-AND-PERMISSIONS.md",
  },
  feature(
    "window-switcher",
    "Window switcher",
    "Type @ to list your open windows, jump to one or close it.",
  ),
  feature("snippets", "Snippets", "Save text you type often and paste it after typing ;."),
  feature(
    "clipboard-history",
    "Clipboard history",
    "Paste something you copied earlier after typing <. Off by default, and it stays on your PC.",
  ),
  feature(
    "emoji-and-symbols",
    "Emoji and symbols",
    "Find emojis, symbols and Alt-code characters by name after typing :, and paste them.",
  ),
  feature(
    "time-zones",
    "Time zones",
    "Convert a time from one place to another after typing =, such as 5pm ist in pst.",
  ),
  feature(
    "dev-utilities",
    "Developer utilities",
    "Generate IDs and passwords, encode and hash text, convert timestamps and format JSON after typing =.",
  ),
  feature(
    "translate-text",
    "Translate text",
    "Type ?= and some text, and your AI provider returns a natural and a literal translation.",
  ),
  feature(
    "natural-language-finder",
    "Natural-language finder",
    "Find a file by describing it, such as the invoice you downloaded last week. Flick parses the phrase offline and searches its file index.",
  ),
  feature(
    "ports-and-processes",
    "Ports and processes",
    "See what is holding a port, search running processes and end one, after typing > in the Flick bar.",
  ),
  feature(
    "media-controls",
    "Media controls",
    "Control what is playing and search Spotify or YouTube from the Flick bar. It works without an account.",
  ),
  feature(
    "explain-this",
    "Explain this",
    "A second hotkey sends the text you selected in another app to Ask, with a preview of exactly what will be sent.",
  ),
  feature(
    "snip",
    "Snip",
    "Capture part of your screen: copy its text, take a screenshot, copy a colour or record it.",
  ),
  feature(
    "quick-capture",
    "Quick capture",
    "Jot a line from the launcher with log, note or todo, and Flick writes it to Obsidian, a Markdown file, Notion or a webhook.",
  ),
  feature(
    "programs",
    "Programs",
    "Open lists your installed apps and, below them, programs Flick finds by scanning every fixed and removable drive.",
  ),
  feature(
    "links-and-paths",
    "Links and paths",
    "Type a link or a folder path and Flick adds one Open row for it. Nothing opens until you press Enter.",
  ),
  feature("search", "Search", "How Flick matches what you type, with the rules for each prefix."),
  feature(
    "system-commands",
    "System commands",
    "Run Windows actions from the Flick bar: type > and part of a command name, then press Enter.",
  ),
  feature(
    "thinking-modes",
    "Thinking modes",
    "In Ask, each enabled provider and model pair is a thinking mode you can switch from the keyboard.",
  ),
  feature(
    "appearance",
    "Appearance",
    "The launcher and Settings are flat and opaque, set in IBM Plex Mono and IBM Plex Sans, with no blur, gradients or glass.",
  ),
  feature(
    "tutorial",
    "Tutorial",
    "The welcome screen shown on first launch and the interactive tour.",
  ),
  {
    slug: "architecture",
    title: "Architecture",
    description:
      "How Flick is built: a Tauri 2 shell, Rust crates for all logic and a React 19 interface.",
    group: "How it works",
    file: "docs/architecture.md",
  },
  {
    slug: "performance",
    title: "Performance",
    description:
      "Flick's performance budgets, such as hotkey to visible in 50 ms at p95, and what was measured against each.",
    group: "How it works",
    file: "docs/performance.md",
  },
  {
    slug: "roadmap",
    title: "Roadmap",
    description: "The scope of the current Flick version. It promises no dates.",
    group: "How it works",
    file: "docs/roadmap.md",
  },
  {
    slug: "readme",
    title: "README",
    description:
      "Flick is a keyboard-first launcher for Windows: apps, files, answers and the text on your screen, one keystroke away.",
    group: "Project",
    file: "README.md",
  },
  {
    slug: "contributing",
    title: "Contributing",
    description:
      "How to build, test and contribute to Flick, a free, open-source, keyboard-first launcher for Windows.",
    group: "Project",
    file: "CONTRIBUTING.md",
  },
  {
    slug: "security",
    title: "Security",
    description:
      "Which Flick versions receive security fixes and how to report a vulnerability privately.",
    group: "Project",
    file: "SECURITY.md",
  },
  adr(
    "001",
    "shell-and-ui",
    "Shell and UI",
    "Flick uses a Tauri 2 shell with all logic in Rust crates and a React 19 interface rendered by WebView2.",
  ),
  adr(
    "002",
    "app-index",
    "App index",
    "Apps are listed from the Windows Shell AppsFolder, the same list as Start's All apps, so Store apps launch too.",
  ),
  adr(
    "003",
    "file-index",
    "File index",
    "Flick keeps its own file index, built by a parallel scan and kept current by file-change events, with no external search service.",
  ),
  adr(
    "004",
    "matching",
    "Matching",
    "Fuzzy matching uses the nucleo-matcher crate, so results from apps, files and features rank together on every keystroke.",
  ),
  adr(
    "005",
    "natural-language-finder",
    "Natural-language finder",
    "Plain-language file requests are parsed offline first, and a decision engine is asked only when the parser is ambiguous.",
  ),
  adr(
    "006",
    "providers",
    "Providers",
    "Ask uses one provider interface with two wire formats, OpenAI Chat Completions and Anthropic Messages, and no provider is on by default.",
  ),
  adr(
    "007",
    "storage-and-secrets",
    "Storage and secrets",
    "API keys live in Windows Credential Manager, settings are TOML files and caches are SQLite.",
  ),
  adr(
    "008",
    "repo-and-web",
    "Repo and web",
    "One repository holds the pnpm and Cargo workspaces, and the site in apps/web deploys on Vercel.",
  ),
  adr(
    "009",
    "feature-modules",
    "Feature modules",
    "Each feature is a module behind one trait, and a disabled feature costs no CPU or network.",
  ),
  adr(
    "010",
    "integrations",
    "Integrations",
    "Media control and quick capture work without a paid account, and the user supplies every key.",
  ),
  adr(
    "011",
    "secret-security",
    "Secret security",
    "How Flick stores and handles provider keys and tokens: Credential Manager storage, a write-only interface and no secrets in files or logs.",
  ),
  adr(
    "012",
    "prefixes-and-plain-text",
    "Prefixes and plain text",
    "How the prefixes and plain-text search are defined, replacing the original four modes.",
  ),
  adr(
    "013",
    "tray-menu",
    "Tray menu",
    "The tray menu is a surface of the prewarmed launcher window instead of a native Win32 menu.",
  ),
  adr(
    "014",
    "settings-backdrop",
    "Settings backdrop",
    "Settings uses the Mica backdrop on supported Windows builds and an opaque window otherwise.",
  ),
  adr(
    "015",
    "flat-ui-and-themes",
    "Flat UI and themes",
    "The launcher and Settings became flat and opaque, with themes in place of glass and blur.",
  ),
  adr(
    "016",
    "one-public-repo",
    "One public repository",
    "Flick moved from a private repository with a published copy to one public repository.",
  ),
  adr(
    "017",
    "snip-architecture",
    "Snip architecture",
    "How the separate app Snipslate became Snip, a Rust crate and an overlay inside Flick.",
  ),
  adr(
    "018",
    "providers-images-and-vision-fallback",
    "Providers with images",
    "Ask and Snip share one provider stack, which can send images and falls back when a model cannot.",
  ),
  adr(
    "019",
    "oklch-theme-and-shared-tokens",
    "OKLCH theme and shared tokens",
    "The app and the site share one set of colour, spacing and type tokens, authored in OKLCH.",
  ),
  adr(
    "020",
    "ci-cd-and-one-quality-gate",
    "CI/CD and one quality gate",
    "One command checks everything, and GitHub Actions runs it for every change and release.",
  ),
  adr(
    "021",
    "snipslate-migration",
    "Snipslate migration",
    "The first run copies settings and keys from Snipslate and never deletes anything there.",
  ),
  adr(
    "022",
    "chrono-advisory-ignores",
    "chrono advisory ignores",
    "Why two notices about unmaintained date crates are ignored in the security checks.",
  ),
  adr(
    "023",
    "new-tools-and-wire-modes",
    "New tools and wire modes",
    "How eight tools, such as the window switcher and snippets, were added behind their own prefixes.",
  ),
];

const root = path.resolve(process.cwd(), "../..");

/** Reads a repo file at build time; null when absent. */
export function readRepoFile(file: string): string | null {
  try {
    return readFileSync(path.join(root, file), "utf8");
  } catch {
    return null;
  }
}

export const getDoc = (slug: string) => DOCS.find((d) => d.slug === slug);
