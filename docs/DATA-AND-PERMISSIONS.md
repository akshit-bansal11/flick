# Data and permissions

What Flick reads, stores and sends, and what each window may do. Everything here was checked against the code at the 1.0.0 remake. Flick has no telemetry, no account and no sign-in.

## Where data lives

| What | Where |
| --- | --- |
| Settings | `%APPDATA%\Flick\config.toml`. Written atomically. |
| Imported themes | `themes\<name>.json` in the config folder |
| History and caches (SQLite) | `%LOCALAPPDATA%\Flick\store.db` |
| Logs | `%LOCALAPPDATA%\Flick\logs\app.log` (rotates to `app.log.1`) |
| App index cache | Flick's cache folder, `apps.json` |
| Secret metadata | `%LOCALAPPDATA%\Flick\secret_meta.json` and the `secret_meta` table: name, host, when added, when last used. Never the key. |
| API keys and tokens | Windows Credential Manager. Service `flick`. User name `provider.<id>@<host>` (for example `provider.openrouter@openrouter.ai`). Engines use `engine.<id>@<host>` and integrations `integration.<id>@<host>`. |
| Snippets | `%APPDATA%Flicksnippets.toml`, next to `config.toml`. A plain text file you can edit. |
| Snip PNGs | `Pictures\Flick\snip-YYYYMMDD-HHMMSS.png`, only when you press Save PNG |

`store.db` has six tables: `frecency` (item key, kind, score, use count, last used), `prefix_learning` (prefix and item counts), `nl_cache` (natural-language finder choices: your phrase, the chosen path, the engine), `rate_cache` (currency rates), `clip_history` (clipboard history, empty unless you turn it on: copied text, source program name, time, pinned) and `secret_meta`. Frecency and prefix learning can be turned off, and history can be cleared in Settings, General. Clearing all history there also deletes clipboard history.

The prefixes whose one-time hint was already shown are kept as mode names only, never text you typed: on Windows in the app's WebView local storage, on Mac in `~/Library/Application Support/Flick/prefix-hints`, on Linux in `$XDG_DATA_HOME/flick/prefix-hints`. Losing it only shows a hint again.

Keys are never written to `config.toml`, SQLite, logs, crash output, fixtures or snapshots. Logs and the panic hook mask key-like patterns and every stored secret value (ADR-011).

## What each feature reads, stores and sends

| Feature | Reads | Stores | Sends, and where |
| --- | --- | --- | --- |
| Open (`/`) | App list, Start menu, program folders on your drives, file names under the indexed roots | Index cache, frecency, pins | Nothing |
| Plain-language finder | The text you type, file names and parent folders | Your phrase and the chosen path in `nl_cache` | Nothing by default. With an engine you turned on (Laya, Kev, Jev or your provider): file names and parent folders, never file contents, never keys. |
| Commands (`>`) system commands | Nothing beyond what you run | Nothing | Nothing |
| Web shortcuts | The keyword and query | The shortcut list in config | Opens your browser at the URL. Flick makes no request. |
| Ports and processes | Local port and process lists | Nothing | Nothing |
| Media controls | The Windows media session (title, artist, state) | Nothing | Nothing. Spotify and YouTube are optional links that use your own keys. |
| Calc (`=`) | Your expression | Cached currency rates | `www.ecb.europa.eu` for daily reference rates, at most once a day. No part of your expression is sent. |
| Ask (`?`) | Your question, and any attached text or snip | No question history in `store.db` | Your chosen provider, over HTTPS. See Providers. |
| Windows (`@`) | The list of open windows: title, program name and whether it is minimised, read when you type | Nothing. The list is held in memory and dropped when the feature is off. | Nothing. Titles are not logged. |
| Developer utilities (`=`) | What you type after a command such as `uuid`, `b64`, `sha256`, `ts` or `json` | Nothing | Nothing. Random values come from the operating system. |
| Snippets (`;`) | `snippets.toml`; the clipboard text, only when you pick a snippet that contains `{clipboard}` | Your snippets in `snippets.toml`. Nothing else. | Nothing. The pasted text goes to the program you were in. See Paste below. |
| Emoji (`:`) | Emoji and symbol names compiled into Flick | Nothing. Recently used characters stay in memory until Flick quits or the feature is turned off. | Nothing. The data is not downloaded at run time. |
| Recent files (in Open) | The names of shortcuts in Windows' own Recent folder (`%APPDATA%\Microsoft\Windows\Recent`) | Nothing. The newest 300 are held in memory and dropped when the feature is off. | Nothing |
| Run a command (in Commands) | File names in the `PATH` folders and the App Paths registry keys, to know which names Windows can run | Nothing. What you type is not saved in usage history. | Nothing. Windows starts what you typed when you press Enter. |
| Windows Settings and dark mode (in Commands) | Nothing beyond what you run | Nothing. Dark mode writes the Windows personalisation setting for apps and the system. | Nothing. Opening a page asks Windows to open it. |
| Translate (`?=`) | The text you type or paste, up to 4,000 characters | Nothing. The text is not logged and not stored. | Your text, to your chosen AI provider over HTTPS, only when you press Enter. Never while you type. Secret-looking text is blocked. |
| Explain this | The selected text, through UI Automation, or the clipboard when an app does not support it | Nothing. The clipboard text is restored after capture. | Nothing until you press Enter. Then to your Ask provider. Secret-looking text is blocked. |
| Clipboard history (`<`) | Off by default. When on and not paused: the clipboard text and the name of the program that copied it, on each copy | Copied text, program name and time in `clip_history`, up to the Items kept limit (100 by default). Never stored: copies a program marks as private for clipboard history (password managers, Flick's own copies; that text is not even read), copies from Ignored apps, secret-looking text, text over 20,000 characters, images and files. Delete one row with Delete, or all with Clear clipboard history in Settings, Prefixes, Clipboard, or Settings, General. | Nothing. Clipboard text is never logged. |
| Quick capture | What you type after `log`, `note` or `todo` | Nothing in Flick | The target you set: an Obsidian vault, a Markdown file, Notion or a webhook |
| Snip | The monitor under the cursor, at the moment of the hotkey | Nothing on disk, except a PNG when you press Save PNG. The capture is held in memory until you close the card or start a new snip. | See below. |
| Updates | Your version | `update.json`: last check time, and the newer version found with its release page | GitHub, to look up the latest release once a day (Windows and Mac: the GitHub API; Linux: `latest.json`) and whenever you press Check now. The daily check is off with "Check for updates daily". Windows downloads the installer only when you press Install. |
| Integrations (Spotify, YouTube, Notion) | What you connect | Tokens in Credential Manager | The service you connected, only when you use it |

### Snip in detail

- **Screen pixels stay in Rust.** The hotkey captures the monitor in the Flick process. The overlay window is a transparent layer over your live desktop. It receives no screen pixels and sends back a rectangle. Cropping, OCR, colour reads, clipboard writes and sending all happen in Rust (ADR-017). The pixel loupe returns 81 hex colours, not an image.
- **Copy text** runs the OCR built into Windows on your machine. Nothing leaves it.
- **Pick colour** and **Copy image** send nothing.
- **Translate** sends the recognised text to your provider, or the cropped image when the model can read images and Send as text only is off. A model that cannot read images gets the text, and the card says so.
- **Ask about this snip** puts the snip's size and recognised text in the bar before anything is sent. Nothing is sent until you press Enter.
- **Secret blocking.** If the recognised text looks like a secret or an API key, the send is blocked with a message. The check is a heuristic. It can miss a secret and can block harmless text.
- **Capture lifetime.** A stored snip is dropped when a new capture starts.
- **Off means stopped.** With Snip off, no hotkeys are registered and no buffers are held.

### Providers

A provider key is bound to the host it was entered for. It is sent only over HTTPS to that host. Plain HTTP is allowed only to `localhost` and `127.0.0.1`. Authenticated requests do not follow redirects. Changing a provider's host removes its stored key. The interface can write a key and ask whether one is present. It cannot read one back. Model output is rendered as sanitized Markdown with raw HTML off and no remote images, and it can never trigger an action.

### Snipslate migration

On the first run Flick reads `%APPDATA%\Snipslate\settings.json` and Credential Manager entries with service `Snipslate`. It copies keys only for providers where Flick has none. It never changes or deletes Snipslate's data. See ADR-021.

## Tauri capabilities per window

The WebView makes no network calls. Its content security policy is `default-src 'self'; connect-src ipc: http://ipc.localhost; img-src 'self' data:; script-src 'self'; style-src 'self' 'unsafe-inline'; font-src 'self'`. Each window may call only the commands its capability file lists (`apps/desktop/src-tauri/capabilities/`). Commands not listed are refused for that window.

**launcher** (`default.json`): event listen and unlisten, and these commands: report shown, hide launcher, open settings, tray action, search, home items, toggle pin, launch, item action (close a window, forget a clipboard copy), reveal, copy path, copy text, open link, web search, run system command, ask stream, cancel ask, translate text and cancel it, clear ask attachment, list and set thinking mode, set effort, get and complete first run, probe providers, list themes, set appearance, take migration notice.

**settings** (`settings.json`): event listen and unlisten, close window, and the settings commands: open settings, open link, get and set settings, appearance, roots, program skip, clear history, list and toggle features and modes, feature options, prefixes (get, set), providers (list, set, order, refresh models, probe), decision engines, integrations (including Spotify connect and disconnect, test capture target), secrets (set, delete, test, list), reindex, first run, tutorial, about, pause hotkeys, theme import (preview, save, delete), snippets (get, save, reveal) and clear clipboard history.

**snip** (`snip.json`): event listen and unlisten, and only these commands: open settings, snip session, get appearance, snip OCR, translate, ask, colour, loupe, copy text, copy image, save PNG and close. It has no provider, secret or settings commands.

No window may read a key. There is no command that returns one.

## What Flick does not do

- No telemetry, analytics or crash reporting.
- No network call on the keystroke path.
- No bundled model, no default provider, no account.
- No access to file contents by the decision engines, only file names and parent folders.
