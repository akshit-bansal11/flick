import Foundation

/// Opens a System Settings pane URL. The app implements it with `NSWorkspace`; tests pass a fake.
public protocol SettingsOpener: Sendable {
    /// Opens `url`, which starts with `x-apple.systempreferences:`.
    func open(settingsURL url: String) throws
}

/// System Settings jumps and the dark mode switch, in the Commands list and in plain search
/// (`crates/features/src/winsettings/mod.rs`; same feature id so `[features.winsettings]` carries over). Nothing
/// runs until a row is picked.
public final class SysSettingsFeature: Feature, @unchecked Sendable {
    /// Rows returned at most.
    static let limit = 5
    /// Page rows rank a little below exact app and command hits.
    static let scoreScale: Float = 0.9

    private let opener: SettingsOpener
    private let appearance: DarkAppearance
    private let dark = Locked<Bool?>(nil)

    /// The feature opening panes through `opener` and switching appearance through `appearance`.
    public init(opener: SettingsOpener, appearance: DarkAppearance) {
        self.opener = opener
        self.appearance = appearance
    }

    /// `winsettings`, the id the Windows app uses.
    public let id = "winsettings"
    /// Name on the Features page.
    public let title = "System Settings"
    /// Version tag.
    public let versionTag = "v0.0.1"
    /// One line for the Features page.
    public let summary = "Jump to System Settings panes and switch dark mode on, off or back."
    /// On by default.
    public let defaultEnabled = true
    /// Commands.
    public let modes: [SearchMode] = [.command]
    /// No options.
    public let settingsSchema = SettingsSchema()

    public func start(_ ctx: FeatureCtx) throws {}

    public func stop() {
        dark.withLock { $0 = nil }
    }

    private static func best(_ text: String, _ title: String, _ aliases: [String]) -> Float? {
        ([title] + aliases).compactMap { KeywordMatch.score(text, $0) }.max()
    }

    /// Rows for typed `text`: panes and toggles, best first, at most `limit`. Empty text gives none. `dark` is the
    /// result of the last toggle, shown in the toggle subtitles.
    static func rows(_ text: String, dark: Bool?) -> [Item] {
        let typed = text.trimmingCharacters(in: .whitespacesAndNewlines)
        if typed.isEmpty {
            return []
        }
        let state: String
        switch dark {
        case true?: state = "Dark mode is on"
        case false?: state = "Dark mode is off"
        case nil: state = "Switch between dark and light"
        }
        var hits: [Item] = []
        for pane in SettingsPane.all {
            if let score = best(typed, pane.title, pane.aliases) {
                hits.append(
                    Item(
                        id: "winset:\(pane.id)", kind: .command, title: pane.title, subtitle: "System Settings",
                        score: score * scoreScale, source: "winsettings", actions: [.primary],
                        payload: .object(["uri": .string(pane.url)])))
            }
        }
        for toggle in DarkToggle.all {
            if let score = best(typed, toggle.title, toggle.aliases) {
                hits.append(
                    Item(
                        id: "winset:\(toggle.id)", kind: .command, title: toggle.title, subtitle: state,
                        score: score * scoreScale, source: "winsettings", actions: [.primary],
                        payload: .object(["toggle": .string(toggle.id)])))
            }
        }
        hits.sort { $0.score != $1.score ? $0.score > $1.score : $0.id < $1.id }
        return Array(hits.prefix(limit))
    }

    public func query(_ input: Input) -> [Item] {
        SysSettingsFeature.rows(input.text, dark: dark.withLock { $0 })
    }

    public func execute(_ item: Item, _ action: Action) async throws -> Outcome {
        guard action.kind == .primary else { throw FeatureError.other("unsupported action") }
        if let url = item.payload.string("uri") {
            guard url.hasPrefix(SettingsPane.scheme) else { throw FeatureError.other("unknown settings row") }
            do {
                try opener.open(settingsURL: url)
            } catch {
                throw FeatureError.other("Could not open System Settings")
            }
            return .hideLauncher
        }
        guard let name = item.payload.string("toggle"), let change = DarkToggle.action(for: name) else {
            throw FeatureError.other("unknown settings row")
        }
        do {
            let isDark = try await appearance.setDark(change)
            dark.withLock { $0 = isDark }
        } catch {
            throw FeatureError.other("Could not change dark mode. Allow Flick under Privacy & Security > Automation.")
        }
        return .done
    }
}
