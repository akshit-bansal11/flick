import { readFileSync } from "node:fs";
import path from "node:path";

export type DocGroup = "Guides" | "Project" | "Decisions";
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
  group: "Guides",
  file: `docs/features/${name}.md`,
});

/** Fixed allow-list: slugs map to repo files only through this table. */
export const DOCS: Doc[] = [
  {
    slug: "readme",
    title: "README",
    description:
      "Flick is a keyboard-first launcher for Windows: apps, files, answers and the text on your screen, one keystroke away.",
    group: "Guides",
    file: "README.md",
  },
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
    "Select an area of your screen and Flick reads it: copy the text, translate it, ask about it or pick a colour.",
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
    "The welcome screen shown on first launch and the interactive tour of the four prefixes.",
  ),
  {
    slug: "architecture",
    title: "Architecture",
    description:
      "How Flick is built: a Tauri 2 shell, Rust crates for all logic and a React 19 interface.",
    group: "Guides",
    file: "docs/architecture.md",
  },
  {
    slug: "performance",
    title: "Performance",
    description:
      "Flick's performance budgets, such as hotkey to visible in 50 ms at p95, and what was measured against each.",
    group: "Guides",
    file: "docs/performance.md",
  },
  {
    slug: "roadmap",
    title: "Roadmap",
    description: "The scope of the current Flick version. It promises no dates.",
    group: "Guides",
    file: "docs/roadmap.md",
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
