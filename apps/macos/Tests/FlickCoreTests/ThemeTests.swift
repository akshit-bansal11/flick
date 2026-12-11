import CryptoKit
import XCTest

@testable import FlickCore

final class ThemeTests: XCTestCase {
    private func seed(_ json: String) throws -> Seed {
        try JSONDecoder().decode(Seed.self, from: Data(json.utf8))
    }

    private func seedJSON(panel: String = "#11161c", sel: String? = nil, bg: String = "#0b0f14") -> String {
        let selField = sel.map { ", \"sel\": \"\($0)\"" } ?? ""
        return """
            {"id": "t", "name": "T", "source": "imported", "bg": "\(bg)", "panel": "\(panel)", \
            "text": "#e6edf3", "muted": "#9aa7b4", "accent": "#5fa8ff"\(selField)}
            """
    }

    // MARK: Shared vectors

    func testSharedThemeVectors() throws {
        let rows = try Vectors.rows("themes.txt")
        let registry = try ThemeRegistry.builtin()
        let themeRows = rows.filter { $0[0] == "THEME" }
        XCTAssertEqual(themeRows.count, registry.themes.count, "every bundled theme has a vector row")
        for row in themeRows {
            let theme = try XCTUnwrap(registry.get(row[1]), row[1])
            let r = theme.resolved.roles
            XCTAssertEqual(theme.resolved.dark, row[2] == "true", row[1])
            let roles = [
                r.bg, r.panel, r.surface, r.line, r.text, r.muted, r.accent, r.accentText, r.onAccent, r.sel, r.ok,
                r.warn, r.err,
            ]
            XCTAssertEqual(roles, Array(row[3...15]), row[1])
            let q = theme.resolved.ratios
            let ratios = [q.text, q.muted, q.accentText, q.onAccent, q.selText, q.mutedBg, q.mutedSel]
            for (got, want) in zip(ratios, row[16...]) {
                XCTAssertEqual(got, try XCTUnwrap(Double(want)), accuracy: 0.002, row[1])
            }
        }
        for row in rows where row[0] == "COLOUR" {
            XCTAssertEqual(Colour.parse(row[1]).map(Colour.toHex) ?? "-", row[2], row[1])
        }
    }

    func testEveryBundledThemeIsReadable() throws {
        let registry = try ThemeRegistry.builtin()
        XCTAssertGreaterThan(registry.themes.count, 10)
        XCTAssertEqual(Set(registry.themes.map(\.seed.id)).count, registry.themes.count)
        for theme in registry.themes {
            let q = theme.resolved.ratios
            for ratio in [q.text, q.muted, q.accentText, q.onAccent, q.selText, q.mutedBg, q.mutedSel] {
                XCTAssertGreaterThanOrEqual(ratio, 4.5, theme.seed.id)
            }
        }
    }

    func testDefaultsComeFirstAndMatchTheirScheme() throws {
        let registry = try ThemeRegistry.builtin()
        XCTAssertEqual(registry.defaultFor(dark: true).seed.id, Brand.defaultThemeId)
        XCTAssertEqual(registry.defaultFor(dark: false).seed.id, Brand.defaultThemeLightId)
        XCTAssertTrue(registry.defaultFor(dark: true).resolved.dark)
        XCTAssertFalse(registry.defaultFor(dark: false).resolved.dark)
        XCTAssertEqual(registry.defaultFor(dark: true).seed.name, "Dark Modern")
        XCTAssertEqual(registry.defaultFor(dark: false).seed.name, "Light Modern")
        XCTAssertEqual(registry.defaultFor(dark: true).resolved.roles.bg, "#181818")
        XCTAssertEqual(registry.defaultFor(dark: false).resolved.roles.bg, "#f8f8f8")
    }

    func testDuskAndDayStayListedUnderTheirIds() throws {
        let registry = try ThemeRegistry.builtin()
        let dusk = try XCTUnwrap(registry.get(Brand.duskThemeId))
        let day = try XCTUnwrap(registry.get(Brand.dayThemeId))
        XCTAssertEqual(dusk.seed.name, "Flick Dusk")
        XCTAssertEqual(day.seed.name, "Flick Day")
        XCTAssertTrue(dusk.resolved.dark)
        XCTAssertFalse(day.resolved.dark)
    }

    func testBundledSeedsMatchTheirRecordedHashes() throws {
        let rows = try Vectors.rows("data-hashes.txt").filter { $0[0] == "H" }
        XCTAssertEqual(rows.count, Seeds.files.count)
        for row in rows {
            let name = row[1].replacingOccurrences(of: "seeds/", with: "").replacingOccurrences(of: ".json", with: "")
            let digest = SHA256.hash(data: try Seeds.data(name)).map { String(format: "%02x", $0) }.joined()
            XCTAssertEqual(digest, row[2], row[1])
        }
    }

    // MARK: Colour maths

    func testParseHex() {
        XCTAssertEqual(Colour.parseHex("#fff"), RGB(255, 255, 255))
        XCTAssertEqual(Colour.parseHex("#0B0f14"), RGB(0x0B, 0x0F, 0x14))
        XCTAssertNil(Colour.parseHex("#abcd"))
        XCTAssertNil(Colour.parseHex("abc"))
        XCTAssertNil(Colour.parseHex("#12345g"))
    }

    func testOklchEndpointsAndErrors() {
        XCTAssertEqual(Colour.parseOklch("oklch(1 0 0)"), RGB(255, 255, 255))
        XCTAssertEqual(Colour.parseOklch("oklch(0 0 0)"), RGB(0, 0, 0))
        XCTAssertEqual(Colour.parseOklch("oklch(100% 0 0)"), RGB(255, 255, 255))
        XCTAssertNil(Colour.parseOklch("oklch(1.5 0 0)"))
        XCTAssertNil(Colour.parseOklch("oklch(0.5 -0.1 0)"))
        XCTAssertNil(Colour.parseOklch("oklch(0.5 0.1)"))
        XCTAssertNil(Colour.parseOklch("oklch(0.5 0.1 20 1)"))
        XCTAssertNil(Colour.parseOklch("hsl(1 2 3)"))
    }

    func testToHexRoundTripsAndPads() {
        XCTAssertEqual(Colour.toHex(RGB(0, 10, 255)), "#000aff")
        XCTAssertEqual(Colour.parseHex(Colour.toHex(RGB(1, 2, 3))), RGB(1, 2, 3))
    }

    func testContrastExtremes() {
        XCTAssertEqual(Colour.luminance(.white), 1, accuracy: 1e-9)
        XCTAssertEqual(Colour.luminance(.black), 0, accuracy: 1e-9)
        XCTAssertEqual(Colour.ratio(.black, .white), 21, accuracy: 1e-9)
        XCTAssertEqual(Colour.ratio(.white, .black), 21, accuracy: 1e-9)
    }

    func testMixEnds() {
        XCTAssertEqual(Colour.mix(.black, .white, 0), .black)
        XCTAssertEqual(Colour.mix(.black, .white, 1), .white)
        XCTAssertEqual(Colour.mix(.black, .white, 0.5), RGB(128, 128, 128))
    }

    func testLiftReachesTheTargetOrThePole() {
        let panel = RGB(0x11, 0x16, 0x1C)
        let lifted = Colour.liftAll(RGB(0x33, 0x33, 0x33), [panel], 4.5)
        XCTAssertGreaterThanOrEqual(Colour.ratio(lifted, panel), 4.5)
        XCTAssertEqual(Colour.liftAll(.white, [panel], 4.5), .white)
        // Mid grey contrasts better with black (5.3:1) than white (3.9:1), so the unreachable target returns black.
        XCTAssertEqual(Colour.liftAll(RGB(0x80, 0x80, 0x80), [RGB(0x80, 0x80, 0x80)], 21), .black)
    }

    // MARK: Role derivation

    func testBadColourNamesItsField() throws {
        XCTAssertThrowsError(try Derive.resolve(seed(seedJSON(bg: "nope")))) { error in
            XCTAssertEqual(error as? ThemeError, .badColour(field: "bg"))
        }
    }

    func testSelEqualToPanelIsDerivedInstead() throws {
        let resolved = try Derive.resolve(seed(seedJSON(sel: "#11161c")))
        XCTAssertNotEqual(resolved.roles.sel, resolved.roles.panel)
        let sel = try XCTUnwrap(Colour.parseHex(resolved.roles.sel))
        let panel = try XCTUnwrap(Colour.parseHex(resolved.roles.panel))
        XCTAssertGreaterThanOrEqual(Colour.ratio(sel, panel), Derive.minSelContrast)
        XCTAssertGreaterThanOrEqual(resolved.ratios.selText, 4.5)
    }

    func testDistinctSelIsKept() throws {
        XCTAssertEqual(try Derive.resolve(seed(seedJSON(sel: "#1d2a33"))).roles.sel, "#1d2a33")
    }

    func testMidGreyTextOnSolarizedStepsSelDarker() throws {
        let json = """
            {"id": "t", "name": "T", "source": "imported", "bg": "#00212b", "panel": "#002b36", \
            "text": "#839496", "muted": "#839496", "accent": "#197271", "sel": "#005a6f"}
            """
        let resolved = try Derive.resolve(seed(json))
        let sel = try XCTUnwrap(Colour.parseHex(resolved.roles.sel))
        let panel = try XCTUnwrap(Colour.parseHex(resolved.roles.panel))
        XCTAssertGreaterThanOrEqual(Colour.ratio(sel, panel), Derive.minSelContrast)
        XCTAssertGreaterThanOrEqual(resolved.ratios.selText, 4.5)
    }

    func testLightPanelIsNotDark() throws {
        let json = """
            {"id": "t", "name": "T", "source": "imported", "bg": "#f0f0f0", "panel": "#fafafa", \
            "text": "#383a42", "muted": "#383a42", "accent": "#f5f5f5"}
            """
        XCTAssertFalse(try Derive.resolve(seed(json)).dark)
    }
}
