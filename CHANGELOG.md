# Changelog

All notable changes to Flick are documented here. The format follows [Keep a Changelog 1.1.0](https://keepachangelog.com/en/1.1.0/), and the project follows [Semantic Versioning](https://semver.org/spec/v2.0.0.html). This file is written by hand. `scripts/release.ps1` requires a `## [version]` section for the release.

## [Unreleased]

## [1.0.2] - 2026-12-22

### Added

- Settings > General has an Updates section: your version, when Flick last checked, and Check now.
- Windows: install an update from Settings, with download progress, or read what is new first.
- Mac and Linux: when a newer release exists, Settings offers its release page.

### Changed

- Windows: the daily update check runs while Flick runs, even if you never open the bar. Nothing installs without a click.

## [1.0.1] - 2026-12-21

### Added

- Windows: `>` runs any program or command you type, the way Win+R does: `> pwsh`, `> services.msc`, `> code .`. A name Windows knows ranks above near matches; anything else is the last row, so a misspelt command still finds its own. Ctrl+Shift+Enter runs it as administrator. Typed commands are never saved in usage history. Turn it off in Settings > Prefixes > Commands.
- Change the prefixes in Settings > Prefixes. A prefix is one or two symbols, the defaults stay as they were, and two modes can never share one.
- The first time you type a prefix, a line under the bar says what it does, such as "@ searches open windows". Each one shows once.

### Changed

- The empty bar names what the main prefixes do ("/ files · > commands · = math · ? ask · @ windows") instead of listing bare symbols.

### Fixed

- Windows: the bar no longer closes by itself the first time you open it after starting something from it.
- All apps: row shortcuts such as Ctrl+W (Cmd+W on Mac), and on Windows run as administrator, no longer act on a row from before your last keystroke.
- Copy text keeps list numbers on the same line as their text, joins lines split by coloured words, and drops the space before full stops (Windows).

## [1.0.0] - 2026-12-17

Flick 1.0.0 is the first release of the remake, for Windows, Mac and Linux, and the first from this repository. It replaces every earlier 1.0.0 build (2026-10-27, 2026-12-04 and 2026-12-06) and folds the separate app Snipslate into Flick as Snip. The version number is the same, so installs of an earlier 1.0.0 do not update to this one. Install it fresh.

### Added

- Flick for Mac: a native app for macOS 13 or later (Intel and Apple Silicon), downloaded as `Flick-<version>-mac.zip`. It is ad hoc signed and not notarised, so the first open goes through right-click > Open or System Settings > Privacy & Security > Open Anyway. Untested: nobody has run it on a real Mac; it is compiled and unit-tested in CI only.
- Flick for Linux: a native app for x64 and arm64, downloaded as `Flick-<version>-linux-x64.tar.gz` or `Flick-<version>-linux-arm64.tar.gz`, installed with `sudo ./install.sh`. On Wayland, bind `flick --toggle` to a key for the hotkey. Untested: nobody has run it on a real Linux machine; it is compiled and unit-tested in CI only.
- Website at https://flicksearch.app and a support address, support@flicksearch.app, shown in Settings > About, on the site and in the README. The About page's Docs link now opens https://flicksearch.app/docs.
- Translate after `?=`: type text and press Enter to get a Natural and a Literal translation from your AI provider, into Snip's target language. Nothing is sent while you type, secret-looking text is blocked, Enter again copies Natural and Ctrl+Shift+C copies Literal. Works with Ask off.
- Clear clipboard history: a button in Settings > Prefixes > Clipboard deletes every saved entry after a confirm step.
- Clipboard history after `<`, off by default: text you copy is kept on this PC only, Enter pastes, Ctrl+Shift+C copies, Delete forgets. Password-manager copies, ignored apps and secret-looking text are never saved. Options: pause, items kept, ignored apps. Clearing all history in Settings also clears it.
- Window switcher after `@`: list open windows, Enter to switch, Ctrl+W to close.
- Recent files in Open: the three newest files you opened whose name matches show first.
- Windows Settings in Commands: open any Settings page by name and switch dark mode on, off or back.
- Snippets after `;`: saved text with `{date}`, `{time}`, `{clipboard}` and `{cursor}`, kept in `snippets.toml` next to `config.toml`.
- Snippets editor in Settings > Prefixes: add, edit and delete snippets, save them, or open `snippets.toml` in Explorer.
- Emoji and symbols after `:`: search by name, paste with Enter, look up Alt codes.
- Developer utilities after `=`: UUID v4 and v7, ULID, passwords, base64, URL encoding, SHA-256 and SHA-512, timestamps and JSON formatting.

- Snip, a feature module in the new `crates/snip` crate. Each function has its own on/off switch and rebindable hotkey. Area is Rectangle, Window or Screen.
  - Copy text (`Alt+Shift+T`) reads the text with the OCR built into Windows, offline, and copies it.
  - Screenshot (`Alt+Shift+S`) copies the area to the clipboard and saves it to the capture folder as PNG (default), JPEG, WebP (lossless) or BMP.
  - Copy colour (`Alt+Shift+C`) copies the colour of a pixel as hex (default), rgb or oklch.
  - Record (`Alt+Shift+R`) records the area to the capture folder as MP4 (H.264, default), MP4 (HEVC) or WMV, with no sound, the microphone, system sound or both. Stop with the hotkey, `Esc` or a click on the tray icon. The file is written while recording, so a crash keeps the recording.
  - AI functions, separate from the plain ones and all off by default: Screenshot to AI (`Alt+Shift+A`), Text to AI and Recording to AI (no default hotkey). Each has an editable prompt. Text and screenshot translate by default and show the result next to the original. Media is sent as captured to the model picked for that role. A recording is sent only after you stop it.
- Capture folder: the installer asks for it, with a warning that the uninstaller can delete a folder inside the Flick folder. Change it in Settings > Snip.
- Models: Flick detects each provider's models and merges a built-in catalog (images, video, effort levels, prices) with the API's data, the API winning. Defaults are the cheapest model that can do each role. The Models page has a picker per role. `?` and `?=` appear only once a provider is added. Gemini and Groq presets.
- Images and video in provider requests: Anthropic image blocks, and OpenAI-compatible image and video data URLs, sent as given.
- Settings page for Snip: each function's switch, hotkey, area, formats, prompt, the capture folder and target language.
- Hotkey clash check across the launcher, Explain this and every Snip hotkey. Settings shows the clash and refuses to save it.
- One-time migration from Snipslate on first run: settings and provider keys are copied, Snipslate's own keys are never deleted, and a notice lists what moved.
- Flick Dusk and Flick Day themes, authored in OKLCH. The theme engine parses `oklch(L C H)` seeds and lifts any role that misses its contrast target.
- `packages/tokens`, one CSS token scale shared by the app and the site. A test checks that its palette equals the Rust seeds.
- A redesigned bar with a short arrival motion (6 px drop and fade over 120 ms) and a frame-to-card morph for Snip results.
- A rebuilt site in `apps/web`: landing page, Snip docs, download page with hash checks, metadata, robots and sitemap, with Playwright and axe tests.
- Automated checks run on every change, including a scan for committed secrets.
- Release workflow that builds the installer and a portable exe, writes `SHA256SUMS.txt`, signs it with minisign, attests build provenance, and prepares winget manifests. The signing jobs wait for the owner's approval; a tag publishes, a manual run makes a private draft.
- CONTRIBUTING, SECURITY, CODE_OF_CONDUCT, a user guide and a data and permissions guide.
- Calc (`=`) converts times between any places: cities (`9am new york to india`), countries and their people (`1:30 indian to sydney`, `5pm japan in uk`), full zone names (`17:30 asia/kolkata to london`) and the usual abbreviations (`5pm ist in pst`). A country with several time zones shows one row per zone, such as `now in usa` giving Eastern (New York), Central (Chicago) and the rest. A time without am or pm is read as 24-hour time and the row says so. A time without a place is your computer's time (`1:30 to sydney`); it used to be UTC.

### Changed

- Ask keys can be rebound in Settings > Models: `Ctrl+T` next model, `Shift+Tab` next effort, `Ctrl+Shift+Tab` previous mode tab.
- Providers: Translate and the Snip AI functions go through the same provider hub, order, fallback and Credential Manager vault as Ask. A model you pick for a role is pinned and has no fallback.
- Providers: Translate and Ask about this snip go through the same provider hub, order, fallback and Credential Manager vault as Ask.
- Ask in the bar and Settings use one button system and the shared tokens. The first-run welcome and the tour include Snip.
- The tagline is "Flick to anything."
- Dependency security updates: next 16.5.0, url 2.5.9, rusqlite 0.43, cookie 0.18.3.
- Settings is redesigned: a sidebar with an icon for each page, a header on every page, titled sections with one card of rows each, a description under every setting, real on/off switches and sentence-case buttons, in the sans face. Hotkeys show as keycaps. Appearance picks themes from a tile grid, and Light, Dark and System are one segmented control. First run and the tour match.
- The default theme is now Dark Modern when your system is dark and Light Modern when it is light, the VS Code themes with their blue accent, on Windows, Mac, Linux and the website. If you never picked a theme, Flick switches to them. Flick Dusk and Flick Day remain in Settings > Appearance, and a theme you picked stays picked.

### Removed

- The Projects prefix (`@`) and its feature. `@` now lists open windows.
- The old `feat/`, `fix/`, `up/` commit prefix scheme.
- Snipslate's own client, provider list and keyring service. Its prompt and reply parser moved into `crates/snip`.
- Ask about this snip (`Ctrl+Alt+A`), Snip Translate and the Snip modes (Tab switches the function, not a mode). Screenshot to AI (`Alt+Shift+A`) and Text to AI replace them; Translate is the default prompt of the text and screenshot AI functions.
- Save PNG on the result card, and the Send as text only setting. Screenshots are saved to the capture folder as they are taken.
- Unused dependencies, including `motion` on the site.

### Fixed

- Linux: a recording that fails to start for any reason now says so and lets the next snip open, a failed Copy result keeps the AI answer on screen and reports the copy failure separately, Esc closes a snip opened during a recording before it stops the recording, and the AI result cards are announced to screen readers.
- Linux: the bar shown once when no global hotkey exists no longer hides again at once, opens on the monitor under the pointer on X11, and a launch that cannot make its socket now says so; the update timer stops while update checks are off, a failed check retries instead of waiting a day, and an unreadable colour-scheme portal keeps the current theme.
- macOS: the tray menu now reads out in VoiceOver, shows the launcher hotkey you set instead of the one from launch, and the app bundle carries the Automation prompt text for Restart, Shut down, Sign out and Empty Trash.
- macOS: a recording that cannot start no longer leaves an empty file, and says what to do when there is no screen, no window or the microphone is off.
- macOS: a screenshot that cannot be saved says why in plain words, and screenshot messages are read out by VoiceOver.
- macOS: a video the first AI provider cannot take now goes to the next provider.
- macOS: Lock now locks the Mac (Ctrl+Cmd+Q) instead of only sleeping the display. Without the Accessibility permission it still sleeps the display and says the Mac is not locked and how to allow it.
- macOS: a screenshot that cannot be saved says why and that it is still on the clipboard; a recording that cannot be saved no longer says "screenshot".
- macOS: a screenshot copy that fails says so and no longer leaves the clipboard empty, and screenshots no longer land in clipboard history.
- macOS: VoiceOver reads the AI answer or error on the snip card, and Open on a capture folder that cannot be made shows the reason.
- Natural-language Find no longer opens a file on an AI model's say-so; the candidates are shown instead.
- Ports: ending a process now checks the process still has the listed name, so a reused process id cannot end an unrelated program.
- Ask: a reply that stalls mid-stream now times out after 30 seconds instead of hanging.
- Changing a provider's port (not only its host) now removes the stored key.
- Frecency, clipboard history and other local data are no longer wiped when an older Flick opens a store written by a newer one; Flick now refuses to open it instead.
- A failed write-behind commit to the local store no longer stops all later writes from being saved.
- Launcher: clicking an attachment button, a link in an answer, the AI providers button or the migration Dismiss no longer takes focus from the input.
- Launcher: the Copied flag no longer fires after the launcher closes.
- Tray menu: a failed action now closes the menu instead of leaving it open.
- Tour: a failed theme save now shows an error.
- First-run: global hotkeys no longer fire while the launcher shortcut is being captured.
- Settings opened from the tray now restores the window if it was minimised.
- Ask: a link in an answer shows the site it opens, such as "docs (example.com)". The site was only in a tooltip that needed a mouse hover, while the answer writes the link text.
- Settings: keys, hosts, paths, model ids and names are no longer spell-checked or corrected as you type. Windows underlined them in red, and on a Mac automatic correction or smart quotes could change a URL or a model id. Snippet text is still spell-checked.
- Settings: removing a webhook, or an Integrations or Decision engine key, asks Confirm remove or Keep first. One press deleted the stored URL or key.
- Settings, General: the program count updates when a background program scan finishes, not only when Settings reopens. Rebuild index says the rebuild started in the background instead of flashing "Rebuilding…".
- Settings: a Test result disappears once the key, path or URL it tested changes. Snippets drops "Every snippet needs a name and text." once the rows are fixed. An AI providers page error clears when the next action works.
- Settings, Integrations: adding a webhook under a name that already exists is refused. It moved that webhook to the new host and deleted its stored URL. A rejected webhook keeps what you typed, and spaces around the name and host are ignored.
- Settings: General updates after a change on another page, such as turning Find on in Prefixes. Rebuild index acted on the old state until Settings was reopened.
- Settings, Prefixes: the usage-history options no longer show a "Clear history" switch that saved a setting and cleared nothing. The Clear history button on General is unchanged. Also on Linux.
- Settings, About: the page says why when it cannot load, and a link that cannot open says so. Both did nothing visible.
- Settings: a whole-number option such as Half-life rejects a fraction. 7.5 was saved as 7 without a word.
- Settings, AI providers: turning a provider on or off no longer erases unsaved text in another provider's Extra models field.
- Settings, Decision engine: after you add or remove a key or change a setting, the engine status updates at once. It could show the old status for up to a minute.
- Settings, Decision engine: a mistyped Candidates or Threshold value says what is wrong. It was ignored without a word.
- Settings, Decision engine: a failed key removal shows its error.
- Settings, Decision engine, on Windows, Mac and Linux: the status beside an engine's switch no longer repeats "On" or "Off", and each base URL field and the Kev and Jev rows say what they are for.
- The signature check command in the README and on the website names the signature file, `SHA256SUMS.txt.sig`. As written it looked for `SHA256SUMS.txt.minisig` and failed.
- On Windows, the launcher window is named Flick for screen readers and window switchers. It was named "Tauri App".
- On Linux, pasting or typing a very long text (thousands of characters) into the bar no longer stops it answering: every later search, such as `=2+2`, used to show no result until the backlog cleared. Only the latest search now runs, and scoring a long text against app names takes a fraction of a millisecond.
- On Linux, quitting while the Settings window was still reading no longer logs a "Settings could not be read" error.
- On Windows, pressing the hotkey while Flick is still starting now opens the bar in your theme with the cursor in it. It used to open in the old Day or Dusk colours with the bar unfocused. The colours shown before a theme loads are now Dark Modern and Light Modern too.
- Closing a window with Ctrl+W (Cmd+W on the Mac) after `@`, or deleting a clip after `<`, keeps the list filtered by what you typed, on all three apps. It used to show every window or clip, so a second Ctrl+W or Enter could act on a row you had not searched for.
- A clip you delete stays deleted. It could come back on the next keystroke.
- Clipboard history never saves an item copied while Flick was still checking the one before it, so a password copied at that moment is not stored.
- Settings never overwrites a `snippets.toml` it could not fully read. If the file has a mistake, Settings names the file and the problem and turns Save off, and saving refuses to drop entries it skipped (a missing name or text). Before, saving could replace every snippet with an empty list. Open snippets.toml now opens the file even when it has a mistake, so you can fix it.
- Enter pressed while a search is still running now acts on the results for what you typed, on all three apps. Typing `=12*34` and pressing Enter at once could copy 36, the answer for `=12*3`. If you type again before the results arrive, that Enter is dropped.
- Calc no longer reads `1,5 eur in usd` as 15 euros, on all three apps. A comma counts only as a thousands separator (`1,500`), so a decimal comma gives no currency row.
- Calc shows the zones that exist when a time falls in a daylight-saving gap in some zones of a country, on all three apps. `2:30 usa to india` on the day US clocks go forward gave no answer; it now shows the rows for Arizona and Hawaii.
- Calc on Linux accepts old zone names such as `calcutta`, `saigon`, `kiev` and `asia/calcutta`, as Windows already did.
- A snippet with `{cursor}` before an emoji puts the caret in the right place. It landed one place too far left for each emoji after the cursor.
- Changing one hotkey in Settings no longer stops the others until a restart, on Linux. A shortcut another app already uses is now named in Settings instead of silently doing nothing.
- Enter on a row that fails for an unexpected reason, such as a quick-capture file Flick may not write or a connection cut mid-reply, now shows a notice instead of doing nothing, on Linux.
- Terminal apps such as htop open on Fedora, Arch, openSUSE and other systems without Debian's `x-terminal-emulator`, on Linux. Flick tries `$TERMINAL`, `xdg-terminal-exec`, then GNOME Terminal, Konsole, Xfce Terminal, kitty, Alacritty, foot and xterm.
- Clipboard history again records copies from kitty, Alacritty, xclip and other apps that do not report when they copied, on Linux. Something copied while Flick is reading the clipboard is still never stored.
- Flick's own copies and snippet pastes no longer show up in clipboard history, on Linux.
- A snippet with `{clipboard}` fills in the clipboard on X11 without xclip installed, on Linux. On Wayland without `wl-paste` it says to install wl-clipboard instead of pasting nothing.
- Logging out or stopping Flick with a signal no longer loses the last few seconds of learned picks and saved rates, on Linux. Flick now quits cleanly on SIGTERM, SIGINT and SIGHUP.
- Enter or Cmd+W on a window after `@` acts on that window when its app has two windows of the same size and place, on the Mac. It used to act on the other one.
- Clipboard history does not store a copy made in an ignored app when you switch apps right after copying, on the Mac.
- Enter on the path of an app (`/System/Applications/Calculator.app`) opens the folder that holds it instead of starting the app, on the Mac.
- Turning a feature off while it restarts leaves it off, on the Mac.
- Text holding a null character is stored whole in clipboard history, on the Mac. It was cut at that character.
- Clear history in Settings asks Confirm clear first, as on Windows, and says it also empties clipboard history, pinned items included, on the Mac.
- A new launcher or Explain this shortcut that another app already uses is refused in Settings and the old one keeps working, on the Mac. Before, neither worked until a restart.
- A config.toml that is not valid UTF-8 is set aside as config.toml.bad instead of being overwritten with defaults, on the Mac. The bar says so the first time it opens.
- Changes made quickly one after another in Settings are saved in order, on the Mac, so an older setting can no longer win.
- The bar takes accented letters typed with dead keys (Option+E, then E gives é), Japanese and Chinese input methods, and Cmd+V paste, on the Mac.
- Snip no longer flashes the previous snip's frame or card when a new snip starts. The overlay paints empty before it hides.

### Security

- Screen pixels never reach the WebView. Capture, cropping, OCR and sending happen in Rust.
- OCR text that looks like a secret blocks the send, with the same rule as Explain this.
- A stored snip is dropped when a new capture starts.
- The release signing key is scoped to the signing steps only.
- Secret scanning (gitleaks) runs in CI.
- The `chrono` and `chrono-tz` "unmaintained" notices (RUSTSEC-2026-0543 and RUSTSEC-2026-0555) are acknowledged in `deny.toml` by owner decision. Vulnerability advisories still fail CI.
- serde_json 1.0.157 fixes RUSTSEC-2026-0649, RUSTSEC-2026-0650 and RUSTSEC-2026-0659.

## 1.0.0-previous - 2026-10-27

The earlier 1.0.0 release, replaced by the remake above (the remake was first published on 2026-12-04 and republished with Mac and Linux on 2026-12-06): five prefixes including Projects, a flat look with ported editor themes, a detail pane, pins, and VS Code theme import.

## 0.0.1 - 2026-10-22

### Added

- Keyboard-first launcher for Windows with a global hotkey (Alt+Space, configurable) and a bar that shows results under it.
- Prefix-chosen modes: apps (`!`), commands (`>`), Find (`/`) and Ask (`?`).
- App index covering installed apps, including Store apps, with launch, run as admin and open location, plus programs found on your drives.
- Find mode: fuzzy search of files and folders under the indexed roots, with open, open file location and copy path.
- Inline math, unit conversion, time zones and currency conversion from ECB reference rates.
- Project launcher, web shortcuts, system commands with a double-Enter guard, and frecency ranking.
- AI providers you choose (OpenAI-compatible endpoints, Anthropic and local engines), with Fast and Think modes and provider fallback. Keys live only in Windows Credential Manager.
- Natural-language file finder that parses offline.
- Media controls for any Windows media player, with optional Spotify and YouTube links.
- Ports and processes: `port <n>` and `proc <name>`.
- Explain this: a second hotkey sends the selected text to your provider after showing it and blocking secret-looking text.
- Quick capture to Obsidian, a Markdown file, Notion or a webhook.
- Six themes, an acrylic launcher window, a Settings window, a first-run welcome screen and an interactive tour.
- Update notification in the tray, with a signed self-installing update.

[Unreleased]: https://github.com/akshit-bansal11/flick/compare/v1.0.2...HEAD
[1.0.2]: https://github.com/akshit-bansal11/flick/releases/tag/v1.0.2
[1.0.1]: https://github.com/akshit-bansal11/flick/releases/tag/v1.0.1
[1.0.0]: https://github.com/akshit-bansal11/flick/releases/tag/v1.0.0
