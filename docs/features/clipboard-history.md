# Clipboard history

Paste something you copied earlier, after `<` (Windows). Off by default. Everything stays on your PC: nothing is sent anywhere.

## Turn it on

Settings, Features, Clipboard history. From then on Flick saves the text you copy. Nothing copied before you turned it on is saved.

## How to use it

| Type | Result |
| --- | --- |
| `<` | Your saved copies, newest first, up to 16. |
| `<invoice` | Copies that contain every word you typed, any case. |

Each row shows the first line of the text, the program it was copied from and how long ago.

| Key | Action |
| --- | --- |
| `Enter` | Paste the text into the window you were in. |
| `Ctrl+Shift+C` | Copy the text without pasting. |
| `Delete` | Forget this copy (after moving the selection with an arrow key). |

## What is saved, and what never is

Saved: the copied text, the program name it came from (for example `notepad.exe`) and the time. Only text; images and files are not saved.

Never saved:

- Copies a program marks as private for clipboard history. Password managers do this, and so does Flick for its own copies and pastes. Flick does not even read that text.
- Copies from programs in the Ignored apps list.
- Text that looks like a password, secret or API key (the same check Explain this uses). The check is a heuristic: it can miss a secret and can skip harmless text.
- Text longer than 20,000 characters, and empty text.
- Anything copied while paused or while the feature is off.

Clipboard text is never written to the log, and picks are never remembered for ranking.

## Options

Settings, Features, Clipboard history:

| Option | Default | What it does |
| --- | --- | --- |
| Items kept | 100 (20 to 500) | Older copies beyond this number are deleted. Pinned copies are kept. |
| Pause | Off | Stops saving copies. Saved copies stay until you clear them. |
| Ignored apps | Empty | Program names whose copies are never saved, such as `keepassxc.exe` (with or without `.exe`, any case). |

## Where it is stored and how to clear it

Saved copies live in the `clip_history` table of `%LOCALAPPDATA%\Flick\store.db`, on this PC only.

- Delete one copy: select it after `<` and press Delete.
- Delete all copies: Clear clipboard history in the Clipboard history settings, or clear all history in Settings, General (that also clears clipboard history).
- Turning the feature off stops saving but keeps what was saved; clear it as above.

## Limits

- The list follows a clear made in Settings within a second, on the next search.
- Only plain text (`CF_UNICODETEXT`) is saved.

Off stops it: the clipboard watcher thread ends and the in-memory list is dropped.
