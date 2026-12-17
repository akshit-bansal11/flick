import type { Metadata, Viewport } from "next";
import type { ReactNode } from "react";
import { preload } from "react-dom";
import { APP_DISPLAY_NAME, CATEGORY, SUBLINE, siteUrl } from "@/brand";
import { SiteFooter } from "@/components/SiteFooter";
import { SiteNav } from "@/components/SiteNav";
import "./globals.css";

export const metadata: Metadata = {
  metadataBase: new URL(siteUrl),
  title: {
    default: `${APP_DISPLAY_NAME}: ${CATEGORY}`,
    template: `%s | ${APP_DISPLAY_NAME}`,
  },
  description: `A ${CATEGORY}. ${SUBLINE}`,
  openGraph: { siteName: APP_DISPLAY_NAME, type: "website" },
};

// Values of --l-bg in packages/tokens/palette.css (dark, then light); a meta tag cannot read CSS.
export const viewport: Viewport = {
  themeColor: [
    { media: "(prefers-color-scheme: dark)", color: "#181818" },
    { media: "(prefers-color-scheme: light)", color: "#f8f8f8" },
  ],
};

const PRELOADED_FONTS = ["/fonts/plex-sans-400.woff2", "/fonts/plex-sans-600.woff2"];

export default function RootLayout({ children }: { children: ReactNode }) {
  for (const href of PRELOADED_FONTS) {
    preload(href, { as: "font", type: "font/woff2", crossOrigin: "anonymous" });
  }
  return (
    <html lang="en">
      <body>
        <a className="skip" href="#main">
          Skip to content
        </a>
        <SiteNav />
        <main id="main" tabIndex={-1}>
          {children}
        </main>
        <SiteFooter />
      </body>
    </html>
  );
}
