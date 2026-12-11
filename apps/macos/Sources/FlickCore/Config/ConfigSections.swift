import Foundation

/// The colour schemes Appearance accepts.
public let colourSchemes = ["system", "dark", "light"]

extension TomlTable {
    mutating func put(_ key: String, _ value: String) {
        self[key] = .string(value)
    }

    mutating func put(_ key: String, _ value: Bool) {
        self[key] = .bool(value)
    }

    mutating func put<T: BinaryInteger>(_ key: String, _ value: T) {
        self[key] = .integer(Int64(value))
    }

    mutating func put(_ key: String, strings: [String]) {
        self[key] = .array(strings.map { .string($0) })
    }

    mutating func put(_ key: String, optional value: String?) {
        self[key] = value.map { .string($0) }
    }
}

/// `[general]`
public struct General: Equatable, Sendable {
    /// Launcher hotkey.
    public var hotkey = "Alt+Space"
    /// Explain hotkey.
    public var explainHotkey = "Alt+Shift+Space"
    /// The pre-appearance `theme` key: read once, moved to `appearance.scheme` on load, never written.
    public var legacyTheme: String?
    /// Start at login.
    public var launchAtStartup = false
    /// Whether the first-run flow finished.
    public var firstRunDone = false
    /// Whether the tutorial was finished or skipped.
    public var tutorialDone = false
    /// Ask GitHub at most once a day whether a newer release exists.
    public var checkUpdates = true
    /// Whether the one-time import of Snipslate's settings has run (Windows only; kept untouched).
    public var snipslateMigrated = false

    /// The defaults.
    public init() {}

    init(_ r: TableReader) throws {
        self.init()
        hotkey = try r.string("hotkey", hotkey)
        explainHotkey = try r.string("explain_hotkey", explainHotkey)
        legacyTheme = try r.optionalString("theme")
        launchAtStartup = try r.bool("launch_at_startup", launchAtStartup)
        firstRunDone = try r.bool("first_run_done", firstRunDone)
        tutorialDone = try r.bool("tutorial_done", tutorialDone)
        checkUpdates = try r.bool("check_updates", checkUpdates)
        snipslateMigrated = try r.bool("snipslate_migrated", snipslateMigrated)
    }

    func apply(to t: inout TomlTable) {
        t.put("hotkey", hotkey)
        t.put("explain_hotkey", explainHotkey)
        t["theme"] = nil
        t.put("launch_at_startup", launchAtStartup)
        t.put("first_run_done", firstRunDone)
        t.put("tutorial_done", tutorialDone)
        t.put("check_updates", checkUpdates)
        t.put("snipslate_migrated", snipslateMigrated)
    }
}

/// `[appearance]`
public struct Appearance: Equatable, Sendable {
    /// The pre-themes `theme` key: read once by `migrateLegacy`, never written.
    public var legacyTheme: String?
    /// One of `colourSchemes`.
    public var scheme = "system"
    /// Theme id for the dark scheme; `nil` means the built-in dark default.
    public var darkTheme: String?
    /// Theme id for the light scheme; `nil` means the built-in light default.
    public var lightTheme: String?

    /// The defaults.
    public init() {}

    init(_ r: TableReader) throws {
        self.init()
        legacyTheme = try r.optionalString("theme")
        scheme = try r.string("scheme", scheme)
        darkTheme = try r.optionalString("dark_theme")
        lightTheme = try r.optionalString("light_theme")
    }

    func apply(to t: inout TomlTable) {
        t["theme"] = nil
        t.put("scheme", scheme)
        t.put("dark_theme", optional: darkTheme)
        t.put("light_theme", optional: lightTheme)
    }

    /// Theme id for the dark scheme: the stored id or `Brand.defaultThemeId`.
    public var darkId: String { darkTheme ?? Brand.defaultThemeId }

    /// Theme id for the light scheme: the stored id or `Brand.defaultThemeLightId`.
    public var lightId: String { lightTheme ?? Brand.defaultThemeLightId }

    /// Maps the legacy `theme` value onto the two theme slots, once: the value is consumed, and nothing changes
    /// while a slot is already set. `frost` becomes the light theme; `midnight`, `aurora` and `ember` the dark
    /// theme; any other value leaves the defaults. When the old theme forced a scheme and `scheme` is `system`,
    /// the scheme becomes that one so the look is kept.
    public mutating func migrateLegacy() {
        guard let theme = legacyTheme else { return }
        legacyTheme = nil
        if darkTheme != nil || lightTheme != nil {
            return
        }
        let dark: Bool
        switch theme {
        case "frost": dark = false
        case "midnight", "aurora", "ember": dark = true
        default: return
        }
        if dark {
            darkTheme = theme
        } else {
            lightTheme = theme
        }
        if scheme == "system" {
            scheme = dark ? "dark" : "light"
        }
    }

    /// Checks the scheme and both theme slots. `lookup` returns whether an id is a dark theme, or `nil` for an
    /// unknown id. The dark slot must hold a dark theme and the light slot a light one. The message is shown to
    /// the user and holds only ids reduced to `[a-z0-9:-]`.
    public func validateThemes(_ lookup: (String) -> Bool?) -> String? {
        if !colourSchemes.contains(scheme) {
            return "scheme must be system, dark or light"
        }
        let slots = [("dark_theme", darkId, true), ("light_theme", lightId, false)]
        for (slot, id, wantDark) in slots {
            guard let isDark = lookup(id) else { return "\(slot): unknown theme \(Appearance.safeId(id))" }
            if isDark != wantDark {
                let kind = wantDark ? "dark" : "light"
                return "\(slot): \(Appearance.safeId(id)) is not a \(kind) theme"
            }
        }
        return nil
    }

    /// Keeps only `[a-z0-9:-]` so an id can be shown in an error without echoing arbitrary text.
    static func safeId(_ id: String) -> String {
        var out = String.UnicodeScalarView()
        for scalar in id.unicodeScalars where isIdScalar(scalar) {
            out.append(scalar)
        }
        return String(out)
    }

    private static func isIdScalar(_ scalar: Unicode.Scalar) -> Bool {
        switch scalar.value {
        case 0x61...0x7A, 0x30...0x39, 0x3A, 0x2D: return true
        default: return false
        }
    }
}

/// `[window]`
public struct WindowConfig: Equatable, Sendable {
    /// Most results visible at once.
    public var maxResults: UInt32 = 5

    /// The defaults.
    public init() {}

    init(_ r: TableReader) throws {
        self.init()
        maxResults = try r.uint32("max_results", maxResults)
    }

    func apply(to t: inout TomlTable) {
        t.put("max_results", maxResults)
    }
}

/// `[modes.find]`
public struct FindMode: Equatable, Sendable {
    /// Find mode enabled.
    public var enabled = true
    /// Indexed roots, known folder names or paths. "Videos" means Movies on the Mac.
    public var roots = ["Desktop", "Documents", "Downloads", "Pictures", "Videos", "Music"]
    /// Roots the user added.
    public var extraRoots: [String] = []
    /// Also index mounted volumes (drive roots on Windows).
    public var includeDrives = true

    /// The defaults.
    public init() {}

    init(_ r: TableReader) throws {
        self.init()
        enabled = try r.bool("enabled", enabled)
        roots = try r.strings("roots", roots)
        extraRoots = try r.strings("extra_roots", extraRoots)
        includeDrives = try r.bool("include_drives", includeDrives)
    }

    func apply(to t: inout TomlTable) {
        t.put("enabled", enabled)
        t.put("roots", strings: roots)
        t.put("extra_roots", strings: extraRoots)
        t.put("include_drives", includeDrives)
    }
}

/// `[modes.query]`
public struct QueryMode: Equatable, Sendable {
    /// Query (Ask) mode enabled.
    public var enabled = true
    /// `auto` or an effort level; the old `fast` and `think` still load.
    public var effort = "auto"
    /// Output token cap.
    public var maxTokens: UInt32 = 1024
    /// Last chosen thinking mode id (`<provider>/<model>`).
    public var thinkingMode: String?

    /// The defaults.
    public init() {}

    init(_ r: TableReader) throws {
        self.init()
        enabled = try r.bool("enabled", enabled)
        effort = try r.string("effort", effort)
        maxTokens = try r.uint32("max_tokens", maxTokens)
        thinkingMode = try r.optionalString("thinking_mode")
    }

    func apply(to t: inout TomlTable) {
        t.put("enabled", enabled)
        t.put("effort", effort)
        t.put("max_tokens", maxTokens)
        t.put("thinking_mode", optional: thinkingMode)
    }
}

/// `[modes]`
public struct Modes: Equatable, Sendable {
    /// Find mode.
    public var find = FindMode()
    /// Query mode.
    public var query = QueryMode()

    /// The defaults.
    public init() {}

    init(_ r: TableReader) throws {
        find = try FindMode(r.section("find"))
        query = try QueryMode(r.section("query"))
    }

    func apply(to t: inout TomlTable) {
        t.edit("find") { find.apply(to: &$0) }
        t.edit("query") { query.apply(to: &$0) }
    }
}

/// `[apps]`
public struct AppsConfig: Equatable, Sendable {
    /// Scan for programs (Windows only; kept untouched).
    public var scanPrograms = true
    /// Folders excluded from the scan. Absent means `defaultSkip`; `[]` means nothing is excluded.
    public var skip = defaultSkip

    /// The defaults.
    public init() {}

    init(_ r: TableReader) throws {
        self.init()
        scanPrograms = try r.bool("scan_programs", scanPrograms)
        skip = try r.strings("skip", skip)
    }

    func apply(to t: inout TomlTable) {
        t.put("scan_programs", scanPrograms)
        t.put("skip", strings: skip)
    }
}

/// `[home]`
public struct HomeConfig: Equatable, Sendable {
    /// Pinned item ids (`app:` or `file:` keys), in pin order.
    public var pins: [String] = []

    /// The defaults.
    public init() {}

    init(_ r: TableReader) throws {
        pins = try r.strings("pins", [])
    }

    func apply(to t: inout TomlTable) {
        t.put("pins", strings: pins)
    }
}
