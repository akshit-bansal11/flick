import Foundation

/// The bundled seed files (`Resources/seeds`), byte copies of `crates/launcher-core/src/theme/seeds`.
public enum Seeds {
    /// File names, without the extension.
    public static let files = ["flick", "ports"]

    /// The bytes of one bundled seed file.
    public static func data(_ name: String) throws -> Data {
        guard let url = Bundle.module.url(forResource: name, withExtension: "json", subdirectory: "seeds"),
            let data = try? Data(contentsOf: url)
        else { throw ThemeError.badSeedFile(name: name) }
        return data
    }
}

/// A seed together with its derived, contrast-checked roles.
public struct Theme: Equatable {
    public let seed: Seed
    public let resolved: Resolved
}

/// All themes available to the app, in display order: the two defaults, Flick Dusk and Day, then every bundled seed.
public struct ThemeRegistry {
    public let themes: [Theme]

    static let vscode = "https://raw.githubusercontent.com/microsoft/vscode/main/extensions/theme-defaults/themes"

    /// The defaults, Dark Modern and Light Modern, ported from VS Code: the same strings as
    /// `packages/tokens/palette.css` and `default_seed` in `theme/registry.rs`, where the upstream keys of `sel` and
    /// `surface` are named. Order: bg, panel, text, muted, accent, sel, line, surface.
    static func defaultSeed(dark: Bool) -> Seed {
        let c =
            dark
            ? ["#181818", "#1f1f1f", "#cccccc", "#9d9d9d", "#0078d4", "#04395e", "#2b2b2b", "#313131"]
            : ["#f8f8f8", "#ffffff", "#3b3b3b", "#3b3b3b", "#005fb8", "#e8e8e8", "#e5e5e5", "#f2f2f2"]
        let file = dark ? "dark_modern" : "light_modern"
        return Seed(
            id: dark ? Brand.defaultThemeId : Brand.defaultThemeLightId,
            name: dark ? "Dark Modern" : "Light Modern", source: .port,
            bg: c[0], panel: c[1], text: c[2], muted: c[3], accent: c[4], sel: c[5], line: c[6], surface: c[7],
            upstream: "\(vscode)/\(file).json")
    }

    /// Flick Dusk and Flick Day, the defaults until 2026-12-09, kept so a stored choice still resolves: the same
    /// strings as `flick_seed` in `theme/registry.rs`. Order: bg, panel, text, muted, accent, sel, line, surface.
    static func flickSeed(dark: Bool) -> Seed {
        let id = dark ? Brand.duskThemeId : Brand.dayThemeId
        let c =
            dark
            ? [
                "oklch(0.195 0.006 75)", "oklch(0.228 0.007 75)", "oklch(0.93 0.01 80)", "oklch(0.75 0.012 75)",
                "oklch(0.76 0.12 42)", "oklch(0.31 0.02 50)", "oklch(0.36 0.008 75)", "oklch(0.268 0.008 75)",
            ]
            : [
                "oklch(0.972 0.006 85)", "oklch(0.99 0.004 85)", "oklch(0.25 0.01 70)", "oklch(0.47 0.012 70)",
                "oklch(0.55 0.15 38)", "oklch(0.905 0.03 55)", "oklch(0.84 0.01 80)", "oklch(0.944 0.008 82)",
            ]
        return Seed(
            id: id, name: "\(Brand.displayName) \(dark ? "Dusk" : "Day")", source: .builtin,
            bg: c[0], panel: c[1], text: c[2], muted: c[3], accent: c[4], sel: c[5], line: c[6], surface: c[7],
            upstream: nil)
    }

    /// The defaults, Flick Dusk and Day, then every bundled seed. Throws when a bundled seed is invalid or repeats an
    /// id.
    public static func builtin() throws -> ThemeRegistry {
        var seeds = [defaultSeed(dark: true), defaultSeed(dark: false), flickSeed(dark: true), flickSeed(dark: false)]
        for name in Seeds.files {
            guard let list = try? JSONDecoder().decode([Seed].self, from: Seeds.data(name)) else {
                throw ThemeError.badSeedFile(name: name)
            }
            seeds += list
        }
        var seen = Set<String>()
        var themes: [Theme] = []
        for seed in seeds {
            guard seen.insert(seed.id).inserted else { throw ThemeError.duplicateId }
            let resolved = try Derive.resolve(seed)
            themes.append(Theme(seed: seed, resolved: resolved))
        }
        return ThemeRegistry(themes: themes)
    }

    /// The theme with this id.
    public func get(_ id: String) -> Theme? {
        themes.first { $0.seed.id == id }
    }

    /// The code default for the dark or light scheme. `builtin()` puts both first, so this cannot miss.
    public func defaultFor(dark: Bool) -> Theme {
        themes[dark ? 0 : 1]
    }
}
