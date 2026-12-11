# Snip

Select an area of your screen and Flick reads it. Copy the text, translate it, ask a question about it, or pick a colour from it. Copy text is offline and on by default. Translate and Ask need an AI provider.

## Modes and hotkeys

| Mode | Default hotkey | What it does | Needs |
| --- | --- | --- | --- |
| Copy text | `Ctrl+Alt+C` | Reads the text in the area and copies it | Nothing. Works offline. |
| Translate | `Ctrl+Alt+T` | Reads the text and shows the original with a natural and a literal translation into your target language (English by default), each with its own Copy | An AI provider |
| Ask about this snip | `Ctrl+Alt+A` | Opens the bar in Ask with the snip attached | An AI provider |
| Pick colour | none | A loupe shows the pixels under the cursor; Enter copies the hex. The card shows hex, rgb and oklch. | Nothing |

Every hotkey can be changed in Settings, Snip. Settings shows a clash between two bindings (including the launcher and Explain this hotkeys) and refuses to save it. Pick colour has no default hotkey: open the bar, type `>` and choose it.

## How to use it

1. Press a Snip hotkey. Flick captures the monitor under your cursor and dims it.
2. Select the area. Drag with the mouse, or use the keyboard:
   - `Arrow keys` move the selection 8 px; with `Ctrl`, 1 px.
   - `Shift+Arrow keys` resize it.
   - `Tab` changes mode.
   - `Enter` snips. With no selection yet it snips a centred rectangle covering half of the screen.
   - `Esc` cancels and closes the overlay.
3. A result card appears next to the selection. Press `Esc` to close it.

Every card has Copy image and Save PNG. Save PNG writes to the folder set in Settings, Snip.

## Offline text recognition

Copy text uses the text recognition built into Windows. It runs on your machine and sends nothing anywhere. It reads the languages you have installed in Windows. If none is installed, Flick says so and links to Settings, Time and language, Language and region, where you can add one.

If a snip finds no text, try a larger area or zoom the source in first.

## What leaves your machine

- Copy text and Pick colour never send anything.
- Translate sends the recognised text to the provider you set up, or the image when that model can read images and "Send as text only" is off. Nothing is sent before you start it.
- Ask about this snip shows the snip size and the recognised text in the bar first. Nothing is sent until you press `Enter`.
- If the text looks like a secret or an API key, Flick blocks the send and says why. Snip a smaller area.
- A model that cannot read images gets the recognised text instead of the image, and the card says so.
- Keys are stored in Windows Credential Manager and are never shown in the interface. See [Security](../../SECURITY.md).

The screen capture stays inside the Flick process. The overlay window draws a dim layer over your live desktop and only sends back the rectangle you chose.

Protected video (some streaming apps) captures as black. Flick tells you; pause the video or use a screenshot instead.

## Turning it off

Snip is a feature module. Turn it off in Settings, Snip and its hotkeys are released and nothing is held in memory.

## Moving from Snipslate

Snip replaces the separate Snipslate app. On first run, Flick reads `%APPDATA%\Snipslate\settings.json` and the provider keys Snipslate saved in Windows Credential Manager (service `Snipslate`). Keys are copied into Flick only for a provider where Flick has no key yet. Snipslate's own entries are never deleted. A one-time notice lists what moved. Remove Snipslate yourself when you are happy with the result.

## Limits

- Windows only.
- Recognition quality depends on the installed Windows language packs and on how legible the text is.
- Secret detection is a heuristic. It can miss a secret or block harmless text.
