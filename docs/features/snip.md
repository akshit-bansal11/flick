# Snip

Capture part of your screen and do something with it: copy its text, take a screenshot, copy a colour, or record the screen. Each of these is a function with its own on/off switch and hotkey. Three more functions send what you capture to an AI model. They are separate and off by default.

## Functions and hotkeys

| Function | Default hotkey | What it does |
| --- | --- | --- |
| Copy text | `Alt+Shift+T` | Reads the text in the area with the OCR built into Windows, offline, and copies it. |
| Screenshot | `Alt+Shift+S` | Copies the area to the clipboard and saves it to the capture folder. |
| Copy colour | `Alt+Shift+C` | Click a pixel to copy its colour. |
| Record | `Alt+Shift+R` | Records the area to the capture folder. |
| Screenshot to AI | `Alt+Shift+A` | Sends the image to an AI model. Off by default. |
| Text to AI | none | Reads the text on this PC, then sends that text to an AI model. Off by default. |
| Recording to AI | none | Records, then sends the recording to an AI model. Off by default. |

Change or clear any hotkey in Settings > Snip. An empty hotkey means none; the function still has a row in Commands (`>`). Settings shows a clash between two bindings, including the launcher and Explain this hotkeys, and refuses to save it.

## Areas

Screenshot, Record and the AI functions each have an Area setting:

- **Rectangle:** drag over the screen.
- **Window:** pick a window. `Tab` switches between Rectangle and Window in the overlay.
- **Screen:** the whole monitor under the cursor, with no overlay.

A window screenshot shows whatever covers the window. A window recording shows only that window, even when something covers it.

In the overlay, the arrow keys move the selection 8 px (`Ctrl` for 1 px), `Shift+Arrow keys` resize it, `Enter` captures and `Esc` cancels. With no selection, `Enter` takes a centred rectangle that covers half of the screen.

## Screenshot

The image goes to the clipboard and to the capture folder as `shot-YYYYMMDD-HHMMSS.<ext>`. Formats: PNG (default), JPEG, WebP and BMP. JPEG quality is 1 to 100 (default 90). WebP is saved lossless, so the quality setting does not apply to it. The clipboard always gets the image itself.

## Copy colour

Formats: hex (default, for example `#1E90FF`), rgb and oklch.

## Record

- Area: Rectangle (default), Window or Screen. There is no length limit.
- Sound: none (default), mic (the default microphone), system (what your speakers play) or both. Without the device, the recording does not start.
- Format: MP4 with H.264 (default), MP4 with HEVC (smaller; needs an HEVC encoder on this PC) or WMV.
- Stop with the hotkey, `Esc` or a left click on the tray icon.
- The file is named `rec-YYYYMMDD-HHMMSS.<ext>` and is written while you record, so a crash or power cut keeps what was recorded up to then.

## Capture folder

Screenshots and recordings go to one folder. The installer asks for it. The default is `Pictures\Flick`. Change it any time in Settings > Snip. If the folder is inside the Flick install folder, the uninstaller can delete it with Flick, and Settings warns about this. Pick a folder outside it.

## AI functions

Turn them on in Settings > Snip. Each function has an editable prompt. `{language}` in a prompt becomes the "Translate into" language (English by default).

- **Text and screenshot** default to translating what was captured. The result shows next to the original.
- **Screenshot to AI** sends the image at full size.
- **Text to AI** reads the text on your PC and sends only the text. Text that looks like a secret is never sent.
- **Recording to AI** records like Record, always as MP4 with H.264, and sends the whole recording as recorded. It is sent only after you stop the recording yourself. A video cannot be checked for secrets.
- Each function uses the model picked for its role (Text, Image, Video) in Settings > Models. Nothing is sent until you run the function.

No model is bundled and no key is shipped. See [Security](../../SECURITY.md) for how keys are stored.

## Models

Settings > Providers adds a provider. Gemini and Groq are presets next to Anthropic, OpenAI, OpenRouter, Ollama, LM Studio and Custom. Flick asks each provider for its model list and fills in what the list does not report (images, video, effort levels, prices) from a built-in catalog. Where both know a fact, the provider's answer wins. A fact that could not be checked is left blank, not guessed.

Settings > Models has one picker per role: Ask, Translate, Snip text, Snip image and Snip video. Auto uses the cheapest model that can do the job (a role that needs images only considers models that take images). A model you pick yourself stays pinned and has no fallback. `?` (Ask) and `?=` (Translate) appear in the bar only after you add a provider.

The Ask keys are on the Models page and can be rebound: `Ctrl+T` next model, `Shift+Tab` next effort, `Ctrl+Shift+Tab` previous mode tab.

## What leaves your machine

- Copy text, Screenshot, Copy colour and Record never send anything.
- The AI functions send only what is described above, only when you run them, to the provider you set up.
- Keys are stored in Windows Credential Manager and never shown in the interface.

The screen capture stays inside the Flick process. Protected video (some streaming apps) captures as black.

## Turning it off

Snip is a feature module. Turn it off in Settings > Snip and its hotkeys are released and nothing is held in memory. Turn a single function off to release only its hotkey.

## Moving from Snipslate

Snip replaces the separate Snipslate app. On first run, Flick reads `%APPDATA%\Snipslate\settings.json` and the provider keys Snipslate saved in Windows Credential Manager (service `Snipslate`). Keys are copied into Flick only for a provider where Flick has no key yet. Snipslate's own entries are never deleted. A one-time notice lists what moved. Remove Snipslate yourself when you are happy with the result.

## Limits

- Windows only for now.
- Recognition quality depends on the installed Windows language packs and on how legible the text is. If none is installed, Flick says so.
- Secret detection is a heuristic. It can miss a secret or block harmless text.
