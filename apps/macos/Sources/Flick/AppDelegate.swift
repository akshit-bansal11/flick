import AppKit
import FlickCore

/// The menu bar app: owns the status item, the tray menu, the hidden launcher bar and the global hotkey.
final class AppDelegate: NSObject, NSApplicationDelegate {
    private var registry: ThemeRegistry?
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
        let bar = BarPanel(palette: palette)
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
            DispatchQueue.main.async { self?.refreshTheme() }
        }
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
