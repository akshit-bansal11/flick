# Quick start

From download to your first useful keystroke, on Windows 10 or 11 (64-bit). On a Mac or Linux, follow the [install steps in the README](../README.md#mac-and-linux), then come back for the rest.

## Install

1. Open the [latest release](https://github.com/akshit-bansal11/flick/releases/latest) and download the file that ends in `-setup.exe`. The file that ends in `-portable.exe` runs without installing.
2. Run it. The installer is not code-signed, so Windows SmartScreen may warn. [Check the file first](../README.md#install), then choose More info, then Run anyway.
3. Pick a folder for screenshots and recordings when the installer asks.
4. Start Flick. A welcome screen offers a short interactive tour. You can skip it and take it later from Settings > General.

Flick stays in the system tray. Press `Alt+Space` to open the bar, `Esc` to hide it.

## Six things to try

Type the first character in the empty bar. It picks the mode.

| Type | What happens |
| --- | --- |
| `spo` | Finds Spotify, or any app whose name has those letters in order. Enter opens it. |
| `/invoice` | Finds files and folders with that name. `Ctrl+Enter` shows where one is. |
| `>dark mode` | Offers dark mode on, off and toggle for Windows. Enter runs the selected one. |
| `=250 usd in inr` | Converts currency. `=5pm ist in pst` converts a time and `=2.5 kg to lb` a weight. Enter copies the result. |
| `@` | Lists your open windows. Enter jumps to one. |
| `:arrow` | Finds arrow symbols and emojis. Enter pastes one into the app you were in. |

Then close the bar and press `Alt+Shift+T`. Drag over any text on the screen, such as an error message or a video subtitle, and it is copied. Nothing is sent anywhere.

## Make it yours

Press `Ctrl+,` in the bar to open Settings.

- **Hotkeys:** the launcher hotkey is in General, the capture hotkeys are in Snip.
- **Features:** Prefixes has a switch for each one. Off means it stops running.
- **Themes:** Appearance has the built-in themes and imports a VS Code colour theme.
- **AI:** add a provider or a local model server in Providers. The `?` and `?=` tabs appear after that. Without one, Flick uses no AI.

## When something does not work

| Problem | Cause and fix |
| --- | --- |
| `Alt+Space` does nothing, or opens another app | Another launcher may hold that hotkey. Close it, or pick a different hotkey in Settings > General. Settings also opens from Flick's tray menu. |
| A file does not show up | Plain text does not search files, so type `/` first. Flick searches file names, not contents, in the folders it indexes. Add a folder or turn on Index all drives in Settings > General. |
| There is no `?` tab | Add a provider in Settings > Providers. |
| There is no `<` tab | Clipboard history is off by default. Turn it on in Settings > Prefixes > Clipboard. |
| Copy text reads nothing, or reads it wrongly | It uses the language packs installed in Windows. Add the pack for the language on your screen in Windows Settings. |
| A capture hotkey does nothing | Another app may hold it. Pick another one in Settings > Snip. |

Still stuck? [Open an issue](https://github.com/akshit-bansal11/flick/issues/new/choose) or write to [support@flicksearch.app](mailto:support@flicksearch.app).

## Next

- [User guide](USER-GUIDE.md): every feature, key and setting.
- [Data and permissions](DATA-AND-PERMISSIONS.md): what Flick reads, stores and sends.
- [Snip](features/snip.md): screen text, screenshots, colours and recording in detail.
