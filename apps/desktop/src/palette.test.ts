import { describe, expect, it } from "vitest";
import RUST from "../../../crates/launcher-core/src/theme/registry.rs?raw";
import CSS from "../../../packages/tokens/palette.css?raw";

// DES-17: the site palette (packages/tokens/palette.css) and the app's Rust seeds must be one set of values.
// The two default themes are seeded in registry.rs, in the order below, dark first.

const SEED_ORDER = ["bg", "panel", "text", "muted", "accent", "sel", "line", "surface"] as const;
const OKLCH = /oklch\([^)]*\)/g;

/** The role -> oklch map declared in the first rule whose selector is exactly `selector`. */
function cssRoles(selector: string): Record<string, string> {
  const start = CSS.indexOf(`${selector} {`);
  const body = CSS.slice(start, CSS.indexOf("}", start));
  return Object.fromEntries(
    [...body.matchAll(/--l-([a-z]+): (oklch\([^)]*\));/g)].map((m): [string, string] => [
      m[1] ?? "",
      m[2] ?? "",
    ]),
  );
}

function seedRoles(offset: number): Record<string, string> {
  const all = RUST.match(OKLCH) ?? [];
  expect(all).toHaveLength(SEED_ORDER.length * 2);
  return Object.fromEntries(
    SEED_ORDER.map((role, i): [string, string] => [role, all[offset + i] ?? ""]),
  );
}

describe("palette.css matches the Rust seeds", () => {
  it("Flick Dusk", () => {
    expect(cssRoles(":root")).toEqual(seedRoles(0));
  });

  it("Flick Day", () => {
    expect(cssRoles('[data-theme="light"]')).toEqual(seedRoles(SEED_ORDER.length));
  });

  it("the light media fallback repeats Flick Day", () => {
    expect(cssRoles(':root:not([data-theme="dark"])')).toEqual(cssRoles('[data-theme="light"]'));
  });
});
