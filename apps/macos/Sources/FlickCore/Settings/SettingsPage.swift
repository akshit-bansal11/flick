import Foundation

/// One page of the Settings window, in sidebar order (`PAGES` in `apps/desktop/src/settings/Nav.tsx`).
public enum SettingsPage: String, CaseIterable, Sendable {
    case general, appearance, prefixes, snip, providers, models, engine, integrations, about

    /// The sidebar label.
    public var label: String {
        switch self {
        case .general: return "General"
        case .appearance: return "Appearance"
        case .prefixes: return "Prefixes"
        case .snip: return "Snip"
        case .providers: return "Providers"
        case .models: return "Models"
        case .engine: return "Decision engine"
        case .integrations: return "Integrations"
        case .about: return "About"
        }
    }

    /// The sidebar group caption; `nil` for About, which is pinned to the bottom.
    public var group: String? {
        switch self {
        case .general, .appearance, .prefixes, .snip: return "Launcher"
        case .providers, .models, .engine: return "AI"
        case .integrations: return "Connect"
        case .about: return nil
        }
    }

    /// The page a section string names (`resolveView` of SettingsApp.tsx): `ai-providers` is Providers and
    /// `features` is Prefixes; an unknown or missing section keeps `current`.
    public static func resolve(_ section: String?, current: SettingsPage) -> SettingsPage {
        let name = section.map { $0.hasPrefix("#") ? String($0.dropFirst()) : $0 }
        switch name {
        case "ai-providers": return .providers
        case "features": return .prefixes
        default: return name.flatMap { SettingsPage(rawValue: $0) } ?? current
        }
    }

    /// The page `delta` steps away in sidebar order, wrapping (Ctrl+Tab, Ctrl+Shift+Tab).
    public func step(_ delta: Int) -> SettingsPage {
        let all = SettingsPage.allCases
        let at = all.firstIndex(of: self) ?? 0
        return all[((at + delta) % all.count + all.count) % all.count]
    }
}

/// A section of the Prefixes page (`prefixGroups.ts`): a launcher prefix with its mode switch and its modules.
public struct PrefixGroup: Equatable, Sendable {
    /// Stable id.
    public let id: String
    /// The prefix this group belongs to; `nil` for a group without one.
    public let mode: Mode?
    /// The heading.
    public let title: String
    /// One line under the heading, sentence case.
    public let summary: String
    /// `find` or `query` when the group starts with that mode's switch.
    public let toggle: String?
    /// The switch's label.
    public let toggleLabel: String
    /// Feature ids, in display order.
    public let features: [String]

    init(
        _ id: String, mode: Mode?, title: String? = nil, summary: String, toggle: String? = nil,
        toggleLabel: String = "", features: [String]
    ) {
        self.id = id
        self.mode = mode
        self.title = title ?? mode?.label ?? id
        self.summary = summary
        self.toggle = toggle
        self.toggleLabel = toggleLabel
        self.features = features
    }
}

/// The Prefixes page layout. Mac wording names what the Mac offers (no programs, System Settings).
public enum PrefixGroups {
    /// The groups in prefix order. `files` is not listed: the Files and folders switch governs it.
    public static let all: [PrefixGroup] = [
        PrefixGroup(
            "find", mode: .find, summary: "Apps, files and folders", toggle: "find", toggleLabel: "Files and folders",
            features: ["apps", "nlfind", "recent"]),
        PrefixGroup(
            "commands", mode: .commands, summary: "System, System Settings, web shortcuts, media, ports and capture",
            features: ["syscmd", "web", "media", "ports", "capture", "links", "winsettings"]),
        PrefixGroup(
            "calc", mode: .calc, summary: "Math, units, currency, time zones and developer tools",
            features: ["math", "devutils"]),
        PrefixGroup(
            "query", mode: .query, summary: "Your AI providers", toggle: "query", toggleLabel: "Ask",
            features: ["explain"]),
        PrefixGroup(
            "translate", mode: .translate, summary: "Text into your language, with your AI providers",
            features: ["translate"]),
        PrefixGroup("windows", mode: .windows, summary: "Open windows", features: ["windows"]),
        PrefixGroup("snippets", mode: .snippets, summary: "Saved text snippets", features: ["snippets"]),
        PrefixGroup("clipboard", mode: .clipboard, summary: "Clipboard history", features: ["clipboard"]),
        PrefixGroup("emoji", mode: .emoji, summary: "Emojis and symbols", features: ["emoji"]),
        PrefixGroup(
            "everywhere", mode: nil, title: "Everywhere", summary: "Applies to every search", features: ["frecency"]),
    ]

    /// Features with a page or switch of their own; the Prefixes page leaves them out.
    public static let elsewhere = ["snip", "files"]

    /// The group that collects features no other group lists, so a new feature never disappears.
    public static let other = PrefixGroup(
        "other", mode: nil, title: "Other", summary: "Modules without a prefix", features: [])

    /// The groups to show with their features, in order. A group with no feature and no switch is left out.
    public static func layout(_ views: [FeatureView]) -> [(group: PrefixGroup, features: [FeatureView])] {
        let listed = Set(all.flatMap(\.features) + elsewhere)
        let rest = views.filter { !listed.contains($0.id) }
        let groups = rest.isEmpty ? all : all + [other]
        return groups.compactMap { group in
            let features =
                group.id == other.id ? rest : group.features.compactMap { id in views.first { $0.id == id } }
            return features.isEmpty && group.toggle == nil ? nil : (group, features)
        }
    }
}
