import AppKit
import FlickCore

/// Opens System Settings pane URLs through `NSWorkspace`.
struct SystemSettingsOpener: SettingsOpener {
    /// The URL did not open. Never shown with the URL.
    struct Failed: Error {}

    func open(settingsURL url: String) throws {
        guard url.hasPrefix("x-apple.systempreferences:"), let target = URL(string: url),
            NSWorkspace.shared.open(target)
        else { throw Failed() }
    }
}

/// Switches dark mode through System Events, which needs the Automation permission macOS asks for on first use.
struct SystemAppearance: DarkAppearance {
    /// The script failed or printed something unexpected.
    struct Failed: Error {}

    private static let prefix = "tell application \"System Events\" to tell appearance preferences to "

    func setDark(_ action: DarkModeAction) async throws -> Bool {
        switch action {
        case .on: try await run("set dark mode to true")
        case .off: try await run("set dark mode to false")
        case .toggle: try await run("set dark mode to not dark mode")
        }
        let answer = try await run("get dark mode")
        guard answer == "true" || answer == "false" else { throw Failed() }
        return answer == "true"
    }

    @discardableResult
    private func run(_ command: String) async throws -> String {
        guard let result = await Subprocess.run("/usr/bin/osascript", ["-e", SystemAppearance.prefix + command]),
            result.status == 0
        else { throw Failed() }
        return result.output.trimmingCharacters(in: .whitespacesAndNewlines)
    }
}
