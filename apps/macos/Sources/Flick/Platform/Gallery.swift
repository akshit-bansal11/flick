import AppKit
import FlickCore

/// `Flick --gallery <dir>`: draws the bar and the tray menu offscreen in Flick Dusk and Flick Day and writes
/// PNGs, so CI can show what the Mac app looks like without anyone running it.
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
                bar.render(sample)
                for (kind, view) in [("bar", bar), ("tray", tray)] as [(String, NSView)] {
                    let target = folder.appendingPathComponent("\(kind)-\(name).png")
                    try png(of: view).write(to: target)
                    print(target.path)
                }
            }
            return 0
        } catch {
            fputs("flick: gallery failed: \(error)\n", stderr)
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

    private static func png(of view: NSView) throws -> Data {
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
