# Flick website

The marketing and docs site for Flick, at https://flicksearch.app. Next.js (App Router) with
Tailwind and the shared tokens in `packages/tokens`. Docs pages render Markdown files from the repo
at build time; the table of published files is `src/lib/content.ts`.

## Run

From the repo root, with pnpm 10.28.1 and Node 26.15.1:

```bash
pnpm install
pnpm --filter web dev        # dev server on http://localhost:3000
pnpm --filter web build      # production build
pnpm --filter web start      # serve the production build
pnpm --filter web typecheck  # tsc --noEmit
pnpm --filter web e2e        # Playwright and axe against the production build (build first)
```

The home page screenshots in `public/shots` are not committed. CI renders them with
`pnpm --filter desktop shots`; without them the images on the home page are blank.

## Deploy

`.github/workflows/site.yml` runs the gate (`pnpm check:web`: build, then e2e) on every change under
`apps/web`, and deploys to Vercel only from `main`, after the gate passes. Vercel's own Git
integration is off (`vercel.json`), so that workflow is the only deployer. `NEXT_PUBLIC_SITE_URL`
overrides the canonical origin (default `https://flicksearch.app`). Security and cache headers are
set in `next.config.ts`.
