import { act, createElement } from "react";
import { createRoot } from "react-dom/client";
import { describe, expect, it } from "vitest";
import { numberError, SchemaForm } from "./SchemaForm";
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

describe("SchemaForm", () => {
  it("renders a long-text field as a textarea with its placeholder", () => {
    const prompt: Field = {
      key: "ai_text_prompt",
      label: "Prompt",
      help: "",
      kind: { type: "longText", placeholder: "Translate into {language}." },
      default: "",
      restart: false,
    };
    Object.assign(globalThis, { IS_REACT_ACT_ENVIRONMENT: true });
    const container = document.body.appendChild(document.createElement("div"));
    const root = createRoot(container);
    const props = {
      fields: [prompt],
      options: { ai_text_prompt: "Hi" },
      onSave: async () => {},
    };
    act(() => root.render(createElement(SchemaForm, props)));
    const area = container.querySelector("textarea");
    expect(area?.getAttribute("aria-label")).toBe("Prompt");
    expect(area?.getAttribute("placeholder")).toBe("Translate into {language}.");
    expect(area?.value).toBe("Hi");
    act(() => root.unmount());
    container.remove();
  });
});
