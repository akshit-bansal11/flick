import Foundation

/// What a dark mode row asks for.
public enum DarkModeAction: Equatable, Sendable {
    /// Switch to dark.
    case on
    /// Switch to light.
    case off
    /// Switch to the other one.
    case toggle
}

/// Switches the system appearance. The app implements it with System Events AppleScript (Automation permission);
/// tests pass a fake.
public protocol DarkAppearance: Sendable {
    /// Applies `action` and returns whether the system is dark afterwards.
    func setDark(_ action: DarkModeAction) async throws -> Bool
}

/// A dark mode row: id, title, aliases, action. The Mac counterpart of the `TOGGLES` of
/// `crates/features/src/winsettings/mod.rs`.
struct DarkToggle: Sendable {
    let id: String
    let title: String
    let aliases: [String]
    let action: DarkModeAction

    static let all: [DarkToggle] = [
        DarkToggle(
            id: "dark_on", title: "Dark mode on", aliases: ["dark mode on", "dark on", "dark theme"], action: .on),
        DarkToggle(
            id: "dark_off", title: "Dark mode off",
            aliases: ["dark mode off", "dark off", "light mode", "light theme"], action: .off),
        DarkToggle(
            id: "dark_toggle", title: "Toggle dark mode",
            aliases: ["toggle dark mode", "toggle dark", "toggle theme", "dark mode"], action: .toggle),
    ]

    static func action(for id: String) -> DarkModeAction? {
        all.first { $0.id == id }?.action
    }
}
