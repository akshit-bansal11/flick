import XCTest

@testable import FlickCore

final class AskKeyRulesTests: XCTestCase {
    override func setUp() {
        Shortcuts.setBindings([:])
        addTeardownBlock { Shortcuts.setBindings([:]) }
    }

    private func press(_ key: String, command: Bool = false, control: Bool = false, shift: Bool = false) -> KeyInput {
        KeyInput(key, command: command, control: control, shift: shift)
    }

    func testAnOverrideMovesTheShortcutAndTheOldChordStopsMatching() {
        XCTAssertEqual(Shortcuts.id(for: .query, press("T", command: true)), "model")
        Shortcuts.setBindings(["model": "Cmd+M"])
        XCTAssertEqual(Shortcuts.id(for: .query, press("M", command: true)), "model")
        XCTAssertNil(Shortcuts.id(for: .query, press("T", command: true)))
        XCTAssertEqual(Shortcuts.table.first { $0.id == "model" }?.keys, "Cmd+M")
        XCTAssertEqual(Shortcuts.inScope("query").first { $0.id == "model" }?.keys, "Cmd+M")
    }

    func testTheOtherTwoKeysMoveToo() {
        Shortcuts.setBindings(["effort": "Ctrl+E", "tabPrev": "Alt+Left"])
        XCTAssertEqual(Shortcuts.id(for: .query, press("E", control: true)), "effort")
        XCTAssertNil(Shortcuts.id(for: .query, press("Tab", shift: true)))
        XCTAssertEqual(Shortcuts.id(for: nil, KeyInput("Left", option: true)), "tabPrev")
        XCTAssertNil(Shortcuts.id(for: nil, press("Tab", control: true, shift: true)))
    }

    func testEmptyBindingsRestoreTheDefaults() {
        Shortcuts.setBindings(["model": "Cmd+M"])
        Shortcuts.setBindings([:])
        XCTAssertEqual(Shortcuts.id(for: .query, press("T", command: true)), "model")
    }

    func testBindingsThatAreNotRebindableOrNotChordsAreIgnored() {
        Shortcuts.setBindings(["open": "Cmd+O", "model": "Hyper+K", "effort": ""])
        XCTAssertEqual(Shortcuts.table.first { $0.id == "open" }?.keys, "Enter")
        XCTAssertEqual(Shortcuts.table.first { $0.id == "model" }?.keys, "Cmd+T")
        XCTAssertEqual(Shortcuts.table.first { $0.id == "effort" }?.keys, "Shift+Tab")
    }

    func testAChordIsWrittenTheWayAPressedKeyWritesIt() {
        XCTAssertEqual(AskKeyRules.normalize("shift+cmd+k"), "Cmd+Shift+K")
        XCTAssertEqual(AskKeyRules.normalize("Alt+Ctrl+tab"), "Ctrl+Alt+Tab")
        XCTAssertEqual(AskKeyRules.normalize("Tab"), "Tab")
        XCTAssertNil(AskKeyRules.normalize("Cmd+Nonsense"))
        XCTAssertNil(AskKeyRules.normalize("Cmd+"))
    }

    func testShapeCheckMatchesTheRustOne() {
        for good in ["Cmd+M", "Tab", "Alt+Shift+Left", "Ctrl+Shift+Tab"] {
            XCTAssertTrue(AskKeyRules.validShape(good), good)
        }
        for bad in ["Hyper+K", "Cmd+", "Cmd+Cmd+K", String(repeating: "K", count: 200), "Cmd+a b", ""] {
            XCTAssertFalse(AskKeyRules.validShape(bad), bad)
        }
    }

    func testCleanKeepsKnownIdsAndDropsEmptyOnes() throws {
        let kept = try AskKeyRules.clean(["model": " Cmd+M ", "effort": "  "])
        XCTAssertEqual(kept, ["model": "Cmd+M"])
        XCTAssertThrowsError(try AskKeyRules.clean(["tabNext": "Ctrl+Tab"]))
        XCTAssertThrowsError(try AskKeyRules.clean(["model": "Hyper+K"]))
    }

    func testReservedChordsAreRefused() {
        for chord in ["Cmd+Q", "Cmd+H", "Cmd+W", "Cmd+,", "Cmd+C", "Cmd+V", "Cmd+X", "Cmd+A", "Cmd+Z", "Cmd+Tab"] {
            XCTAssertNotNil(AskKeyRules.validate("model", chord), chord)
        }
        for digit in 1...9 {
            XCTAssertNotNil(AskKeyRules.validate("model", "Cmd+\(digit)"))
        }
        XCTAssertNotNil(AskKeyRules.validate("tabPrev", "Cmd+Shift+Tab"))
    }

    func testClashesInTheSameScopeAreRefusedAndOtherScopesAreFree() {
        XCTAssertEqual(
            AskKeyRules.validate("model", "Shift+Tab"), "That combination already does \u{201C}Next effort\u{201D}.")
        XCTAssertNotNil(AskKeyRules.validate("effort", "Enter"))
        XCTAssertNotNil(AskKeyRules.validate("model", "Ctrl+Tab"))
        XCTAssertNil(AskKeyRules.validate("model", "Cmd+K"))
        XCTAssertNil(AskKeyRules.validate("effort", "Ctrl+E"))
        XCTAssertNil(AskKeyRules.validate("model", "Cmd+T"))
    }

    func testOnlyTheThreeKeysCanBeChanged() {
        XCTAssertEqual(AskKeyRules.validate("open", "Cmd+K"), "That key cannot be changed.")
        XCTAssertEqual(AskKeyRules.validate("model", ""), "Press a key combination.")
        XCTAssertEqual(AskKeyRules.validate("model", "cmd+k"), "That is not a valid key combination.")
    }

    func testKeysRoundTripThroughTheConfigFile() throws {
        var config = Config()
        config.keys = try AskKeyRules.clean(["model": "Cmd+M", "tabPrev": "Ctrl+Shift+Left"])
        let again = try Config(TomlParser.parse(config.text()))
        XCTAssertEqual(again.keys, ["model": "Cmd+M", "tabPrev": "Ctrl+Shift+Left"])
    }
}
