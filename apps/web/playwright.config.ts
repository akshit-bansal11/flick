import { defineConfig } from "@playwright/test";

const port = 3100;

export default defineConfig({
  testDir: "e2e",
  use: { baseURL: `http://localhost:${port}`, reducedMotion: "reduce" },
  // `pnpm start` serves the production build: run `pnpm build` first.
  webServer: {
    command: `pnpm start --port ${port}`,
    url: `http://localhost:${port}`,
    reuseExistingServer: !process.env.CI,
  },
  projects: [
    { name: "dark", use: { browserName: "chromium", colorScheme: "dark" } },
    { name: "light", use: { browserName: "chromium", colorScheme: "light" } },
  ],
});
