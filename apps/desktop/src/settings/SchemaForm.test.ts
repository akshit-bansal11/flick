import { describe, expect, it } from "vitest";
import { numberError } from "./SchemaForm";
import type { Field } from "./types";

const field = (step: number): Field => ({
  key: "n",
  label: "Days",
  help: "",
  kind: { type: "number", min: 1, max: 90, step },
  default: 7,
  restart: false,
});

describe("numberError", () => {
  it("rejects a fraction where the step is whole, which Rust would truncate", () => {
    expect(numberError(field(1), 7.5)).toBe("Days: enter a whole number");
    expect(numberError(field(1), 7)).toBeNull();
  });

  it("accepts a fraction where the step allows one", () => {
    expect(numberError(field(0.1), 7.5)).toBeNull();
  });

  it("still rejects non-numbers and out-of-range values", () => {
    expect(numberError(field(1), Number.NaN)).toBe("Days: enter a number");
    expect(numberError(field(1), 91)).toBe("Days: must be between 1 and 90");
  });
});
