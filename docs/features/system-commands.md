# System commands

Run Windows actions after typing `>` (Commands). Type part of a name and press Enter.

## Commands

| Command | Effect |
| --- | --- |
| Lock | Locks the session. |
| Sleep | Sleeps the PC. |
| Hibernate | Hibernates. Shown only when hibernation is enabled in Windows. |
| Restart | Restarts the PC. |
| Shut down | Shuts the PC down. |
| Sign out | Signs out the current user. |
| Empty Recycle Bin | Empties the Recycle Bin. |
| Restart Explorer | Restarts the Windows shell (Explorer). |
| Wi-Fi on / Wi-Fi off | Turns the Wi-Fi adapter on or off. |
| Bluetooth on / Bluetooth off | Turns Bluetooth on or off. |

Fuzzy matching applies, so `slep` finds Sleep. See [search](search.md).

## Confirmation

Restart, Shut down, Sign out and Empty Recycle Bin need Enter twice.

## Sleep on Modern Standby laptops

Some laptops have no S3 sleep and use Modern Standby instead. On those, Sleep turns the display off, which is how Windows enters Modern Standby.

## Run any program or command

Type it after `>` as you would in Win+R and press Enter: `pwsh`, `services.msc`, `code .`, `notepad C:\notes.txt`. Arguments and `%NAME%` variables work, and it starts in your user folder. `Ctrl+Shift+Enter` runs it as administrator.

- A name Windows can find (the `PATH` folders and registered App Paths) ranks above near matches, so `explorer` opens Explorer. An exact command name still wins: `shutdown` stays the Shut down row with its confirmation.
- Anything else is the last row, so `slep` still finds Sleep.
- A typed path to a file is first offered as a link, which opens the file's folder. The Run row below it starts the file. See [links and paths](links-and-paths.md).
- The row shows only after `>`, never in plain search. Typed commands are not saved in usage history.

Turn it off in Settings, Prefixes (Run a command).

## When a command fails

The launcher stays open and shows the reason under the search box.

## Windows Settings and dark mode

Type the name of a Settings page after `>`, or in plain search, and press Enter to open it. Examples: `bluetooth`, `wifi`, `display`, `default apps`, `startup apps`, `windows update`, `privacy`, `taskbar`. Fuzzy matching and common alternative names apply. At most 5 rows show. The page list follows the `ms-settings:` links that Microsoft documents.

Dark mode: `dark mode on`, `dark mode off` or `toggle dark mode` switches apps and the system (taskbar, Start) together. The launcher stays open and the row then shows the new state.

Turn the feature off in Settings, Prefixes (Windows Settings).
