import AppKit
import FlickCore

/// `Flick --gallery <dir>`: draws the bar, the tray menu, two Snip frames (a translation card, the colour
/// loupe), the first run, one tour step and three Settings pages offscreen in the default themes (Dark Modern,
/// Light Modern) and writes PNGs, so CI can show what the Mac app looks like without anyone running it.
@MainActor
enum Gallery {
    /// Renders every PNG into `directory`. Returns the process exit code.
    static func render(to directory: String) -> Int32 {
        Fonts.register()
        do {
            let registry = try ThemeRegistry.builtin()
            let folder = URL(fileURLWithPath: directory, isDirectory: true)
            try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
            for (name, dark) in [("dusk", true), ("day", false)] {
                let palette = Palette(registry.defaultFor(dark: dark).resolved.roles)
                let tray = TrayMenuView(
                    palette: palette, items: TrayMenuModel.items(hotkey: Brand.defaultHotkey, update: nil),
                    version: Brand.devVersion)
                let bar = BarView(palette: palette)
                let snipFrame = NSRect(x: 0, y: 0, width: snipScreen.w, height: snipScreen.h)
                bar.render(sample)
                let translate = SnipCanvas(palette: palette)
                let colour = SnipCanvas(palette: palette)
                translate.frame = snipFrame
                colour.frame = snipFrame
                let card = snipTranslated
                translate.render(card, card: SnipCardUi(), actions: SnipCard.actions(card), loupe: [])
                colour.render(snipColour, card: SnipCardUi(), actions: [], loupe: snipLoupe)
                var views: [(String, NSView)] = [
                    ("bar", bar), ("tray", tray), ("snip-translate", translate), ("snip-colour", colour),
                ]
                let steps = Tour.steps(hotkey: Brand.defaultHotkey, explainHotkey: Config().general.explainHotkey)
                let shown = OnboardingShown(steps: steps)
                for (kind, stage) in [("firstrun", OnboardingStage.screen(.welcome)), ("tour", .tour(2))] {
                    let view = OnboardingView.build(stage, shown, palette: palette, actions: OnboardingActions())
                    view.frame = NSRect(
                        x: 0, y: 0, width: Tokens.Onboarding.windowWidth, height: Tokens.Onboarding.windowHeight)
                    views.append((kind, view))
                }
                for page in [SettingsPage.general, .providers, .about] {
                    let shown = settingsPage(page, palette: palette, themes: registry)
                    views.append(("settings-\(page.rawValue)", shown))
                }
                for (kind, view) in views {
                    let target = folder.appendingPathComponent("\(kind)-\(name).png")
                    try png(of: view).write(to: target)
                    print(target.path)
                }
            }
            return 0
        } catch {
            Log.error("gallery failed: \(error)")
            return 1
        }
    }

    /// The bar the gallery draws: a few apps and commands, since no feature runs offscreen.
    private static var sample: LauncherState {
        func row(_ title: String, _ kind: ItemKind, _ source: String) -> Item {
            Item(id: "gallery:\(title)", kind: kind, title: title, source: source, actions: [.primary, .location])
        }
        var state = LauncherState()
        state.items = [
            row("Safari", .app, "apps"), row("Slack", .app, "apps"), row("Calendar", .app, "apps"),
            row("Lock screen", .command, "syscmd"), row("Empty Trash", .command, "syscmd"),
            row("Toggle dark mode", .command, "winsettings"), row("Quarterly notes.md", .file, "files"),
            row("Screenshot.png", .file, "files"),
        ]
        return state
    }

    /// The screen the Snip frames are drawn on.
    private static let snipScreen = SnipSize(w: 1280, h: 800)

    /// A finished translation of a selected area.
    private static var snipTranslated: SnipState {
        var t = SnipTranslated()
        t.source = "Fermé le lundi. Réservation conseillée."
        t.sourceLanguage = "French"
        t.target = "English"
        t.strict = "Closed the Monday. Reservation advised."
        t.conversational = "Closed on Mondays. Booking recommended."
        t.provider = "anthropic"
        t.model = "model"
        let events: [SnipEvent] = [
            .start(mode: .translate, screen: snipScreen), .down(SnipPoint(x: 360, y: 220)),
            .move(SnipPoint(x: 720, y: 300)), .up, .done(id: 1, result: .translate(t)),
        ]
        return events.reduce(SnipState(), SnipReducer.reduce)
    }

    /// Colour mode with the pointer near the middle.
    private static var snipColour: SnipState {
        let events: [SnipEvent] = [.start(mode: .colour, screen: snipScreen), .move(SnipPoint(x: 600, y: 360))]
        return events.reduce(SnipState(), SnipReducer.reduce)
    }

    /// 81 loupe cells: a blue to orange ramp, since no capture exists offscreen.
    private static var snipLoupe: [String] {
        (0..<81).map { index in
            let pick = SnipColourPick(r: UInt8(index * 3), g: UInt8(90 + index), b: UInt8(240 - index * 2))
            return pick.hex
        }
    }

    /// A Settings page in the default config, with an empty keychain and no features running.
    private static func settingsPage(_ page: SettingsPage, palette: Palette, themes: ThemeRegistry) -> NSView {
        let config = ConfigBox(Config())
        let vault = SecretStore(backend: EmptyKeychain(), meta: nil)
        let context = FeatureCtx(config: config, store: nil, events: DiscardEvents(), tasks: TaskScope())
        let model = SettingsModel(
            config: config, registry: Registry(), context: context, vault: vault, themes: themes, paths: Paths(),
            store: nil, version: Brand.devVersion, detect: nil)
        model.show(SettingsData.metadata(config: config.current, vault: vault))
        let root = SettingsRoot.build(page: page, model: model, palette: palette, window: nil) { _ in }.root
        root.frame = NSRect(x: 0, y: 0, width: Tokens.Settings.windowWidth, height: Tokens.Settings.windowHeight)
        // Without a window nothing holds the root's size: pin it, as the window does for the real one.
        root.translatesAutoresizingMaskIntoConstraints = false
        NSLayoutConstraint.activate([
            root.widthAnchor.constraint(equalToConstant: Tokens.Settings.windowWidth),
            root.heightAnchor.constraint(equalToConstant: Tokens.Settings.windowHeight),
        ])
        return root
    }

    /// A keychain that holds nothing, so the gallery never touches the real one.
    private struct EmptyKeychain: SecretBackend {
        func write(account: String, value: Data) -> Bool { false }
        func read(account: String) -> Data? { nil }
        func contains(account: String) -> Bool { false }
        func remove(account: String) -> Bool { true }
    }

    /// A PNG of `view` as it draws now; the `--e2e` run snapshots the bar with it too.
    static func png(of view: NSView) throws -> Data {
        view.needsLayout = true
        view.layoutSubtreeIfNeeded()
        guard let rep = view.bitmapImageRepForCachingDisplay(in: view.bounds) else {
            throw CocoaError(.fileWriteUnknown)
        }
        view.cacheDisplay(in: view.bounds, to: rep)
        guard let data = rep.representation(using: .png, properties: [:]) else { throw CocoaError(.fileWriteUnknown) }
        return data
    }
}
