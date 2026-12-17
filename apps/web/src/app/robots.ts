import type { MetadataRoute } from "next";
import { siteUrl } from "@/brand";

export default function robots(): MetadataRoute.Robots {
  return {
    rules: [
      // Owner decision 2026-12-15 (DECISIONS.md): AI-training crawlers are blocked; search
      // engines, AI search agents and every other crawler stay allowed.
      { userAgent: ["GPTBot", "ClaudeBot", "CCBot", "Google-Extended"], disallow: "/" },
      { userAgent: "*", allow: "/" },
    ],
    sitemap: `${siteUrl}/sitemap.xml`,
  };
}
