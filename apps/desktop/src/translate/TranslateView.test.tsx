import { act } from "react";
import { createRoot, type Root } from "react-dom/client";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { initialState, type TranslateState } from "../launcher/reducer";
import { TRANSLATE_HINT, TranslateView } from "./TranslateView";

let root: Root | undefined;
const idle = initialState().translate;
const done: TranslateState = {
  ...idle,
  status: "done",
  token: 1,
  text: "hola amigo",
  result: {
    source: "hola amigo",
    sourceLanguage: "Spanish",
    target: "English",
    strict: "hello friend",
    conversational: "hi, mate",
    provider: "ollama",
    model: "llama3.2",
    textOnly: false,
  },
};
const render = (translate: TranslateState, copied = false, onCopy = vi.fn()) => {
  const c = document.body.appendChild(document.createElement("div"));
  root = createRoot(c);
  act(() => root?.render(<TranslateView translate={translate} copied={copied} onCopy={onCopy} />));
  return c;
};

beforeEach(() => Object.assign(globalThis, { IS_REACT_ACT_ENVIRONMENT: true }));
afterEach(() => {
  act(() => root?.unmount());
  document.body.replaceChildren();
});

describe("TranslateView", () => {
  it("says nothing is sent before Enter", () => {
    expect(render(idle).textContent).toBe(TRANSLATE_HINT);
  });

  it("shows natural, literal, the languages and the disclosure", () => {
    const c = render(done);
    const text = c.textContent ?? "";
    for (const part of [
      "Into English",
      "Original · Spanish",
      "hola amigo",
      "hi, mate",
      "hello friend",
      "ollama",
      "llama3.2",
    ]) {
      expect(text).toContain(part);
    }
  });

  it("copy buttons copy their own rendering and show Copied on that one only", () => {
    const onCopy = vi.fn();
    const c = render({ ...done, copiedPart: "literal" }, true, onCopy);
    const natural = c.querySelector<HTMLButtonElement>('[aria-label="Copy natural"]');
    const literal = c.querySelector<HTMLButtonElement>('[aria-label="Copy literal"]');
    act(() => natural?.click());
    act(() => literal?.click());
    expect(onCopy.mock.calls).toEqual([["natural"], ["literal"]]);
    const on = (b: HTMLButtonElement | null) =>
      b?.querySelectorAll(".snip-face-part--off")[0]?.textContent === "Copy";
    expect(on(literal)).toBe(true);
    expect(on(natural)).toBe(false);
  });

  it("shows the secret and offline errors as sentences", () => {
    for (const message of [
      "The text looks like a secret or API key, so it was not sent.",
      "You're offline. The text was not sent.",
    ]) {
      const c = render({ ...idle, status: "error", error: message, errorCode: "x" });
      expect(c.textContent).toBe(message);
      act(() => root?.unmount());
    }
  });

  it("shows a placeholder while the request is in flight", () => {
    const c = render({ ...idle, status: "busy", token: 1, text: "hola" });
    expect(c.textContent).toContain("Translating");
  });
});
