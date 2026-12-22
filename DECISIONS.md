# Decisions

Append-only. Each entry is dated, never edited or reordered. A decision that changes gets a new entry that names the old one. Longer records live in [docs/adr/](docs/adr/).

## 2026-12-03: One public repository

`akshit-bansal11/flick` holds the full source. `flick-root` retires and `scripts/publish.ps1` is deleted. The old history is not published, because it contains fake test keys that tripped push protection. Rejected: keeping a private repo with a publish script (a copy step that drifts), and rewriting history (needs a force-push). See ADR-016.

## 2026-12-03: Version 1.0.0 stays

The remake ships as 1.0.0 and replaces the earlier 1.0.0. Installs of the earlier 1.0.0 do not auto-update to it, because the number is the same. The owner accepted that. Rejected: a higher version number, which the owner did not choose for this release.

## 2026-12-03: Snip lives in Flick

Snipslate becomes Snip, in `crates/snip` and `features::snip`. The screen capture is taken in Rust before the overlay opens, and the WebView never receives screen pixels. Rejected: capturing in the WebView with `getDisplayMedia`, and keeping Snipslate as a second app. See ADR-017.

## 2026-12-03: One provider stack

Translate and Ask about this snip go through `ProviderHub`. Messages gain image parts and models gain a `vision` flag. A model without vision gets the recognised text. Snipslate's `ureq` client, `Provider` enum and keyring service are deleted. Rejected: keeping Snipslate's client for Translate. See ADR-018.

## 2026-12-03: Dependency xcap

Added `xcap` 0.9.8 for screen capture. One crate covers Windows, macOS and Linux, and Snipslate already used it. Rejected: calling the Windows GDI and DXGI APIs ourselves, which means more `unsafe` code to review and maintain for each OS.

## 2026-12-03: Dependency image

Added `image` 0.25 with only the `png` feature, for crop, resize and PNG encoding of snips. Rejected: writing PNG encoding and crop code by hand, and enabling its other codecs, which add code and attack surface Flick does not use.

## 2026-12-03: Dependencies objc2, objc2-foundation and objc2-vision

Added under `cfg(target_os = "macos")` in `crates/snip` for macOS text recognition through Vision. They compile only on macOS and do not enter the Windows build. macOS is not shipped in 1.0.0. Rejected: Tesseract, which needs a separate install on the user's machine, and a Swift helper process, which adds a second toolchain.

## 2026-12-03: Dependency @playwright/test

Added to `apps/web` for end-to-end tests of the site: pages, skip link, 320 px layout. It runs in CI only. Rejected: Vitest with jsdom, which cannot check layout or real navigation.

## 2026-12-03: Dependency @axe-core/playwright

Added to `apps/web` so the Playwright run also scans every page for accessibility problems. Rejected: running axe by hand before a release, which is easy to forget.

## 2026-12-03: git-cliff retired

CHANGELOG.md is written by hand in Keep a Changelog 1.1.0 format, and commits use Conventional Commits. `cliff.toml` is deleted. Release notes come from the changelog section for the version. Rejected: keeping git-cliff with the old `feat/` prefix scheme, which only this project used. See ADR-020.

## 2026-12-03: egui dropped

Snipslate's egui overlay, `arboard` clipboard retry loop, Linux clipboard holder process, egui-specific hotkey parser and `ureq` client are not ported. Flick uses its Tauri windows, clipboard plugin, global-shortcut plugin and provider hub. Rejected: running egui as a second UI stack beside Tauri. See ADR-017.

## 2026-12-03: Projects prefix removed

The `@` Projects prefix and its feature module (`crates/features/src/projects`) are gone from the remake. The bar has four prefixes: `/`, `>`, `=` and `?`. The change arrived with the full source import (commit ccf3d59). The reason is not recorded in the log: UNKNOWN — needs confirmation.

## 2026-12-03: One quality gate

`pnpm check` is the one gate (`check:js`, `check:rust`, `check:web`), and CI runs exactly its scripts. See ADR-020.

## 2026-12-03: chrono and chrono-tz advisories acknowledged

Owner decision. RUSTSEC-2026-0543 and RUSTSEC-2026-0555 are "unmaintained" notices with no safe upgrade, and chrono also comes in through Tauri. Both are ignored in `deny.toml` with reasons. Any vulnerability advisory still fails CI. Rejected: replacing `chrono-tz` in Calc, which does not clear the chrono notice. See ADR-022.

## 2026-12-03: Snipslate migration never deletes

The first run copies Snipslate's settings and keys into Flick and never changes or deletes Snipslate's data. Rejected: deleting after copy, and overwriting Flick's keys. See ADR-021.

## 2026-12-03: OKLCH palette and shared tokens

Flick Dusk and Flick Day are authored in OKLCH. `packages/tokens` is the one CSS scale for the app and the site, with a test that checks it against the Rust seeds. Rejected: generating CSS from the seeds, which needs a build step. See ADR-019.

## 2026-12-03: Site screenshots are CI renders, with Playwright in apps/desktop

The site's screenshots are rendered in GitHub Actions from the built desktop front end, with a mocked Tauri shell and sample data (MERGE-PLAN decision 18). They are not committed. `@playwright/test` is a devDependency of apps/desktop (the same package apps/web already uses) because the spec must import it from its own package. Rejected: committing PNGs, which go stale against the UI, and driving the real Tauri app, which needs a Windows runner and the screen.

## 2026-12-04: Release pipeline follows Edgepad's

Owner decision: "follow the exact system as that of edgepad". A tag publishes the release; a manual run makes a private draft named `<label>-<run number>`. The build runs the desktop gate and builds with no key on the runner. The installer's updater signature and the `SHA256SUMS.txt` signature are made by two jobs in the `release` environment, which waits for the owner's approval; they use the distribution's minisign and pin the updater public key. `latest.json` is written by the workflow. Rejected: the tag-to-draft flow with the key in the build job (tauri-action), where every build script ran beside the key.

## 2026-12-04: Settings follows Windows 11 Settings conventions

Owner: "the setting stage is hideous ... no proper structure ... we need better settings menu, proper sections, proper subsections, proper buttons, proper layout ... add icons to setting menu for each section". Settings now has a sidebar with one icon per page, a page header with an icon tile, titled sections each holding one card of rows (label and description left, value and control right), native switches (`input role="switch"`), sentence-case buttons and the sans face. The launcher keeps its mono, terminal look (ADR-015 amended). The preview column is gone: every row carries its own description. Icons are a small hand-drawn set in `apps/desktop/src/settings/icons.tsx`. Rejected: an icon library (a new dependency for eight glyphs), keeping the config-file look with better spacing (the owner found the structure, not the spacing, unreadable), and a new palette (the Rust seeds, the site and the contrast tests depend on Flick Dusk and Flick Day).

## 2026-12-05: Eight new tools and their prefixes

Owner decisions, given over several answers. Build: window switcher (`@`), developer utilities (inside Calc, `=`), snippets (`;`), clipboard history (`<`), emojis and symbols including the Alt-code set (`:`), recent files (folded into Open, the three most recent that match the input shown first), system settings jump and simple toggles such as dark mode (folded into Commands), and translate typed text (`?=`, Natural and Literal into the selected language, through the user's AI provider). Libraries are used where they exist, under permissive licences only, credited in the app and the README. Rejected: `.` for emojis (it breaks typing `.gitignore` or `.env`), font icons (they need a font on the user's system), and an offline in-house translation model (model files are large; translation stays on the user's own provider or a local model through Ollama).

## 2026-12-05: Windows, macOS and Linux apps, built like Edgepad

Owner decision: "Windows will stay the same on Rust. mac and linux will be built like edgepad." The Windows app stays the Tauri, Rust and React app. The Mac app is a native Swift app and the Linux app a native C# (.NET) app, as Edgepad's are, each with its own platform commands; a feature a platform cannot offer is hidden there. Snip works the same on all three: AI features send the image (and the system OCR text where the platform has OCR) to the user's provider; Copy text uses the system OCR (Windows OCR, Apple Vision) and is hidden on Linux, which has none built in. Only AI features send anything to an AI provider. Mac and Linux are released untested (no test machines), and the README says so. Mac builds are ad hoc signed and not notarised; Linux ships tar.gz for x64 and arm64 with an install script, as Edgepad does. Rejected: porting the Tauri app to all three (owner chose native apps), and rewriting the Windows app.

## 2026-12-05: Emoji and symbol data is generated on GitHub and vendored

The `:` tool searches `crates/features/data/emoji.tsv` and `symbols.tsv`, built by `scripts/gen-emoji.mjs` in the `gen-data` workflow from emojibase-data 18.0.0 (MIT, English labels and tags) and Unicode 17.0.0 `UnicodeData.txt` (Unicode License v3), plus the Microsoft CP437 and Windows-1252 mapping files for Alt codes. Every download is pinned by URL and sha256, so an upstream change fails the run instead of changing the data. The files are committed and compiled in with `include_str!`; updating them is one workflow run. Skin-tone variants stay out of search and sit in the last column of `emoji.tsv`. Rejected: the `emojis` crate (bundles one stale data set and adds a runtime dependency) and downloading data at runtime (no network calls on the keystroke path, and Flick has none unless a provider is used).

## 2026-12-05: The Mac app starts with no Swift package, IBM Plex TTFs and shared vectors

`apps/macos` adds no Swift package in its first milestone; the system frameworks cover hotkey (Carbon), windows (AppKit), start at login (ServiceManagement) and fonts (CoreText). The fonts are IBM Plex Sans 400/500/600 and Plex Mono 400/500 as TTF from the official IBM/plex repository (SIL OFL 1.1, licence text beside them), because CoreText cannot read the app's woff2 files. The theme engine is a Swift port of `crates/launcher-core/src/theme`, checked against `vectors/themes.txt`, which the Rust test writes. `vectors/` holds plain-text fixtures that the Rust and Swift tests (and later the Linux tests) read, so the apps cannot drift; the Rust crates are the reference. Rejected: a Swift TOML or colour package for this milestone (nothing in it needs one; the TOML choice belongs to step 2.1), and OTF fonts (no gain over the TTFs IBM publishes in the same folder).

## 2026-12-05: Linux app libraries and toolchain

The Linux app (`apps/linux`, C# on .NET, milestone M1) uses these, all permissive, every version pinned exactly and locked by `packages.lock.json` per project. In use now: Avalonia 12.2.1 (`Avalonia`, `Avalonia.Desktop`, `Avalonia.Themes.Fluent`, MIT) and `Tmds.DBus.Protocol` 0.95.2 (MIT), the versions Edgepad's Linux app runs; `xunit.v3` 4.0.3 (Apache-2.0) for tests; IBM Plex Sans and Mono TTF from IBM's official repository (SIL OFL 1.1, text shipped beside them). Approved by the owner's rule "use open-source libraries instead of writing from scratch", pinned now and added when first used: Tomlyn 2.11.1 (BSD-2-Clause, config.toml, milestone 2.1), Microsoft.Data.Sqlite 10.0.15 (MIT, the store, milestone 2.2) and Markdig 1.6.0 (BSD-2-Clause, Markdown, when a feature needs it). Licences were read from each package's nuspec on nuget.org. The SDK is pinned in `apps/linux/global.json` (10.0.100, roll forward to the latest feature band) and the Linux workflow is its own file, `.github/workflows/linux.yml`, so it never edits `ci.yml`. Default hotkey is Ctrl+Alt+Space on X11 (Windows' Alt+Space is the window menu on common Linux desktops); on Wayland, where no app can grab a global key, the documented route is binding `flick --toggle` in the desktop's keyboard settings. Rejected: `Svg.Skia` and a headless-render test package (new dependencies the owner has not approved; the tray mark is drawn in code until the icon workflow renders the real one), the GlobalShortcuts portal in M1 (the `--toggle` command covers Wayland with far less code; the portal stays an option), a repo-root `global.json` (it would pin the SDK for the Rust and web tooling too).

## 2026-12-05: The Mac app reads config.toml with TOMLDecoder and keeps SQLite as the system library

Owner rule: use open-source libraries instead of writing from scratch, permissive licences only, credited in the README and About. The Mac app (`apps/macos`) adds one Swift package: TOMLDecoder 0.4.5 (MIT, https://github.com/dduan/TOMLDecoder), pinned with `exact:`. It parses TOML 1.1 and is maintained (last push July 2026); the app turns its result into its own value tree (`TomlTable`) and writes it back with a small writer of its own (TOMLDecoder only reads), so keys the Mac does not model, such as Windows-only ones, survive a save. Written keys come out sorted, as the Windows `toml` crate sorts them; comments and key order of a hand-edited file are not kept. SQLite is the libsqlite3 that ships with macOS, used through the `SQLite3` module and its C API, with no package. Rejected: TOMLKit 0.6.0 (MIT; wraps the C++ library toml++, a C++ target in the build, last release January 2024), a hand-written parser (the plan's first choice, now against the owner's rule), and a SQLite wrapper package (GRDB, SQLite.swift) for a store of five small tables.

## 2026-12-06: The app keeps the name Flick

The owner chose to keep "Flick" (their words: "I wanna keep using flick"). The rename candidates Zephr and Zephyrus are dropped; Zephyrus also clashed with ASUS ROG Zephyrus. The brand name still lives only in `crates/launcher-core/src/brand.rs`, `apps/desktop/src/brand.ts` and the Mac and Linux brand files, so nothing changes in code. The domain is not chosen yet; flick.app, flick.dev and the other short forms are taken.

## 2026-12-06: The site stays on Vercel; the domain and mail on Cloudflare

The owner bought flicksearch.app (DNS on Cloudflare) and chose to keep the site on Vercel, deployed by `site.yml` as before. Cloudflare serves DNS (an A record to Vercel's 76.76.21.21 and a `www` CNAME to cname.vercel-dns.com) and forwards support@flicksearch.app with Email Routing. Rejected for now: moving the site to Cloudflare Pages (a rewrite of the deploy job and a new API token for no visible gain; Vercel's free plan fits a free, non-commercial project). Revisit if the project ever charges money or outgrows the free plan.

## 2026-12-06: Snip Translate on Linux defaults to Ctrl+Alt+Shift+T

Windows uses Ctrl+Alt+T for Snip Translate; on Ubuntu, GNOME and most Linux desktops that key opens a terminal, so the Linux default is Ctrl+Alt+Shift+T (same letter, one more modifier). Ask stays Ctrl+Alt+A and Colour stays unset, as on Windows. The user can change any of them. Rejected: leaving Translate unset on Linux (the feature would look broken out of the box) and a Super combination (GNOME and KDE claim most of them).

## 2026-12-08: Only `main` deploys the site, through site.yml

The owner asked that only the main branch is deployed, with no preview deployments. Vercel's own Git integration was building every push to every branch (a preview for each branch, a production build for `main`) on top of `site.yml`'s deploy, so each commit cost two Vercel deployments and the free plan's 100 a day ran out on 2026-12-06. Its production builds also lacked the screenshots `site.yml` renders in the gate job. `apps/web/vercel.json` sets `git.deploymentEnabled` to false, so `site.yml` is the only deployer: pushes to `main` that touch the site, after the gate passes. Rejected: keeping the Git integration with previews switched off in the dashboard (production would still deploy twice per commit, without the screenshots, and the setting would not be visible in the repo). The `www` record from the entry above is dropped by owner decision; flicksearch.app alone serves the site.

## 2026-12-09: Dark Modern and Light Modern are the default themes

The owner chose VS Code's Dark Modern as Flick's default theme, the same on Windows, Mac, Linux and the site (their words: "make dark modern the default theme of flick and use the same theme on the website and the app itself across all three platforms"), then settled the details: the scheme still follows the OS, Dark Modern when it is dark and Light Modern when it is light; VS Code's blue accent stays; Flick Dusk and Flick Day stay selectable. The two Modern ports move out of `seeds/ports.json` into code (`default_seed` in `theme/registry.rs` and its Mac and Linux copies), so the fallback registry (`defaults_only`) always holds them; their ids `dark-modern` and `light-modern` become `DEFAULT_THEME_ID` and `DEFAULT_THEME_LIGHT_ID`, and Dusk and Day keep `flick-default` and `flick-default-light` as code seeds, so a stored choice still resolves and is never rewritten. Dark Modern's file sets no selected-row or surface colour; `sel` is VS Code's registry default for `list.activeSelectionBackground` (#04395e) and `surface` is `input.background` (#313131); Light Modern's `surface` is `list.hoverBackground` (#f2f2f2). `packages/tokens/palette.css` repeats the same strings. Rejected: keeping the coral accent on the Modern greys (not what the owner picked), and an always-dark default (the owner wants the OS scheme followed).

## 2026-12-09: The Linux .NET SDK is pinned exactly

`apps/linux/global.json` pins SDK 10.0.405 with `rollForward: disable`. The NuGet lock files record `Microsoft.NET.ILLink.Tasks`, an implicit package whose version follows the SDK's runtime; when GitHub's runners moved to SDK 10.0.405 (runtime 10.0.16) the locked restore refused the 10.0.15 entry and the Linux build failed with "Restore operation failed". With the SDK pinned, the lock files stay valid until the SDK is bumped on purpose: change `global.json`, delete the four `packages.lock.json` files, and commit the ones the `lockfiles` job in linux.yml produces. Rejected: regenerating the lock files only (the next SDK patch breaks them again) and dropping locked mode (restores would no longer be reproducible).

## 2026-12-10: The repo is recreated without history, and main is protected like Edgepad's

The owner asked to delete the repo, recreate it with all code in one commit, protect `main` and take every security measure, following the Edgepad repo's model (their words: "make sure main is protected, all security measures have been taken, ci/cd is perfect ... follow the model of edgepad"). The old history held fake keys and the retired updater key's references. Settings copied from Edgepad: a `Protect main` ruleset (no deletion, no force-push, changes only through a squash-merged pull request, required checks `ci-ok` and `claude-review`, no bypass), a `Protect release tags` ruleset (`v*` tags cannot be created, moved or deleted except by the repository admin), Actions limited to SHA-pinned actions with read-only default token, private vulnerability reporting, Dependabot alerts and security updates, CodeQL default setup, secret scanning with push protection, and the `release` environment with the owner as required reviewer and no admin bypass. Direct pushes to `main` therefore end: every change, the owner's and Claude's included, lands through a pull request, and `scripts/release.ps1` opens a release pull request and tags the merged commit in a second step. The history-only `.gitleaksignore` is replaced by `.gitleaks.toml`, which allows only keyboard shortcut strings; fake keys in tests are split instead. Rejected: an admin bypass on the main ruleset (keeps direct pushes, but then nothing stops an unreviewed or red commit reaching `main`, which is what protection is for), and classic branch protection (Edgepad uses rulesets, and rulesets also cover tags).

## 2026-12-10: No Claude workflows for now

The owner chose to run without a Claude token in the new repo (their words: "let's skip claude. remove them for now from ci"). `claude-review.yml`, `claude-audit.yml`, `claude-issue.yml`, `claude-tldr.yml`, `claude.yml` and `.github/claude-review.md` are removed, and the `Protect main` ruleset requires only `ci-ok`. This replaces the `claude-review` requirement in the entry above. Rejected: keeping the workflows without the token (they would skip, and a skipped required check passes, so the review would look present while never running). To bring them back, restore the files from the local branch `archive/pre-recreate`, add the `CLAUDE_CODE_OAUTH_TOKEN` secret, and add `claude-review` to the ruleset's required checks.

## 2026-12-15: AI-training crawlers are blocked on the site

The owner decided the site's content is not offered for model training. `apps/web/src/app/robots.ts` disallows GPTBot, ClaudeBot, CCBot and Google-Extended. Search engines and AI search agents (for example OAI-SearchBot and PerplexityBot) stay allowed, so Flick can still be found and cited. Rejected: allowing every crawler (the owner did not want the docs used as training data), and blocking all AI user agents (it would hide the site from AI search answers).

## 2026-12-15: Snip functions are separate, and the AI functions are separate from the plain ones

Snip's old modes (Copy text, Translate, Ask about this snip, Pick colour) become functions with their own switch and hotkey inside `[features.snip]`: Copy text, Screenshot, Copy colour and Record, all on, plus Screenshot to AI, Text to AI and Recording to AI, all off. The feature switch stops every function. Old keys (`copy_hotkey`, `translate_hotkey`, `ask_hotkey`, `colour_hotkey`, `text_only`) are ignored on load and not written back. Ask about this snip (`Ctrl+Alt+A`) and the Translate and Ask modes are removed; the AI functions send the capture with an editable prompt to the model picked for that role. Rejected: AI options inside the plain functions (a screenshot would then sometimes leave the PC, and nothing AI-related may be on by default). The new defaults are Alt+Shift+T, S, C, R and A.

## 2026-12-15: Model data is the API list over a built-in catalog; a picked model is pinned

Each provider's model list is fetched and merged with `crates/providers/src/catalog.json` (images, video, effort levels, prices from the vendors' docs, each entry with its source and check date). Where both know a fact, the API wins. A fact neither knows is blank, never estimated, and an unpriced model ranks last. The default for a role is the cheapest model that meets its needs (image input for the image role, video input for the video role). A model picked on the Models page is pinned: one provider, no fallback, and the provider's own error is shown. Local servers are priced 0.0, so a running local model counts as the cheapest. Rejected: the old `supports_vision` name heuristic (a name is not a capability) and a catalog that overrides the API (a vendor's list is the fresher source).

## 2026-12-15: Recording is fragmented MP4 through the Media Foundation sink writer

Record writes through an `IMFSinkWriter` with the fragmented MP4 container, so a crash or power cut keeps everything up to the last fragment (about 1 to 2 seconds). Formats are what Media Foundation can write incrementally: MP4 with H.264, MP4 with HEVC and WMV. Rejected: writing a plain MP4 and finalising at the end (a crash loses the whole file), and WebM, MKV and GIF (Media Foundation has no muxer or encoder for them).

## 2026-12-15: Recordings go to AI as inline video, with no upload step

Recording to AI sends the recording as an OpenAI-compatible `video_url` data URL. Anthropic's wire refuses video. Rejected for now: a file-upload step such as Gemini's File API, which needs a native Gemini wire. Revisit if long recordings need it.

## 2026-12-15: The installer hands the capture folder to the app through the registry

The NSIS installer has a Capture folder page and writes the choice to `HKCU\Software\<bundle identifier>\CaptureFolder`. The app imports it once at startup while `[features.snip] folder` is empty, then config wins. The page and Settings both warn when the folder is inside the Flick folder, because the uninstaller deletes it.

## 2026-12-19: `>` runs typed commands, and only `>` does

`>` gets a `run` feature that hands the typed text to the shell like Win+R (owner report: `> pwsh` did nothing). A name found in `PATH` or App Paths scores 0.97, under an exact built-in match (1.0) and over a prefix match (0.95); any other text scores last, so typo matching keeps working. Plain search never offers it (`Feature::named_only`), and typed commands stay out of usage history because they can hold a password. The `links` rule is unchanged: a typed path alone still opens its folder first. Rejected: running the text through `cmd /c` (a console flash, and shell metacharacters would mean something), and a run row in plain search (one more row on every search).

## 2026-12-19: Prefixes are changeable, and Rust holds the clash rule

`[prefixes]` in the config maps a mode to one or two symbols and stores only changes (owner decision: the defaults stay and two modes never share a symbol). `launcher_core::prefixes` checks shape and clashes on save and on load; a bad hand edit puts every prefix back to its default. A test compares its defaults with the UI's mode table. The tour keeps teaching the defaults, because its texts and examples name them. Which one-time prefix hints were shown is kept in the WebView's local storage, not the config: losing it only shows a hint again.

## 2026-12-19: Rust alone hides the bar after a launch

Every command that returns `HideLauncher` hides the bar itself (`hide_after` in `commands/launch.rs`) before it answers, and the page no longer hides on that outcome. Cause: Rust hid the window and suspended the page before the answer reached it, so the page handled `hideLauncher` only when the next hotkey press resumed it, and closed the bar the user had just opened (E2E: two presses needed after `> charmap`). Rejected: ignoring a late answer by comparing show ids, because two owners of the hide would remain.

## 2026-12-22: A release lists only the files a person downloads

From the release after 1.0.1 the Windows files are `Flick-<version>-windows-setup.exe` and `Flick-<version>-windows-portable.exe`, matching the Mac and Linux names, and the notes start with a download table. The installer's `.sig` is no longer published (its text is in `latest.json`, which the updater reads) and `winget-manifests.zip` is a workflow artifact. The site shows the old names while its version is 1.0.1 or earlier.

## 2026-12-22: A daily update timer, and nothing installs without a click

Windows checks on a timer that exists only while `check_updates` is on, instead of only at start and on bar open, so a resident Flick that is never opened still learns of a release. The timer looks hourly and the 24 h gate decides. Installing always takes a click. "Later" and "Skip this version" are left out: one notification per version already keeps it quiet. Mac and Linux open the release page and do not install themselves; they keep their existing timers.
