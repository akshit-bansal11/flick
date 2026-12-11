import Foundation

/// What a tray menu row does.
public enum TrayAction: String, CaseIterable {
    case open, settings, update, quit
}

/// One row of the tray menu.
public struct TrayItem: Equatable {
    public let action: TrayAction
    public let label: String
    /// The keys shown muted at the right, as words ("alt space"); empty for none.
    public let keys: String
}

/// The tray menu's four rows, mirroring `apps/desktop/src/tray/menuReducer.ts` (ADR-013).
public enum TrayMenuModel {
    /// Key caps as muted words: `Alt+Space` becomes `alt space`, Super is `cmd`.
    public static func keyText(_ accel: String) -> String {
        guard let canonical = Hotkeys.normalize(accel) else { return "" }
        return canonical.split(separator: "+").map { $0 == "Super" ? "cmd" : $0.lowercased() }.joined(separator: " ")
    }

    /// The rows in display order; Quit is last and the menu draws a separator before it. `update` is the
    /// version of an update that was found, if any: the Mac only notifies, so that row opens the release page.
    public static func items(hotkey: String, update: String?) -> [TrayItem] {
        let updateLabel = update.map { "update available: \($0)" } ?? "check for updates"
        return [
            TrayItem(action: .open, label: "open", keys: keyText(hotkey)),
            TrayItem(action: .settings, label: "settings", keys: "cmd ,"),
            TrayItem(action: .update, label: updateLabel, keys: ""),
            TrayItem(action: .quit, label: "quit", keys: ""),
        ]
    }
}
