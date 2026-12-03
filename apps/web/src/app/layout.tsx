import type { Metadata } from "next";
import type { ReactNode } from "react";
import { APP_DISPLAY_NAME, siteUrl, SUBLINE, TAGLINE } from "@/brand";
import { SiteFooter } from "@/components/SiteFooter";
import { SiteNav } from "@/components/SiteNav";
import "./globals.css";

export const metadata: Metadata = {
  metadataBase: new URL(siteUrl),
  title: {
    default: `${APP_DISPLAY_NAME}: ${TAGLINE}`,
    template: `%s | ${APP_DISPLAY_NAME}`,
  },
  description: SUBLINE,
  openGraph: { siteName: APP_DISPLAY_NAME, type: "website" },
};

export default function RootLayout({ children }: { children: ReactNode }) {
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
