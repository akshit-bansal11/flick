# ADR-019: OKLCH theme and shared tokens

Status: Accepted (2026-12-03). Extends ADR-015.

## Context

The app and the site had separate colours, spacing and type values. Hand-picked hex palettes were hard to keep balanced, and the theme engine's contrast checks only helped the app.

## Decision

- `theme::color` parses `oklch(L C H)` seeds. The built-in palettes are authored in OKLCH, so the engine's contrast lift and tests measure what was authored.
- Two new built-in themes: Flick Dusk (dark, default) and Flick Day (light). Warm low-chroma neutrals (hue 70 to 85) and one accent, ember coral (hue 40). No marker colour.
- `packages/tokens` is a CSS-only workspace package: type, space, radius, elevation, motion and the Dusk and Day palettes. The app and the site import it. A Vitest test asserts that the CSS palette equals the Rust seeds, so the two cannot drift without a red test.
- Contrast targets: text, muted text and accent text 4.5:1; focus ring and control borders 3:1; accent fill against its label 4.5:1. The engine lifts any role that misses, and the contrast test records the ratios.
- Motion follows frequency of use. The bar opens many times a day, so it arrives with a 6 px drop and an opacity change from 0.85 to 1 over 120 ms, readable on the first frame. Expressive motion is kept for rare moments: the snip frame growing into its card (320 ms) and first run. No overshoot or bounce. All durations are 0 under `prefers-reduced-motion`.

## Alternatives

- Generate the CSS from the Rust seeds. Rejected: it needs a build step. A test that compares the two gives the same guarantee with no generator.
- Keep hex seeds and add Dusk and Day. Rejected: authoring in OKLCH keeps lightness steps even across roles.

## Consequences

- A change to a palette value touches the seed and the CSS in one commit, or the test fails.
- The ported editor themes from ADR-015 keep working. They are hex seeds.
