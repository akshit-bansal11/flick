import AppKit
import FlickCore

/// The menu bar app: owns the status item, the tray menu, the hidden launcher bar and the global hotkeys.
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
    private var explainHotkey: CarbonHotkey?
    private var recording: Recording?
    private var snip: SnipOverlay?
    private var snipHotkeys: [CarbonHotkey] = []
    private var config: ConfigBox?
    private var controller: BarController?
    private var settings: SettingsWindowController?
    private var settingsModel: SettingsModel?
    private var onboarding: OnboardingController?
    private var updates: UpdateChecker?
    /// The config the hotkeys and theme were last applied from, to re-apply only what a save changed.
    private var appliedConfig: Config?

    func applicationDidFinishLaunching(_ notification: Notification) {
        Fonts.register()
        let registry: ThemeRegistry
        do {
            registry = try ThemeRegistry.builtin()
        } catch {
            Log.error("the bundled themes are invalid: \(error)")
            exit(1)
        }
        self.registry = registry
        let paths = Paths()
        let loaded = Config.load(from: paths.config, aside: paths.configAside)
        if let notice = loaded.notice {
            Log.error(notice)
        }
        let config = ConfigBox(loaded.config)
        self.config = config
        appliedConfig = loaded.config
        let palette = currentPalette(in: registry)
        let version =
            (Bundle.main.object(forInfoDictionaryKey: "CFBundleShortVersionString") as? String) ?? Brand.devVersion
        let controller = startFeatures(
            config: config, paths: paths, themes: registry, palette: palette, version: version)
        controller.launchNotice = loaded.notice
        let bar = BarPanel(palette: palette, controller: controller)
        self.bar = bar
        let launcherKey = loaded.config.general.hotkey
        tray = TrayPanel(palette: palette, hotkey: launcherKey, version: version) { [weak self] action in
            self?.run(action)
        }
        installStatusItem()
        registerLauncherHotkey(launcherKey)
        startUpdateChecks(config: config, paths: paths, version: version)
        if FirstRun.shouldShow(loaded.config) {
            onboarding?.showFirstRun()
        }
        DistributedNotificationCenter.default().addObserver(
            forName: Notification.Name("AppleInterfaceThemeChangedNotification"), object: nil, queue: .main
        ) { [weak self] _ in
            DispatchQueue.main.async { MainActor.assumeIsolated { self?.refreshTheme() } }
        }
    }

    /// Loads the config, opens the store and starts the features the config enables, off the main thread. The
    /// returned controller learns which of them are live when they are.
    private func startFeatures(
        config: ConfigBox, paths: Paths, themes: ThemeRegistry, palette: Palette, version: String
    ) -> BarController {
        do {
            store = try Store.open(at: paths.store).store
        } catch {
            Log.error("the store could not be opened; usage history is off: \(error)")
        }
        let providers = ProviderSetup(store: store, models: ModelStore(file: paths.models))
        let configFile = paths.config
        let refresher = providers.refresher(
            config: config,
            persist: { saved in
                saved.saveInOrder(to: configFile) { error in
                    if let error {
                        Log.error("could not save the config: \(error)")
                    }
                }
            },
            finished: { [weak self] id, error in
                Task { @MainActor in self?.settingsModel?.modelsRefreshed(id, error) }
            })
        // Spotify and YouTube calls run only from the media feature's Enter and the Settings buttons.
        let spotify = SpotifyClient(transport: HttpTransport(), secrets: providers.secrets, config: config)
        let features = Registry()
        self.features = features
        let controller = BarController(
            registry: features, config: config, store: store, opener: SystemOpener(), paths: paths,
            providers: providers)
        self.controller = controller
        registerExplainHotkey(config.current.general.explainHotkey)
        let recording = Recording(config: config, palette: palette) { [weak self] tip in
            self?.statusItem?.button?.toolTip = tip ?? Brand.displayName
            self?.tray?.setRecording(tip != nil)
        }
        self.recording = recording
        let ai = SnipAI(
            config: config, providers: providers,
            snipRunning: {
                features.get("snip") != nil && (config.current.features["snip"]?["enabled"]?.bool ?? true)
            })
        let overlay = SnipOverlay(palette: palette, jobs: SnipJobs(config: config, ai: ai), recording: recording)
        recording.onRecorded = { [weak overlay] file, upload in
            overlay?.sendVideo(file, upload: upload)
        }
        overlay.notice = { [weak controller] message in controller?.notice(message) }
        overlay.openSettings = { [weak self] section in self?.settings?.show(section: section) }
        snip = overlay
        registerSnipHotkeys(config.current, features: features)
        let starter = SnipStart { [weak overlay] fn in await overlay?.start(fn) }
        let context = FeatureCtx(config: config, store: store, events: DiscardEvents(), tasks: tasks)
        let model = SettingsModel(
            config: config, registry: features, context: context, vault: providers.secrets, themes: themes,
            paths: paths, store: store, version: version, detect: { await providers.detect() })
        model.applied = { [weak self] saved in self?.apply(saved) }
        model.bindHotkey = { [weak self] id, combo in self?.bindHotkey(id, combo) }
        model.spotify = spotify
        model.models = providers.models
        model.refresher = refresher
        settings = SettingsWindowController(model: model, palette: palette)
        settingsModel = model
        let onboarding = OnboardingController(model: model, palette: palette) { [weak self] in self?.bar?.toggle() }
        model.openTour = { [weak onboarding] in onboarding?.showTour() }
        self.onboarding = onboarding
        controller.openSettings = { [weak self] section in self?.settings?.show(section: section) }
        Task {
            await FeatureSetup.register(
                in: features, paths: paths, providers: providers, spotify: spotify, snip: starter)
            await features.applyConfig(config.current, context)
            controller.featuresStarted()
            refresher.refreshStale()
        }
        return controller
    }

    /// The Snip hotkeys a config binds: none while Snip is off, else one per function that is on and has a key.
    private static func snipBindings(_ config: Config) -> [(fn: SnipFn, accelerator: String)] {
        config.features["snip"]?["enabled"]?.bool ?? true ? SnipOptions(config).hotkeys : []
    }

    /// `snipBindings` as text, to tell whether a save changed them.
    private static func snipKeys(_ config: Config) -> [String] {
        snipBindings(config).map { "\($0.fn.rawValue)=\($0.accelerator)" }
    }

    /// The Snip hotkeys, ids 3 and up in `SnipFn` order (a fixed id per function). The old ones are released first;
    /// none is bound while Snip is off, and each acts only while the feature runs.
    private func registerSnipHotkeys(_ config: Config, features: Registry) {
        snipHotkeys = []
        for hotkey in AppDelegate.snipBindings(config) {
            let fn = hotkey.fn
            let id = UInt32(3 + (SnipFn.allCases.firstIndex(of: fn) ?? 0))
            let registered = CarbonHotkey(accelerator: hotkey.accelerator, id: id) { [weak self] in
                guard features.get("snip") != nil else { return }
                self?.snip?.start(fn)
            }
            if let registered {
                snipHotkeys.append(registered)
            } else {
                Log.error("could not register \(hotkey.accelerator) for Snip \(fn.label)")
            }
        }
    }

    /// The launcher hotkey, id 1. The new combo registers before the old one is released, so a combo another app
    /// owns keeps the old hotkey. False when it could not register.
    @discardableResult
    private func registerLauncherHotkey(_ accelerator: String) -> Bool {
        guard hotkey?.accelerator != accelerator else { return true }
        guard let next = CarbonHotkey(accelerator: accelerator, action: { [weak self] in self?.openBar() }) else {
            Log.error("could not register \(accelerator); use the menu bar item")
            return false
        }
        hotkey = next
        tray?.setHotkey(accelerator)
        return true
    }

    /// The Explain this hotkey, id 2, registered like the launcher's. The controller ignores it while that feature
    /// is off. False when it could not register.
    @discardableResult
    private func registerExplainHotkey(_ accelerator: String) -> Bool {
        guard explainHotkey?.accelerator != accelerator else { return true }
        let explain: () -> Void = { [weak self] in self?.controller?.explain() }
        guard let next = CarbonHotkey(accelerator: accelerator, id: 2, action: explain) else {
            Log.error("could not register \(accelerator) for Explain this")
            return false
        }
        explainHotkey = next
        return true
    }

    /// Settings' check before a launcher or Explain this hotkey is saved: registers it, or says why it could not.
    private func bindHotkey(_ id: String, _ combo: String) -> String? {
        let registered: Bool
        switch id {
        case "hotkey": registered = registerLauncherHotkey(combo)
        case "explain_hotkey": registered = registerExplainHotkey(combo)
        default: return nil
        }
        guard !registered else { return nil }
        return "macOS would not register \(HotkeyRules.display(combo)); another app may use it. The old shortcut stays."
    }

    /// Applies a config Settings saved: re-registers changed hotkeys, redraws in the chosen theme and refreshes the
    /// bar's prefixes. Feature restarts are the registry's job.
    private func apply(_ saved: Config) {
        let before = appliedConfig
        appliedConfig = saved
        if before?.general.hotkey != saved.general.hotkey {
            registerLauncherHotkey(saved.general.hotkey)
        }
        if before?.general.explainHotkey != saved.general.explainHotkey {
            registerExplainHotkey(saved.general.explainHotkey)
        }
        if before.map(AppDelegate.snipKeys) != AppDelegate.snipKeys(saved), let features {
            registerSnipHotkeys(saved, features: features)
        }
        recording?.syncConfig(saved)
        if before?.appearance != saved.appearance {
            refreshTheme()
        }
        Mode.setPrefixes(saved.prefixes)
        controller?.featuresStarted()
    }

    /// Stops any active recording, every feature and the store before quitting, so nothing is left unwritten.
    func applicationShouldTerminate(_ sender: NSApplication) -> NSApplication.TerminateReply {
        guard features != nil || recording?.isRecording == true else { return .terminateNow }
        Task {
            await recording?.stop(.off)
            await features?.stopAll()
            await tasks.shutdown()
            store?.shutdown()
            NSApp.reply(toApplicationShouldTerminate: true)
        }
        return .terminateLater
    }

    private func installStatusItem() {
        let item = NSStatusBar.system.statusItem(withLength: NSStatusItem.variableLength)
        item.button?.image = NSImage(systemSymbolName: "bolt.fill", accessibilityDescription: Brand.displayName)
        item.button?.setAccessibilityLabel(Brand.displayName)
        item.button?.toolTip = Brand.displayName
        item.button?.target = self
        item.button?.action = #selector(statusItemClicked)
        statusItem = item
    }

    @objc private func statusItemClicked() {
        guard let button = statusItem?.button, let window = button.window else { return }
        tray?.toggle(below: window.convertToScreen(button.convert(button.bounds, to: nil)))
    }

    /// The theme the config picks for the current system appearance.
    private func currentPalette(in registry: ThemeRegistry) -> Palette {
        let dark = NSApp.effectiveAppearance.bestMatch(from: [.darkAqua, .aqua]) == .darkAqua
        let appearance = config?.current.appearance ?? Appearance()
        return Palette(GeneralSettings.activeTheme(appearance, systemDark: dark, registry: registry).resolved.roles)
    }

    private func refreshTheme() {
        guard let registry else { return }
        let palette = currentPalette(in: registry)
        bar?.apply(palette)
        tray?.apply(palette)
        snip?.apply(palette)
        recording?.apply(palette)
        settings?.apply(palette)
        onboarding?.apply(palette)
    }

    private func run(_ action: TrayAction) {
        switch action {
        case .stopRecording: recording?.stopFromUser()
        case .open: openBar()
        case .quit: NSApp.terminate(nil)
        case .settings: settings?.show(section: nil)
        case .update: updateClicked()
        }
    }

    // MARK: updates

    /// Shows or hides the bar; opening it also runs the daily update check when the last one is a day old.
    private func openBar() {
        bar?.toggle()
        Task { await checkUpdates(manual: false, openPage: false) }
    }

    /// The update-available notice (`update.rs`): a first check 20 s after launch, then on bar open once a day.
    private func startUpdateChecks(config: ConfigBox, paths: Paths, version: String) {
        updates = UpdateChecker(
            transport: HttpTransport(), config: config, running: version,
            file: paths.supportDirectory.appendingPathComponent("update.json"))
        settingsModel?.checkNow = { [weak self] in
            self?.settingsModel?.updateState = .checking
            self?.settingsModel?.changed?()
            Task { await self?.checkUpdates(manual: true, openPage: false) }
        }
        if let found = updates?.available {
            tray?.showUpdate(found.version)
            settingsModel?.update = found
        }
        refreshUpdateState()
        Task { [weak self] in
            try? await Task.sleep(nanoseconds: 20_000_000_000)
            await self?.checkUpdates(manual: false, openPage: false)
        }
    }

    /// The tray's update row: opens the release page of the update found, else checks now.
    private func updateClicked() {
        if let found = updates?.available {
            openReleasePage(found.url)
        } else {
            Task { await checkUpdates(manual: true, openPage: true) }
        }
    }

    /// One check. A found release shows in the tray menu and About; a check from the tray says how it ended and
    /// opens the page of what it found. A check from Settings (`manual` without `openPage`) shows its outcome there.
    /// Nothing is installed.
    private func checkUpdates(manual: Bool, openPage: Bool) async {
        guard let updates else { return }
        let result = await updates.check(manual: manual)
        defer { refreshUpdateState() }
        if manual && !openPage {
            if case .found(let found) = result {
                tray?.showUpdate(found.version)
                settingsModel?.update = found
            }
            return
        }
        switch result {
        case .found(let found):
            tray?.showUpdate(found.version)
            settingsModel?.update = found
            settingsModel?.changed?()
            if manual {
                openReleasePage(found.url)
            }
        case .upToDate where manual:
            controller?.notice("You're on the latest version")
        case .failed where manual:
            controller?.notice("Couldn't check for updates")
        default:
            break
        }
    }

    /// Hands Settings the checker's state and redraws it.
    private func refreshUpdateState() {
        guard let updates else { return }
        settingsModel?.updateState = updates.pageState
        settingsModel?.changed?()
    }

    private func openReleasePage(_ url: String) {
        guard url.hasPrefix(ReleaseVersion.releasesPrefix) else { return }
        do {
            try SystemOpener().open(url: url)
        } catch {
            Log.error(String(describing: error))
        }
    }
}
