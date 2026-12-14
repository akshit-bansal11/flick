# Flick film: facts

Every claim the two scripts make, with what proves it in Flick 1.0.0.

Path prefixes: README = README.md, UG = docs/USER-GUIDE.md, DP = docs/DATA-AND-PERMISSIONS.md, CL = CHANGELOG.md,
R = apps/desktop/src/launcher/reducer.ts, WS = crates/features/src/winsettings/mod.rs,
SN = crates/features/src/snip.rs, CFG = crates/launcher-core/src/config.rs.

**OWNER CHECK** marks a line the docs call untested on a device, or where sources disagree. Confirm or cut it before the build.
Scripts: D = demo.json (line numbers 1 to 24), R = reel.json (1 to 9). No speed, latency or memory figure appears in either.

| # | Claim (script words) | Script | Evidence |
|---|---|---|---|
| 1 | "Two and a half kilos, in pounds?" typed in Calc, answered | D1, R1 | `=` Calc does units, example `2.5 kg to lb`: UG:83; R:272-280. The answer text (5.51 lb) is the app's own output; the build takes it from the real row, not from this file |
| 2 | "Flick to anything." | D2, D24, R9 | Tagline: README:5; CL:53 |
| 3 | "A free, open-source launcher" | D3, R2, R9 | README:15; MIT licence: README:149 |
| 4 | "for apps, files, maths and your own AI" | D3 | Open, Calc and Ask: README:25-30; UG:17-24 |
| 5 | "Windows, Mac and Linux" | D3, R2 | CL:9, 13-14; README:83-92. OWNER CHECK: Mac and Linux "untested: nobody has run it on a real" machine, CI only (CL:13-14; README:85). README:15 and UG:3 describe Windows only, so the sources disagree on scope. The film says it runs there and claims nothing else, and shows Windows throughout |
| 6 | Hotkey shown: Alt+Space opens the bar | D1-D24 (keycaps) | Default `Alt+Space`: CFG:577; UG:9, 15; README:23. Mac is Option+Space (README:98) and Linux Ctrl+Alt+Space on X11 (README:108): the film shows the Windows key only |
| 7 | "Where did I save that file? ... a slash and a few letters" | D4-D5 | `/` Open prefix: README:27; UG:19; placeholder "Open an app, file or folder": R:257 |
| 8 | "Apps, files, folders and recent files, in one list" | D5 | Open sources apps, programs, recent files, files and folders: UG:19, 62, 66; README:27 |
| 9 | "How do I flip dark mode ...?" / "Dark mode" | D6-D7 | `dark mode on`, `dark mode off`, `toggle dark mode`: UG:73; WS:34-46 ("Dark mode on" row). Windows Settings page and dark mode are Windows features: OWNER CHECK whether the Mac and Linux apps hide them (README:85 says a feature a platform cannot offer is hidden). Film shows Windows |
| 10 | "Greater-than, then what you want" | D7, R4 | `>` Commands: README:28; UG:20; placeholder: R:266 |
| 11 | "a port" | D7, R4 | `port 3000` shows what holds a port: UG:75 |
| 12 | "a lock" | D7, R4 | System commands include Lock: UG:72 |
| 13 | "What's five p.m. in India, over in California?" | D8 | `5pm ist in pst`: UG:83 (time zones: CL:45). India = IST, California = PST in December; the film shows `5pm ist in pst` and the row the app returns |
| 14 | "Equals, then the sum. Time zones, units, currency." | D9, R5 | `=` Calc: math, units, currency, time zones: README:29; UG:21, 83; placeholder: R:275 |
| 15 | "Want an answer from an AI ... Question mark, then your question" | D10-D11, R6 | `?` Ask streams an answer from the provider and model you pick: README:30; UG:22, 89; placeholder "Ask anything": R:284 |
| 16 | "A local model, or your own key" | D11 | Presets Ollama, LM Studio and other local servers, plus provider keys you add: UG:178 |
| 17 | "AI is off until you turn it on" | D12, R6 | README:17; UG:8, 178 ("nothing is on by default") |
| 18 | "Flick ships no models and no keys" | D12 | README:17 ("ships no models, no API keys, no account and no default provider"); DP:84 |
| 19 | "Text on your screen you can't copy? Snip it" | D13-D14, R7 | Snip reads text from the screen: README:41-43; UG:115-117 |
| 20 | "Drag a box, and Flick reads the words" | D14 | Drag to select, result card: UG:128-130; README:43 |
| 21 | "Copy them, translate them, ask about them, or pick a colour" | D14, R7 | Four modes Copy text, Translate, Ask about this snip, Pick colour: README:45-50; UG:119-124; SN:140-143 |
| 22 | Snip on Mac and Linux | D14, R7 | OWNER CHECK: Snip reads text with the OCR built into Windows (CL:28). The docs do not say Snip exists on Mac or Linux. The film shows Snip on Windows and says nothing about Snip on the other two |
| 23 | "Semicolon pastes a snippet" | D16 | `;` Snippets: README:33; UG:105 |
| 24 | "Colon finds an emoji" | D16 | `:` Emoji: README:35; UG:113 |
| 25 | "At-sign jumps to a window" | D16 | `@` Windows list, Enter switches: README:32; UG:101 |
| 26 | "Question-equals translates" | D16 | `?=` Translate, Enter sends: README:31; UG:97; CL:16 |
| 27 | "Less-than pastes something you copied earlier" | D17 | `<` Clipboard: README:34; UG:109 |
| 28 | "It's off until you switch it on" (clipboard) | D17 | Off by default: README:34; UG:26, 109; CL:18 |
| 29 | "Dark Modern is the default" | D19 | CL:58 ("Dark Modern when your system is dark"). OWNER CHECK: UG:168 still says "Flick Dusk (dark, default)", so UG and CL disagree; the code wins (STATE.md:12, DECISIONS.md:121 say Dark Modern). The film shows it on a dark system. Update UG:168 |
| 30 | "Pick another theme, or import a VS Code one" | D19 | Appearance themes and VS Code colour-theme import: UG:168 |
| 31 | "Every feature is a switch" | D19, R8 | Prefixes page has a switch for each feature, "Off means stopped": UG:169; README:39 |
| 32 | "No telemetry" | D20, R8 | README:17, 56; DP:3, 82 |
| 33 | "No account" | D20, R8 | README:17, 56; DP:3, 84 |
| 34 | "Free and open source. GitHub" | D22, R9 | README:15, 149; repository akshit-bansal11/flick: README:10, 137 |
| 35 | "flicksearch dot app" | D22, R9 | https://flicksearch.app: README:137; CL:15 |
| 36 | "Mac and Linux are new, so tell us when something's off" | D23 | CL:13-14; README:85. Tell us: GitHub issue or support@flicksearch.app (README:137). OWNER CHECK: same untested status as row 5 |
| 37 | Rows shown: `Find files named “...”` | storyboard | R:658 |
| 38 | Rows shown: "Copy text from the screen", "Snip an image" in `>` | storyboard | SN:100, 120 |

Example files, folders, snippets and queries in the storyboard (invoice-march.pdf, Meeting notes, and so on) are invented
and carry no claim.
