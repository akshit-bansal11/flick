# Window switcher

Switch to an open window after `@` (Windows). Everything runs on your machine.

## How to use it

| Type | Result |
| --- | --- |
| `@` | Your open windows, front-most first, up to 16. |
| `@code` | Windows whose title or program name matches. |

Each row shows the window title and the program name, with "Minimised" when the window is minimised.

| Key | Action |
| --- | --- |
| `Enter` | Bring the window to the front. A minimised window is restored first. |
| `Ctrl+W` | Close the window. The program may still ask to save. The row leaves the list. |

## What is listed

Visible windows with a title, as the taskbar shows them. Windows on other virtual desktops, tool windows and Flick itself are left out.

## Limits

- The list refreshes when you type, at most every 0.75 seconds.
- If a window is gone when you pick it, the launcher stays open and says "That window is gone."
- If Windows refuses to bring a window to the front, the launcher says so.
- Picks are never remembered, and window titles are not logged.

Turn it off in Settings, Features (Window switcher). Off stops it and drops the window list.
