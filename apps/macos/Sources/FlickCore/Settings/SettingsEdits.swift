import Foundation

/// Why a Settings change was refused. The message is shown to the user as it is and never holds a secret.
public struct SettingsError: Error, Equatable, CustomStringConvertible {
    /// The line the page shows.
    public let message: String

    /// An error with this message.
    public init(_ message: String) {
        self.message = message
    }

    public var description: String { message }
}

extension ConfigBox {
    /// Runs `edit` on a copy of the config and keeps the copy only when `edit` did not throw, so a refused change
    /// leaves nothing half applied.
    @discardableResult
    public func tryUpdate<T>(_ edit: (inout Config) throws -> T) throws -> T {
        var result: Result<T, Error> = .failure(SettingsError("not applied"))
        update { config in
            var next = config
            result = Result { try edit(&next) }
            if case .success = result {
                config = next
            }
        }
        return try result.get()
    }
}

/// General page edits that are more than one assignment.
public enum GeneralSettings {
    /// Adds a folder Find indexes besides the default ones. False when it is empty or already listed.
    @discardableResult
    public static func addRoot(_ path: String, to config: inout Config) -> Bool {
        let folder = path.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !folder.isEmpty, !config.modes.find.extraRoots.contains(folder) else { return false }
        config.modes.find.extraRoots.append(folder)
        return true
    }

    /// Removes an indexed folder.
    public static func removeRoot(_ path: String, from config: inout Config) {
        config.modes.find.extraRoots.removeAll { $0 == path }
    }

    /// The scheme labels of the Appearance page, in order.
    public static let schemes: [(id: String, label: String)] = [
        ("system", "System"), ("dark", "Dark"), ("light", "Light"),
    ]

    /// Sets the colour scheme or a theme slot and checks the result against `registry` (`set_appearance`).
    public static func setAppearance(
        scheme: String? = nil, darkTheme: String? = nil, lightTheme: String? = nil, in config: inout Config,
        registry: ThemeRegistry
    ) throws {
        var next = config.appearance
        if let scheme {
            next.scheme = scheme
        }
        if let darkTheme {
            next.darkTheme = darkTheme == Brand.defaultThemeId ? nil : darkTheme
        }
        if let lightTheme {
            next.lightTheme = lightTheme == Brand.defaultThemeLightId ? nil : lightTheme
        }
        if let why = next.validateThemes({ registry.get($0)?.resolved.dark }) {
            throw SettingsError(why)
        }
        config.appearance = next
    }

    /// The theme in effect: the dark slot's when `systemDark` (or the scheme forces dark), else the light slot's.
    public static func activeTheme(_ appearance: Appearance, systemDark: Bool, registry: ThemeRegistry) -> Theme {
        let dark = appearance.scheme == "system" ? systemDark : appearance.scheme == "dark"
        return registry.get(dark ? appearance.darkId : appearance.lightId) ?? registry.defaultFor(dark: dark)
    }
}

/// One link on the About page.
public struct AboutLink: Equatable, Sendable {
    /// The row label.
    public let label: String
    /// The address; always http or https.
    public let url: String
    /// What it leads to.
    public let summary: String
}

/// What the About page shows (`get_about` on Windows): the licence and the links, built from `Brand`.
public enum AboutInfo {
    /// The licence the app is released under.
    public static let licence = "MIT"

    /// Source, docs, changelog and theme credits.
    public static var links: [AboutLink] {
        let repo = "https://github.com/\(Brand.repo)"
        return [
            AboutLink(label: "Source code", url: repo, summary: "The source code of every release."),
            AboutLink(label: "Docs", url: "\(Brand.siteUrl)/docs", summary: "Setup guides and reference."),
            AboutLink(
                label: "Changelog", url: "\(repo)/blob/main/CHANGELOG.md", summary: "What changed in each release."),
            AboutLink(
                label: "Theme credits", url: "\(repo)/blob/main/THIRD-PARTY-THEMES.md",
                summary: "Authors and licences of the bundled theme ports."),
        ]
    }

    /// The open-source parts the Mac app ships, with their licences.
    public static let credits: [(label: String, summary: String, licence: String)] = [
        ("Fonts", "IBM Plex Sans and IBM Plex Mono, by IBM.", "OFL 1.1"),
        ("TOML parser", "TOMLDecoder, by Daniel Duan.", "MIT"),
    ]

    /// True only for an http or https address with a host: nothing else is ever opened from Settings.
    public static func isOpenable(_ url: String) -> Bool {
        guard let parsed = URL(string: url), let scheme = parsed.scheme?.lowercased() else { return false }
        return (scheme == "http" || scheme == "https") && !(parsed.host ?? "").isEmpty
    }
}
