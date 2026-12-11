import { screen } from "@testing-library/react";
import { act } from "react";
import { createRoot, type Root } from "react-dom/client";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { OnOff } from "./OnOff";

let root: Root | undefined;

function mount(checked: boolean, onChange: (next: boolean) => void, disabled?: boolean) {
  const container = document.body.appendChild(document.createElement("div"));
  root = createRoot(container);
  const el = <OnOff checked={checked} onChange={onChange} label="Launch" disabled={disabled} />;
  act(() => root?.render(el));
}

beforeEach(() => {
  Object.assign(globalThis, { IS_REACT_ACT_ENVIRONMENT: true });
});
afterEach(() => {
  act(() => root?.unmount());
  document.body.replaceChildren();
});

const toggle = () => screen.getByRole<HTMLInputElement>("switch", { name: "Launch" });

describe("OnOff", () => {
  it("is a labelled switch showing On when checked", () => {
    mount(true, () => {});
    expect(toggle().checked).toBe(true);
    expect(screen.getByText("On")).toBeTruthy();
  });

  it("shows Off when unchecked", () => {
    mount(false, () => {});
    expect(toggle().checked).toBe(false);
    expect(screen.getByText("Off")).toBeTruthy();
  });

  it("calls onChange with the other side", () => {
    const onChange = vi.fn();
    mount(false, onChange);
    act(() => toggle().click());
    expect(onChange).toHaveBeenLastCalledWith(true);
    act(() => root?.unmount());
    mount(true, onChange);
    act(() => toggle().click());
    expect(onChange).toHaveBeenLastCalledWith(false);
  });

  it("does nothing when disabled", () => {
    const onChange = vi.fn();
    mount(true, onChange, true);
    act(() => toggle().click());
    expect(toggle().disabled).toBe(true);
    expect(onChange).not.toHaveBeenCalled();
  });
});
