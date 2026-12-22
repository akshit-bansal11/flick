# Flick user guide

Flick is a keyboard-first launcher for Windows 10 and 11. This guide covers every feature and setting you meet. For what Flick reads, stores and sends, see [DATA-AND-PERMISSIONS.md](DATA-AND-PERMISSIONS.md).

## First run

1. Start Flick. A welcome screen appears and offers an interactive tour. You can skip it and replay it later in Settings, General.
2. The welcome screen also offers AI servers it finds on your computer. Skip it to keep Ask off. Flick ships no models and no keys.
3. Press `Alt+Space` to open the bar.

If you used Snipslate, see [Moving from Snipslate](#moving-from-snipslate).

## The bar

Press `Alt+Space` (changeable) to show or hide the bar. Type to search. A prefix typed first in the empty bar narrows the search to one mode.

| Prefix | Mode | Sources |
| --- | --- | --- |
| `/` | Open | Apps, programs, recent files, files and folders (plain-language file requests too), grouped |
| `>` | Commands | System commands, Windows Settings pages, web shortcuts, media, ports and processes, quick capture, Snip, and any program or command you type |
| `=` | Calc | Math, units, currency, time zones and developer utilities |
| `?` | Ask | Your AI providers (never searches) |
| `?=` | Translate | Your AI providers (never searches) |
| `@` | Windows | Open windows |
| `;` | Snippets | Your saved text snippets |
| `<` | Clipboard | Clipboard history (off by default) |
| `:` | Emoji | Emojis and symbols |

These are the defaults. Change any of them in Settings, Prefixes: one or two symbols, and two modes cannot share one. The first time you type a prefix, a line under the bar says what it does. On Mac and Linux it shows in the line at the bottom of the window.

Text with no prefix searches apps, programs and every enabled feature that answers plain search (not files, windows, snippets, clipboard history, emojis or developer utilities). It ends with up to three "Search instead" rows: find files named your text, search the web with your first web shortcut, and Ask.

A prefix is offered only while a feature it needs is on. Above the results a tab strip shows All and one tab per prefix you can use. With more than six tabs, tabs you have not selected show only their prefix and the selected tab keeps its name. Backspace on an empty input leaves the mode. Pasting text that starts with a prefix enters that mode. Typing `?` and then `=` in the empty bar switches from Ask to Translate. Typing a link such as `github.com/x` or a path such as `C:\Users\me\Docs` adds an Open row. It opens only when you press Enter.

## Keys

| Key | Action |
| --- | --- |
| `Alt+Space` | Show or hide Flick (configurable). It replaces Windows' window menu; the hotkey picker warns about it. |
| `Up` / `Down` | Move the selection |
| `Enter` | Primary action (open, launch, ask, translate, focus a window, paste a snippet, a copy or an emoji) |
| `Ctrl+Enter` | Show location (Open) |
| `Ctrl+Shift+Enter` | Run as admin (Open: apps and exe/msi programs, when the result can. Commands: a typed command) |
| `Ctrl+Shift+C` | Copy: path in Open (files and folders), answer in Ask, Literal in Translate, the text without pasting in Snippets, Clipboard and Emoji. Enter copies a result in Calc and Commands |
| `Delete` | End a process, after arrowing to its row in Commands; `Enter` confirms. In Clipboard, forget the selected copy after arrowing to it |
| `Ctrl+P` | Pin or unpin an app or file |
| `Ctrl+1` to `Ctrl+9` | Go to Open, Commands, Calc, Ask, Translate, Windows, Snippets, Clipboard, Emoji |
| `Ctrl+W` | Close the selected window (Windows). In Settings, close Settings |
| `Ctrl+Tab` / `Ctrl+Shift+Tab` | Next / previous mode tab (next / previous page in Settings) |
| `Ctrl+T` | Next model (Ask) |
| `Shift+Tab` | Next effort (Ask): auto, then the model's levels |
| `Ctrl+Shift+X` | Remove the attached text or snip (Ask) |
| `Backspace` | On an empty input, leave the mode |
| `Esc` | Cancel a running answer, then clear the input, then hide |
| `Ctrl+,` | Open Settings |
| `F1` or `Ctrl+/` | Shortcut list |
| `Esc` or `Ctrl+W` | Close Settings |
| `PageDown` / `PageUp` | Next / previous tour step |

Flick hides on `Esc`, on focus loss, and after a successful launch.

## Open (`/`)

Fuzzy search of installed apps (including Store apps, as Start's All apps lists them), programs found by scanning your drives, and files and folders under the indexed roots. Typos are tolerated in app names. Each result offers Open, Open file location and Copy path, and Run as admin where it applies.

Plain-language requests work after `/`: `the invoice i downloaded last week` is parsed on your machine. Flick opens only a clear winner of a safe file type and lists the candidates otherwise. Decision engines (Laya, Kev, your AI provider, Jev) are optional and off by default. Details: [features/natural-language-finder.md](features/natural-language-finder.md), [features/programs.md](features/programs.md), [features/search.md](features/search.md).

Files you opened lately (from the Windows Recent folder) show first when their name matches what you type.

The empty bar lists recent picks. Pin up to 24 apps, files and folders with `Ctrl+P`.

## Commands (`>`)

- **System commands:** Lock, Sleep, Hibernate, Restart, Shut down, Sign out, Empty Recycle Bin, Restart Explorer, Wi-Fi on or off, Bluetooth on or off. Restart, Shut down, Sign out and Empty Recycle Bin need Enter twice within 3 seconds.
- **Any program or command:** type it as you would in Win+R, with arguments if it takes them: `pwsh`, `services.msc`, `code .`. Details: [features/system-commands.md](features/system-commands.md#run-any-program-or-command).
- **Windows Settings:** type a page name (`bluetooth`, `display`, `default apps`, `windows update`) to open that Settings page. `dark mode on`, `dark mode off` and `toggle dark mode` switch the theme.
- **Web shortcuts:** a keyword plus a query opens a URL. Defaults: `g` (Google), `yt` (YouTube), `gh` (GitHub), `amz` (amazon.in), `maps` (Google Maps), `wiki` (Wikipedia). Add, edit, remove and reorder them in Settings.
- **Ports and processes:** `port 3000` shows what holds a port. `proc node` searches processes. Arrow to a row, press `Delete`, then `Enter` to end it.
- **Media:** `play`, `pause`, `next`, `previous`, `now playing` work on any Windows player.
- **Quick capture:** `log 250 lunch #food`, `note ...`, `todo ...` go to an Obsidian daily note, a Markdown file, Notion or a webhook, once you set one up in Settings, Integrations.
- **Themes:** `theme` previews themes as you move through the list.
- **Snip:** Copy text, Screenshot, Copy colour, Record and the AI functions (Screenshot to AI, Text to AI, Recording to AI) that are switched on. Each row shows its hotkey.

## Calc (`=`)

Arithmetic, units (`2.5 kg to lb`), currency (`250 usd in inr`), time zones (`5pm ist in pst`, `1:30 indian to sydney`, `now in usa`; details: [features/time-zones.md](features/time-zones.md)) and number bases (`255 to hex`). Enter copies the result. Currency uses the European Central Bank daily reference rates, fetched at most once a day and cached. Offline, Flick uses the last cached rate and shows its age.

Developer utilities work here too: `uuid`, `uuid v7`, `ulid`, `password 24`, `b64 enc text`, `url enc text`, `sha256 text`, `ts 1700000000` and `json {...}`. Enter copies the result. Details: [features/dev-utilities.md](features/dev-utilities.md).

## Ask (`?`)

Streams an answer from the provider and model you pick. Every enabled provider and model is a mode: `Ctrl+T` switches the model and `Shift+Tab` switches the effort. If a provider fails, Flick falls back to the next one in your order, unless you pinned a model for Ask in Settings, Models. Ask needs a provider. Add one in Settings, Providers.

### Explain this

Select text in another app and press `Alt+Shift+Space`. Flick opens Ask with the text attached. Nothing is sent until you press Enter. Text that looks like a secret is blocked. Details: [features/explain-this.md](features/explain-this.md).

## Translate (`?=`)

Type `?=` and some text, then press Enter. Your AI provider returns a Natural and a Literal translation into the language set in Settings, Snip, Translate into. Nothing is sent while you type, and text that looks like a secret is blocked. Enter again copies Natural, `Ctrl+Shift+C` copies Literal, `Esc` stops a running request. `?=` works with Ask off. Details: [features/translate-text.md](features/translate-text.md).

## Windows (`@`)

Type `@` to list open windows, then a few letters of the title or program name. Enter brings the window to the front, `Ctrl+W` closes it. Details: [features/window-switcher.md](features/window-switcher.md).

## Snippets (`;`)

Type `;` to list your snippets, then a few letters of the name. Enter pastes the text where you were typing. Edit them in Settings > Prefixes > Snippets: name, keywords and text, then Save snippets. `Open snippets.toml` shows the file in Explorer. Placeholders in the text: `{date}`, `{time}`, `{clipboard}` and `{cursor}` (where the caret lands).

## Clipboard (`<`)

Off by default. Turn it on in Settings > Prefixes > Clipboard. Flick then saves the text you copy, on this PC only, and nothing is sent anywhere. Type `<` to list saved copies, then a few words to filter them. Enter pastes into the window you were in, `Ctrl+Shift+C` copies without pasting, and `Delete` forgets one copy after you arrow to it. Copies that programs mark as private (password managers), copies from ignored apps and text that looks like a secret are never saved. Clear every saved copy with Clear clipboard history in Settings > Prefixes > Clipboard. Details: [features/clipboard-history.md](features/clipboard-history.md).

## Emoji (`:`)

Type `:` and a name (`:smile`, `:arrow`, `:alt 169`) to find an emoji, a symbol or an Alt-code character. Enter pastes it into the window you were in and `Ctrl+Shift+C` copies it. Details: [features/emoji-and-symbols.md](features/emoji-and-symbols.md).

## Snip

Capture part of the screen and copy its text, take a screenshot, copy a colour or record. Each function has its own switch and hotkey. Full details: [features/snip.md](features/snip.md).

| Function | Default hotkey | Needs |
| --- | --- | --- |
| Copy text | `Alt+Shift+T` | Nothing. Works offline. |
| Screenshot | `Alt+Shift+S` | Nothing. Copies to the clipboard and saves to the capture folder. |
| Copy colour | `Alt+Shift+C` | Nothing. Hex, rgb or oklch. |
| Record | `Alt+Shift+R` | Nothing. Sound: none, mic, system or both. |
| Screenshot to AI | `Alt+Shift+A` | An AI provider. Off by default. |
| Text to AI | none | An AI provider. Off by default. |
| Recording to AI | none | An AI provider. Off by default. |

### Selecting

1. Press a Snip hotkey. For Rectangle or Window, Flick captures the monitor under the cursor and dims it. Screen takes the whole monitor at once.
2. Drag to select. Or use the keyboard: arrows move the selection 8 px (`Ctrl` for 1 px), `Shift+Arrows` resize it, `Tab` switches between Rectangle and Window, `Enter` captures, `Esc` cancels. `Enter` with no selection captures a centred rectangle that covers half the screen.

### Recording

Press the Record hotkey again, press `Esc`, or click the tray icon to stop. The file is written while you record, so a crash keeps what was recorded.

### Capture folder

Screenshots and recordings are saved in one folder. The installer asks for it. The default is `Pictures\Flick`. Change it in Settings > Snip. A folder inside the Flick install folder can be deleted by the uninstaller.

### AI functions

They are off by default. Turn each on in Settings > Snip and edit its prompt. Text and screenshot default to translating, and the result shows next to the original. The image, text or recording is sent as captured to the model picked for that role in Settings > Models, only when you run the function. A recording is sent only after you stop it. Text that looks like a secret is never sent.

### Hotkey clashes

Settings shows a clash between two bindings when you record a hotkey, and refuses to save it. Flick checks the launcher hotkey, the Explain this hotkey and every Snip hotkey against each other. A hotkey can also fail because another app already holds it. If a hotkey does nothing, pick another one. Clear a Snip hotkey to leave it unbound.

## Settings

Open with `Ctrl+,` or from the tray menu. Pages:

- **General:** launcher hotkey, launch at startup, updates (version, check now, daily check), index all drives, find programs on all drives, drives, excluded folders, indexed folders, history (clear history), indexes (reindex), tour.
- **Appearance:** colour scheme (system, dark or light), and one theme each for dark and light. Flick ships Dark Modern (dark, default) and Light Modern (light), plus Flick Dusk and Flick Day, more Flick themes, and ported editor themes with MIT, ISC, BSD or CC0 licences. You can import a VS Code colour theme file. Every theme is checked for 4.5:1 text contrast, and Flick raises a colour that misses. Details: [features/appearance.md](features/appearance.md).
- **Prefixes:** the symbol of each mode, and a switch for each feature and mode. Off means stopped.
- **Snip:** each function's on/off switch and hotkey, its area, formats and prompt, the capture folder, and Translate into (48 languages, English by default). The AI functions are off by default.
- **Providers:** add a provider and its key, set the order, refresh its model list. Keys are write-only. Flick shows only whether a key is present and its last four characters.
- **Models:** one picker per role (Ask, Translate, Snip text, Snip image, Snip video). Auto uses the cheapest model that can do the job; a model you pick stays pinned. The Ask keys are here too: `Ctrl+T` next model, `Shift+Tab` next effort, `Ctrl+Shift+Tab` previous mode tab, all rebindable.
- **Decision engine:** optional engines for the natural-language finder. Off by default.
- **Integrations:** Spotify, YouTube, Obsidian, a Markdown file, Notion and webhooks, for media and quick capture.
- **About:** version and update status.

## Providers

Settings, Providers lists presets for Anthropic, OpenAI, Gemini, Groq, OpenRouter, Ollama, LM Studio and other local servers, plus a Custom OpenAI-compatible endpoint. You choose, and nothing is on by default. A key is bound to the host you entered it for and is sent only over HTTPS to that host (plain HTTP only to `localhost` and `127.0.0.1`). Adding a key shows a warning and asks you to confirm.

Flick asks each provider for its model list and fills in images, video, effort levels and prices from a built-in catalog where the list does not say. Where both know a fact, the provider wins. `?` and `?=` appear in the bar only once a provider is added.

## Moving from Snipslate

Snipslate is now part of Flick as Snip. On the first run, Flick looks for Snipslate's data and copies what it can:

- **Settings** from `%APPDATA%\Snipslate\settings.json`: the provider and its model (only where Flick's own value is empty), the custom base URL (only if it is https, or http on this computer), the target language and Send as text only (only while Flick still has the default), and the Copy text and Translate hotkeys (only if they differ from the defaults, Flick's are still the defaults, and they do not clash).
- **Keys** from Windows Credential Manager (service `Snipslate`, users `Anthropic`, `OpenAI`, `OpenRouter` and `Custom`). A key is copied only when Flick has no key for that provider.
- **Never deleted.** Flick only reads Snipslate's file and entries. It never changes or deletes them. Remove Snipslate yourself when you are happy.

A one-time notice lists what moved and what was skipped, and why. It never shows a key. Flick then sets `general.snipslate_migrated = true` in its config so the migration does not run again.

If Snipslate is still running, its hotkeys (`Ctrl+Alt+C`, `Ctrl+Alt+T`) clash with Flick's. Quit Snipslate, or rebind one side.

## Updates

Settings > General > Updates shows your version, the last check and **Check now**. With "Check for updates daily" on, Flick also checks once a day while it runs, and notifies you once for each new version. Nothing downloads or installs until you click.

- **Windows:** **Install** (here or in the tray menu) downloads the update and restarts Flick. **What's new** opens the release page. Updates are signed, and Flick refuses one whose signature does not match.
- **Mac and Linux:** **Open release page** takes you to the download. Flick does not install updates itself there.

## Uninstall

Use Windows Settings, Apps. Flick's config is in `%APPDATA%\Flick` and its data in `%LOCALAPPDATA%\Flick`. Provider keys are in Windows Credential Manager under the service `flick`. Delete them from Credential Manager if you want them gone.
