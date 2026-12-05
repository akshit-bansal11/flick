import AppKit
import FlickCore

/// The menu bar app: owns the status item, the tray menu, the hidden launcher bar and the global hotkey.
@MainActor
final class AppDelegate: NSObject, NSApplicationDelegate {
    private var registry: ThemeRegistry?
    private var features: Registry?
    private var store: Store?
    private let tasks = TaskScope()
    private var statusItem: NSStatusItem?
    private var bar: BarPanel?
    private var tray: TrayPanel?
    private var hotkey: CarbonHotkey?

    func applicationDidFinishLaunching(_ notification: Notification) {
        Fonts.register()
        let registry: ThemeRegistry
        do {
            registry = try ThemeRegistry.builtin()
        } catch {
            fputs("flick: the bundled themes are invalid: \(error)\n", stderr)
            exit(1)
        }
        self.registry = registry
        let palette = currentPalette(in: registry)
        let controller = startFeatures()
        let bar = BarPanel(palette: palette, controller: controller)
        self.bar = bar
        let version = Bundle.main.object(forInfoDictionaryKey: "CFBundleShortVersionString") as? String
        tray = TrayPanel(
            palette: palette, hotkey: Brand.defaultHotkey, version: version ?? Brand.devVersion
        ) { [weak self] action in
            self?.run(action)
        }
        installStatusItem()
        hotkey = CarbonHotkey(accelerator: Brand.defaultHotkey) { [weak self] in self?.bar?.toggle() }
        if hotkey == nil {
            fputs("flick: could not register \(Brand.defaultHotkey); use the menu bar item\n", stderr)
        }
        DistributedNotificationCenter.default().addObserver(
            forName: Notification.Name("AppleInterfaceThemeChangedNotification"), object: nil, queue: .main
        ) { [weak self] _ in
            DispatchQueue.main.async { MainActor.assumeIsolated { self?.refreshTheme() } }
        }
    }

    /// Loads the config, opens the store and starts the features the config enables, off the main thread. The
    /// returned controller learns which of them are live when they are.
    private func startFeatures() -> BarController {
        let paths = Paths()
        let loaded = Config.load(from: paths.config, aside: paths.configAside)
        if let notice = loaded.notice {
            fputs("flick: \(notice)\n", stderr)
        }
        let config = ConfigBox(loaded.config)
        do {
            store = try Store.open(at: paths.store).store
        } catch {
            fputs("flick: the store could not be opened; usage history is off: \(error)\n", stderr)
        }
        let features = Registry()
        self.features = features
        let controller = BarController(
            registry: features, config: config, store: store, opener: SystemOpener(), paths: paths)
        let context = FeatureCtx(config: config, store: store, events: DiscardEvents(), tasks: tasks)
        Task {
            await FeatureSetup.register(in: features, paths: paths)
            await features.applyConfig(config.current, context)
            controller.featuresStarted()
        }
        return controller
    }

    /// Stops every feature and closes the store before the app quits, so nothing is left running or unwritten.
    func applicationShouldTerminate(_ sender: NSApplication) -> NSApplication.TerminateReply {
        guard let features else { return .terminateNow }
        Task {
            await features.stopAll()
            await tasks.shutdown()
            store?.shutdown()
            NSApp.reply(toApplicationShouldTerminate: true)
        }
        return .terminateLater
    }

    private func installStatusItem() {
        let item = NSStatusBar.system.statusItem(withLength: NSStatusItem.variableLength)
        item.button?.image = NSImage(systemSymbolName: "bolt.fill", accessibilityDescription: Brand.displayName)
        item.button?.target = self
        item.button?.action = #selector(statusItemClicked)
        statusItem = item
    }

    @objc private func statusItemClicked() {
        guard let button = statusItem?.button, let window = button.window else { return }
        tray?.toggle(below: window.convertToScreen(button.convert(button.bounds, to: nil)))
    }

    /// The Flick default theme for the current system appearance.
    private func currentPalette(in registry: ThemeRegistry) -> Palette {
        let dark = NSApp.effectiveAppearance.bestMatch(from: [.darkAqua, .aqua]) == .darkAqua
        return Palette(registry.defaultFor(dark: dark).resolved.roles)
    }

    private func refreshTheme() {
        guard let registry else { return }
        let palette = currentPalette(in: registry)
        bar?.apply(palette)
        tray?.apply(palette)
    }

    private func run(_ action: TrayAction) {
        switch action {
        case .open: bar?.toggle()
        case .quit: NSApp.terminate(nil)
        case .settings, .update: break  // The Settings window (8.1) and the update check (10.1) land later.
        }
    }
}
