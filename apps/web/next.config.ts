import type { NextConfig } from "next";

// script-src keeps 'unsafe-inline' because the prerendered pages carry Next's inline bootstrap
// scripts and a strict policy needs per-request nonces, which static pages cannot have.
// style-src keeps it for the inline style attributes the Markdown tables emit.
const csp = [
  "default-src 'self'",
  "script-src 'self' 'unsafe-inline'",
  "style-src 'self' 'unsafe-inline'",
  "img-src 'self' data:",
  "font-src 'self'",
  "connect-src 'self'",
  "object-src 'none'",
  "base-uri 'self'",
  "form-action 'self'",
  "frame-ancestors 'none'",
].join("; ");

const security = [
  { key: "Content-Security-Policy", value: csp },
  { key: "X-Content-Type-Options", value: "nosniff" },
  { key: "Referrer-Policy", value: "strict-origin-when-cross-origin" },
  { key: "Permissions-Policy", value: "camera=(), microphone=(), geolocation=()" },
  { key: "Strict-Transport-Security", value: "max-age=63072000; includeSubDomains" },
];

// Assets are not fingerprinted, so a day plus a stale-while-revalidate week.
const staticAsset = [
  { key: "Cache-Control", value: "public, max-age=86400, stale-while-revalidate=604800" },
];

const nextConfig: NextConfig = {
  /* config options here */
  cacheComponents: true,
  partialPrefetching: true,
  turbopack: {
    rules: {
      "*.css": {
        loaders: ["@tailwindcss/turbopack"],
        as: "*.css",
      },
    },
  },
  async headers() {
    return [
      { source: "/:path*", headers: security },
      { source: "/fonts/:path*", headers: staticAsset },
      { source: "/shots/:path*", headers: staticAsset },
      { source: "/media/:path*", headers: staticAsset },
      { source: "/logo-mark.svg", headers: staticAsset },
    ];
  },
};

export default nextConfig;
