import Foundation

/// A theme as authored: a handful of colours; the rest is derived. Colours are `#rgb`, `#rrggbb` or `oklch()`.
public struct Seed: Codable, Equatable {
    /// Where a seed comes from.
    public enum Source: String, Codable {
        case builtin, port, imported
    }

    public let id: String
    public let name: String
    public let source: Source
    public let bg: String
    public let panel: String
    public let text: String
    public let muted: String
    public let accent: String
    public let sel: String?
    public let line: String?
    public let surface: String?
    public let upstream: String?
}

/// Errors from the theme engine. Messages never carry user text.
public enum ThemeError: Error, Equatable {
    /// A seed colour field is not a colour.
    case badColour(field: String)
    /// A theme id is repeated.
    case duplicateId
    /// No colours can make every role reach 4.5:1 on this seed.
    case unreadable(worst: String)
    /// A bundled seed file is missing or is not valid JSON.
    case badSeedFile(name: String)
}

/// The thirteen roles the UI paints with, as lowercase `#rrggbb`.
public struct Roles: Equatable {
    public let bg: String
    public let panel: String
    public let surface: String
    public let line: String
    public let text: String
    public let muted: String
    public let accent: String
    public let accentText: String
    public let onAccent: String
    public let sel: String
    public let ok: String
    public let warn: String
    public let err: String
}

/// Contrast ratios of the final roles.
public struct Ratios: Equatable {
    /// Text, worst of panel and bg.
    public let text: Double
    /// Muted on panel.
    public let muted: Double
    /// Accent text on panel.
    public let accentText: Double
    /// On-accent text on accent.
    public let onAccent: Double
    /// Text on sel.
    public let selText: Double
    /// Muted on bg.
    public let mutedBg: Double
    /// Muted on sel.
    public let mutedSel: Double
}

/// A resolved theme.
public struct Resolved: Equatable {
    /// True when the panel is dark.
    public let dark: Bool
    public let roles: Roles
    public let ratios: Ratios
}

/// Role derivation, a port of `crates/launcher-core/src/theme/derive.rs`: a `Seed` becomes the thirteen roles,
/// every text role contrast-checked.
public enum Derive {
    private static let target = 4.5
    /// Least contrast ratio a selected-row colour needs against the panel to be visible.
    public static let minSelContrast = 1.1
    private static let darkStatus = [RGB(0x4C, 0xC3, 0x8A), RGB(0xEA, 0xB8, 0x5C), RGB(0xF6, 0xAD, 0xA6)]
    private static let lightStatus = [RGB(0x16, 0x58, 0x3B), RGB(0x6C, 0x46, 0x00), RGB(0x8C, 0x2C, 0x22)]

    private static func colour(_ field: String, _ s: String) throws -> RGB {
        guard let c = Colour.parse(s) else { throw ThemeError.badColour(field: field) }
        return c
    }

    private static func optional(_ field: String, _ s: String?) throws -> RGB? {
        try s.map { try colour(field, $0) }
    }

    /// A selected-row colour at least `minSelContrast` from `panel` that still holds `text` at the target.
    /// Tries tints toward `text` first, then toward the opposite pole.
    private static func visibleSel(panel: RGB, text: RGB) -> RGB? {
        let away = Colour.luminance(text) > Colour.luminance(panel) ? RGB.black : RGB.white
        for pole in [text, away] {
            for i in 1...12 {
                let c = Colour.mix(panel, pole, Double(i) * 0.04)
                if Colour.ratio(c, panel) >= minSelContrast && Colour.ratio(text, c) >= target { return c }
            }
        }
        return nil
    }

    /// Derives every role from `seed`, lifting text colours to 4.5:1.
    public static func resolve(_ seed: Seed) throws -> Resolved {
        let bg = try colour("bg", seed.bg)
        let panel = try colour("panel", seed.panel)
        let accent = try colour("accent", seed.accent)
        let dark = Colour.luminance(panel) < 0.5

        let text = try Colour.liftAll(colour("text", seed.text), [panel, bg], target)

        // A seed `sel` too close to the panel would hide the selected row, so it counts as absent.
        let given = try optional("sel", seed.sel).flatMap { Colour.ratio($0, panel) >= minSelContrast ? $0 : nil }
        var sel = given ?? Colour.mix(panel, accent, dark ? 0.22 : 0.16)
        for _ in 0..<20 {
            if Colour.ratio(text, sel) >= target { break }
            sel = Colour.mix(sel, panel, 0.15)
        }
        if Colour.ratio(text, sel) < target { sel = panel }
        if Colour.ratio(sel, panel) < minSelContrast { sel = visibleSel(panel: panel, text: text) ?? sel }

        let on = [panel, bg, sel]
        let muted = try Colour.liftAll(colour("muted", seed.muted), on, target)
        let accentText = Colour.liftAll(accent, on, target)

        let line = try optional("line", seed.line) ?? Colour.mix(panel, text, 0.14)
        let surface = try optional("surface", seed.surface) ?? Colour.mix(panel, text, dark ? 0.04 : 0.07)

        let onAccent = [bg, panel, .white, RGB(0x11, 0x11, 0x11), .black].reduce(bg) { best, c in
            Colour.ratio(c, accent) > Colour.ratio(best, accent) ? c : best
        }

        let status = (dark ? darkStatus : lightStatus).map { Colour.liftAll($0, [panel, bg, sel], target) }

        let ratios = Ratios(
            text: Colour.minRatio(text, [panel, bg]),
            muted: Colour.ratio(muted, panel),
            accentText: Colour.ratio(accentText, panel),
            onAccent: Colour.ratio(onAccent, accent),
            selText: Colour.ratio(text, sel),
            mutedBg: Colour.ratio(muted, bg),
            mutedSel: Colour.ratio(muted, sel))
        let checks = [
            ("text", ratios.text, "panel or bg"), ("muted", ratios.muted, "panel"),
            ("accent_text", ratios.accentText, "panel"), ("on_accent", ratios.onAccent, "accent"),
            ("text", ratios.selText, "sel"), ("muted", ratios.mutedBg, "bg"), ("muted", ratios.mutedSel, "sel"),
        ]
        if let bad = checks.first(where: { $0.1 < target }) {
            throw ThemeError.unreadable(worst: "\(bad.0) \(String(format: "%.2f", bad.1)) on \(bad.2)")
        }

        let hex = Colour.toHex
        return Resolved(
            dark: dark,
            roles: Roles(
                bg: hex(bg), panel: hex(panel), surface: hex(surface), line: hex(line), text: hex(text),
                muted: hex(muted), accent: hex(accent), accentText: hex(accentText), onAccent: hex(onAccent),
                sel: hex(sel), ok: hex(status[0]), warn: hex(status[1]), err: hex(status[2])),
            ratios: ratios)
    }
}
