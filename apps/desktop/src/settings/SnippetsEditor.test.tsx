import { fireEvent, screen } from "@testing-library/react";
import { act } from "react";
import { createRoot, type Root } from "react-dom/client";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import * as api from "./api";
import { SnippetsEditor } from "./SnippetsEditor";

vi.mock("./api", () => ({
  snippetsGet: vi.fn(),
  snippetsSave: vi.fn(),
  snippetsReveal: vi.fn(),
}));

let root: Root | undefined;

async function mount() {
  vi.mocked(api.snippetsGet).mockResolvedValue({
    path: "C:\\cfg\\snippets.toml",
    snippets: [
      { name: "Sig", text: "Regards", keywords: ["mail", "end"] },
      { name: "Today", text: "{date}" },
    ],
  });
  const container = document.body.appendChild(document.createElement("div"));
  root = createRoot(container);
  act(() => root?.render(<SnippetsEditor />));
  await act(async () => {});
}

const click = async (name: string) => {
  fireEvent.click(screen.getByRole("button", { name }));
  await act(async () => {});
};

beforeEach(() => {
  Object.assign(globalThis, { IS_REACT_ACT_ENVIRONMENT: true });
});
afterEach(() => {
  act(() => root?.unmount());
  document.body.replaceChildren();
  vi.resetAllMocks();
});

describe("SnippetsEditor", () => {
  it("renders the file path, the placeholders and each snippet", async () => {
    await mount();
    expect(screen.getByText("C:\\cfg\\snippets.toml")).toBeTruthy();
    expect(screen.getByText(/\{date\} \{time\} \{clipboard\} \{cursor\}/)).toBeTruthy();
    expect(screen.getByLabelText<HTMLInputElement>("Snippet 1 name").value).toBe("Sig");
    expect(screen.getByLabelText<HTMLInputElement>("Snippet 1 keywords").value).toBe("mail, end");
    expect(screen.getByLabelText<HTMLTextAreaElement>("Snippet 2 text").value).toBe("{date}");
  });

  it("adds, edits and deletes, then saves the list", async () => {
    await mount();
    await click("Add snippet");
    fireEvent.change(screen.getByLabelText("Snippet 3 name"), { target: { value: "Hi" } });
    fireEvent.change(screen.getByLabelText("Snippet 3 text"), { target: { value: "Hello" } });
    fireEvent.change(screen.getByLabelText("Snippet 1 text"), { target: { value: "Best" } });
    await click("Delete snippet 2");
    vi.mocked(api.snippetsSave).mockResolvedValue();
    await click("Save snippets");
    expect(api.snippetsSave).toHaveBeenCalledWith([
      { name: "Sig", text: "Best", keywords: ["mail", "end"] },
      { name: "Hi", text: "Hello", keywords: [] },
    ]);
    expect(screen.getByText("Saved.")).toBeTruthy();
  });

  it("blocks saving a snippet with empty text", async () => {
    await mount();
    fireEvent.change(screen.getByLabelText("Snippet 1 text"), { target: { value: " " } });
    await click("Save snippets");
    expect(api.snippetsSave).not.toHaveBeenCalled();
    expect(screen.getByRole("alert").textContent).toBe("Every snippet needs a name and text.");
    // Fixing the row clears the message without another Save.
    fireEvent.change(screen.getByLabelText("Snippet 1 text"), { target: { value: "Bye" } });
    expect(screen.queryByRole("alert")).toBeNull();
  });

  it("shows a save error", async () => {
    await mount();
    vi.mocked(api.snippetsSave).mockRejectedValue({ message: "disk full" });
    await click("Save snippets");
    expect(screen.getByRole("alert").textContent).toBe("disk full");
  });

  it("turns Save off when the file failed to load, so it is never overwritten", async () => {
    const message = "C:\\cfg\\snippets.toml: snippets.toml is not valid TOML: line 1";
    vi.mocked(api.snippetsGet).mockRejectedValue({ message });
    const container = document.body.appendChild(document.createElement("div"));
    root = createRoot(container);
    act(() => root?.render(<SnippetsEditor />));
    await act(async () => {});
    const save = screen.getByRole<HTMLButtonElement>("button", { name: "Save snippets" });
    expect(save.disabled).toBe(true);
    expect(screen.getByRole("alert").textContent).toContain(message);
    expect(screen.getByRole("alert").textContent).toContain("Saving is off");
    await click("Save snippets");
    expect(api.snippetsSave).not.toHaveBeenCalled();
  });

  it("opens the file", async () => {
    await mount();
    vi.mocked(api.snippetsReveal).mockResolvedValue();
    await click("Open snippets.toml");
    expect(api.snippetsReveal).toHaveBeenCalledOnce();
  });
});
