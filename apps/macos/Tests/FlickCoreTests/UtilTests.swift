import XCTest

@testable import FlickCore

final class UtilTests: XCTestCase {
    func testSelectionWrapsBothWays() {
        XCTAssertEqual(Selection.step(0, count: 3, by: 1), 1)
        XCTAssertEqual(Selection.step(2, count: 3, by: 1), 0)
        XCTAssertEqual(Selection.step(0, count: 3, by: -1), 2)
        XCTAssertEqual(Selection.step(1, count: 3, by: -4), 0)
    }

    func testSelectionOfAnEmptyListIsZero() {
        XCTAssertEqual(Selection.step(0, count: 0, by: 1), 0)
    }

    func testHighlightFindsTheFirstCaseInsensitiveMatch() throws {
        let title = "Quarterly Notes"
        let hit = try XCTUnwrap(Highlight.range(of: "notes", in: title))
        XCTAssertEqual(String(title[hit]), "Notes")
        XCTAssertNil(Highlight.range(of: "zzz", in: title))
        XCTAssertNil(Highlight.range(of: "  ", in: title))
        XCTAssertNil(Highlight.range(of: "", in: title))
    }

    func testHighlightIgnoresDiacritics() throws {
        let title = "Café"
        let hit = try XCTUnwrap(Highlight.range(of: "cafe", in: title))
        XCTAssertEqual(String(title[hit]), "Café")
    }

    func testTypingKeepsPlainTextOnly() {
        XCTAssertEqual(Typing.insertable("a"), "a")
        XCTAssertEqual(Typing.insertable("é!"), "é!")
        XCTAssertNil(Typing.insertable("\u{7F}"))
        XCTAssertNil(Typing.insertable("\r"))
        XCTAssertNil(Typing.insertable("\u{F700}"))
        XCTAssertNil(Typing.insertable(nil))
        XCTAssertNil(Typing.insertable(""))
    }

    func testTrayItemsInDisplayOrder() {
        let items = TrayMenuModel.items(hotkey: "Alt+Space", update: nil)
        XCTAssertEqual(items.map(\.action), [.open, .settings, .update, .quit])
        XCTAssertEqual(items.map(\.label), ["open", "settings", "check for updates", "quit"])
        XCTAssertEqual(items[0].keys, "alt space")
    }

    func testTrayOffersTheFoundUpdate() {
        let items = TrayMenuModel.items(hotkey: "Cmd+Shift+K", update: "1.2.0")
        XCTAssertEqual(items[2].label, "update available: 1.2.0")
        XCTAssertEqual(items[0].keys, "shift cmd k")
    }

    func testTrayShowsStopRecordingAtTopWhileRecording() {
        let items = TrayMenuModel.items(hotkey: "Alt+Space", update: "1.2.0", recording: true)
        XCTAssertEqual(items.map(\.action), [.stopRecording, .open, .settings, .update, .quit])
        XCTAssertEqual(items[0].label, "Stop recording")
        XCTAssertEqual(items[3].label, "update available: 1.2.0")
    }

    func testTrayKeyTextOfAnUnparsableHotkeyIsEmpty() {
        XCTAssertEqual(TrayMenuModel.keyText("Hyper+K"), "")
    }

    func testMotionIsZeroWhenReduced() {
        XCTAssertEqual(Tokens.Motion.duration(Tokens.Motion.press, reduceMotion: true), 0)
        XCTAssertEqual(Tokens.Motion.duration(Tokens.Motion.press, reduceMotion: false), 0.120)
    }

    func testTabsCompactPastSix() {
        XCTAssertFalse(Tokens.tabsCompact(count: 6))
        XCTAssertTrue(Tokens.tabsCompact(count: 9))
    }

    func testTrayCardHeightAddsUp() {
        let size = Tokens.Size.self
        let separator = Tokens.Space.sp2 * 2 + size.hairline
        let total = size.menuHead + Tokens.Space.sp3 * 2 + size.menuItem * 4 + separator
        XCTAssertEqual(total, size.menuHeight)
    }

    func testBrandIdsMatchTheRustBrand() {
        XCTAssertEqual(Brand.bundleId, "dev.akshitbansal.flick")
        XCTAssertEqual(Brand.defaultThemeId, "dark-modern")
        XCTAssertEqual(Brand.defaultThemeLightId, "light-modern")
        XCTAssertEqual(Brand.duskThemeId, "flick-default")
        XCTAssertEqual(Brand.dayThemeId, "flick-default-light")
    }
}
