import type { ReactNode } from "react";

/** Every settings page has one icon; the nav and the page header share them. */
export type IconName =
  | "general"
  | "appearance"
  | "prefixes"
  | "snip"
  | "providers"
  | "models"
  | "engine"
  | "integrations"
  | "about";

const SHAPES: Record<IconName, ReactNode> = {
  general: (
    <>
      <path d="M4 7h8M18 7h2M4 17h2M12 17h8" />
      <circle cx="15" cy="7" r="3" />
      <circle cx="9" cy="17" r="3" />
    </>
  ),
  appearance: (
    <>
      <circle cx="12" cy="12" r="8" />
      <path d="M12 4a8 8 0 0 1 0 16z" fill="currentColor" />
    </>
  ),
  prefixes: (
    <>
      <rect x="4" y="4" width="16" height="16" rx="4" />
      <path d="M14 8.5l-4 7" />
    </>
  ),
  snip: <path d="M7 3v14h14M3 7h14v14" />,
  providers: <path d="M12 3l2.2 6.8L21 12l-6.8 2.2L12 21l-2.2-6.8L3 12l6.8-2.2z" />,
  models: <path d="M4 7h16M4 12h16M4 17h10" />,
  engine: (
    <>
      <circle cx="6" cy="5" r="2" />
      <circle cx="6" cy="19" r="2" />
      <circle cx="18" cy="12" r="2" />
      <path d="M6 7v10M6 10a2 2 0 0 0 2 2h8" />
    </>
  ),
  integrations: <path d="M9 3v5M15 3v5M7 8h10v3a5 5 0 0 1-10 0zM12 16v5" />,
  about: (
    <>
      <circle cx="12" cy="12" r="9" />
      <path d="M12 11v5M12 8h.01" />
    </>
  ),
};

/** A decorative stroke icon. Size comes from the parent's CSS; colour from `currentColor`. */
export function Icon({ name }: { name: IconName }) {
  return (
    <svg
      className="s-ico"
      viewBox="0 0 24 24"
      fill="none"
      stroke="currentColor"
      strokeWidth="1.75"
      strokeLinecap="round"
      strokeLinejoin="round"
      aria-hidden="true"
      focusable="false"
    >
      {SHAPES[name]}
    </svg>
  );
}
