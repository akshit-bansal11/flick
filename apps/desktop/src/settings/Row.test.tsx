import { screen } from "@testing-library/react";
import { act, type ReactElement } from "react";
import { createRoot, type Root } from "react-dom/client";
import { afterEach, beforeEach, describe, expect, it } from "vitest";
import { SettingRow } from "./Row";

let root: Root | undefined;

function mount(row: ReactElement) {
  const container = document.body.appendChild(document.createElement("div"));
  root = createRoot(container);
  act(() => root?.render(row));
}

beforeEach(() => {
  Object.assign(globalThis, { IS_REACT_ACT_ENVIRONMENT: true });
});
afterEach(() => {
  act(() => root?.unmount());
  document.body.replaceChildren();
});

describe("SettingRow", () => {
  it("renders the label, description, value and control", () => {
    mount(
      <SettingRow label="Hotkey" description="Opens it." value="Alt+Space">
        <button type="button">Change</button>
      </SettingRow>,
    );
    expect(screen.getByText("Hotkey")).toBeTruthy();
    expect(screen.getByText("Opens it.")).toBeTruthy();
    expect(screen.getByText("Alt+Space")).toBeTruthy();
    expect(screen.getByRole("button", { name: "Change" })).toBeTruthy();
  });

  it("renders body content under the row", () => {
    mount(<SettingRow label="Folders" body={<ul aria-label="Folder list" />} />);
    expect(screen.getByRole("list", { name: "Folder list" })).toBeTruthy();
  });

  it("omits the description and control cell when there are none", () => {
    mount(<SettingRow label="Plain" />);
    expect(document.querySelector(".sr-desc")).toBeNull();
    expect(document.querySelector(".sr-ctl")).toBeNull();
  });
});
