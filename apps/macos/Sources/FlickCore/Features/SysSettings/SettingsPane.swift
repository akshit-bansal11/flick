import Foundation

/// A System Settings pane: id, title, `x-apple.systempreferences:` URL, aliases.
struct SettingsPane: Sendable {
    let id: String
    let title: String
    let url: String
    let aliases: [String]

    /// Every URL starts with this.
    static let scheme = "x-apple.systempreferences:"

    /// Panes that open from a row. Empty on purpose: Apple publishes no list of pane identifiers (searched
    /// developer.apple.com and the Apple Developer Forums on 2026-12-05; the forum posts that list ids are
    /// community-found, unsupported, and some stopped working in macOS 13), so no id is verified and none is
    /// guessed. Add a row only with an id checked on a Mac of each supported version.
    static let all: [SettingsPane] = []
}
