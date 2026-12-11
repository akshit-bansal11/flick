import { defineConfig } from "@playwright/test";

const port = 4173;

export default defineConfig({
  testDir: "e2e",
  // Not *.spec.ts: vitest would pick that up.
  testMatch: "*.e2e.ts",
  // Renders of the built front end for the site (MERGE-PLAN decision 18); run `pnpm build` first.
  use: { baseURL: `http://localhost:${port}`, reducedMotion: "reduce" },
  webServer: {
    command: `pnpm exec vite preview --port ${port} --strictPort`,
    url: `http://localhost:${port}`,
    reuseExistingServer: !process.env.CI,
  },
  projects: [{ name: "chromium", use: { browserName: "chromium" } }],
});
