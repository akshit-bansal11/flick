import XCTest

@testable import FlickCore

final class SysSettingsTests: XCTestCase {
    private func feature() throws -> (SysSettingsFeature, FakeSettingsOpener) {
        let opener = FakeSettingsOpener()
        let feature = SysSettingsFeature(opener: opener, appearance: FakeAppearance())
        try feature.start(makeCtx())
        return (feature, opener)
    }

    func testEveryPaneUrlUsesTheSchemeAndIdsAreUnique() {
        var ids = Set<String>()
        for pane in SettingsPane.all {
            XCTAssertTrue(pane.url.hasPrefix("x-apple.systempreferences:"), pane.id)
            XCTAssertTrue(ids.insert(pane.id).inserted, "duplicate id \(pane.id)")
        }
        for toggle in DarkToggle.all {
            XCTAssertTrue(ids.insert(toggle.id).inserted, "duplicate id \(toggle.id)")
        }
    }

    func testEmptyTextGivesNoRows() {
        XCTAssertTrue(SysSettingsFeature.rows("  ", dark: nil).isEmpty)
    }

    func testDarkModeRowsCarryTheLastState() {
        let rows = SysSettingsFeature.rows("toggle dark mode", dark: true)
        XCTAssertEqual(rows.first?.id, "winset:dark_toggle")
        XCTAssertEqual(rows.first?.subtitle, "Dark mode is on")
        XCTAssertEqual(SysSettingsFeature.rows("light mode", dark: nil).first?.id, "winset:dark_off")
        XCTAssertTrue(SysSettingsFeature.rows("dark", dark: nil).count <= SysSettingsFeature.limit)
    }

    func testToggleIdsMapToActions() {
        XCTAssertEqual(DarkToggle.action(for: "dark_on"), .on)
        XCTAssertEqual(DarkToggle.action(for: "dark_off"), .off)
        XCTAssertEqual(DarkToggle.action(for: "dark_toggle"), .toggle)
        XCTAssertNil(DarkToggle.action(for: "wifi"))
    }

    func testToggleRunsAndTheNextQueryShowsTheState() async throws {
        let (feature, _) = try feature()
        let row = try XCTUnwrap(feature.query(commandInput("dark mode on")).first { $0.id == "winset:dark_on" })
        XCTAssertEqual(row.subtitle, "Switch between dark and light")
        let outcome = try await feature.execute(row, Action(kind: .primary))
        XCTAssertEqual(outcome, .done)
        XCTAssertEqual(feature.query(commandInput("dark mode on")).first?.subtitle, "Dark mode is on")
        feature.stop()
        XCTAssertEqual(feature.query(commandInput("dark mode on")).first?.subtitle, "Switch between dark and light")
    }

    func testOnlyPaneUrlsOfTheSchemeOpen() async throws {
        let (feature, opener) = try feature()
        let good = Item(
            id: "winset:x", kind: .command, title: "x", source: "winsettings", actions: [.primary],
            payload: .object(["uri": .string("x-apple.systempreferences:abc")]))
        let outcome = try await feature.execute(good, Action(kind: .primary))
        XCTAssertEqual(outcome, .hideLauncher)
        XCTAssertEqual(opener.opened, ["x-apple.systempreferences:abc"])
        var forged = good
        forged.payload = .object(["uri": .string("https://example.com")])
        do {
            _ = try await feature.execute(forged, Action(kind: .primary))
            XCTFail("expected an error")
        } catch let error as FeatureError {
            XCTAssertEqual(error, .other("unknown settings row"))
        }
        XCTAssertEqual(opener.opened.count, 1)
    }
}
