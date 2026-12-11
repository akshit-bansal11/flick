import { describe, expect, it } from "vitest";
import RUST from "../../../crates/launcher-core/src/theme/registry.rs?raw";
import CSS from "../../../packages/tokens/palette.css?raw";

// DES-17: the site palette (packages/tokens/palette.css) and the app's default themes must be one
// set of values. Dark Modern and Light Modern are seeded in registry.rs, in the order below, dark
// first.

const SEED_ORDER = ["bg", "panel", "text", "muted", "accent", "sel", "line", "surface"] as const;
const HEX = /"(#[0-9a-f]{6})"/g;

/** The role -> colour map declared in the first rule whose selector is exactly `selector`. */
function cssRoles(selector: string): Record<string, string> {
  const start = CSS.indexOf(`${selector} {`);
  const body = CSS.slice(start, CSS.indexOf("}", start));
  return Object.fromEntries(
    [...body.matchAll(/--l-([a-z]+): (#[0-9a-f]{6});/g)].map((m): [string, string] => [
      m[1] ?? "",
      m[2] ?? "",
    ]),
  );
}

function seedRoles(offset: number): Record<string, string> {
  const all = [...RUST.matchAll(HEX)].map((m) => m[1] ?? "");
  expect(all).toHaveLength(SEED_ORDER.length * 2);
  return Object.fromEntries(
    SEED_ORDER.map((role, i): [string, string] => [role, all[offset + i] ?? ""]),
  );
}

describe("palette.css matches the Rust default seeds", () => {
  it("Dark Modern", () => {
    expect(cssRoles(":root")).toEqual(seedRoles(0));
  });

  it("Light Modern", () => {
    expect(cssRoles('[data-theme="light"]')).toEqual(seedRoles(SEED_ORDER.length));
  });

  it("the light media fallback repeats Light Modern", () => {
    expect(cssRoles(':root:not([data-theme="dark"])')).toEqual(cssRoles('[data-theme="light"]'));
  });
});
