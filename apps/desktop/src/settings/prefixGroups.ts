import type { MODES } from "../launcher/reducer";
import type { ModeToggle } from "./types";

/** A section of the Prefixes page. `mode` names the prefix (glyph, label, description come from `MODES`). */
export interface PrefixGroup {
  id: string;
  /** The launcher prefix this group belongs to; null for groups that have none. */
  mode: keyof typeof MODES | null;
  /** Heading and one-line description for groups without a prefix. */
  title?: string;
  desc?: string;
  /** A mode switch shown first in the group. */
  toggle?: { key: ModeToggle; label: string };
  /** Feature ids, in display order. */
  features: readonly string[];
}

/** Prefix order follows `MODES`; the last group holds features that no prefix searches. */
export const PREFIX_GROUPS: readonly PrefixGroup[] = [
  {
    id: "find",
    mode: "find",
    toggle: { key: "find", label: "Files and folders" },
    features: ["nlfind", "recent"],
  },
  {
    id: "commands",
    mode: "commands",
    features: ["syscmd", "web", "media", "ports", "capture", "links", "winsettings", "run"],
  },
  { id: "calc", mode: "calc", features: ["math", "devutils"] },
  { id: "query", mode: "query", toggle: { key: "query", label: "Ask" }, features: ["explain"] },
  { id: "translate", mode: "translate", features: ["translate"] },
  { id: "windows", mode: "windows", features: ["windows"] },
  { id: "snippets", mode: "snippets", features: ["snippets"] },
  { id: "clipboard", mode: "clipboard", features: ["clipboard"] },
  { id: "emoji", mode: "emoji", features: ["emoji"] },
  {
    id: "everywhere",
    mode: null,
    title: "Everywhere",
    desc: "Applies to every search",
    features: ["frecency"],
  },
];

/** Features with a Settings page of their own; the Prefixes page leaves them out. */
export const OWN_PAGE: readonly string[] = ["snip"];

/** The group for features that are in none of `PREFIX_GROUPS`, so a new feature never disappears. */
export const OTHER_GROUP: PrefixGroup = {
  id: "other",
  mode: null,
  title: "Other",
  desc: "Modules without a prefix",
  features: [],
};
