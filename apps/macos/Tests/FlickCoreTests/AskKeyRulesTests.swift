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
        Shortcuts.setBindings(["model": "Cmd+K"])
        XCTAssertEqual(Shortcuts.id(for: .query, press("K", command: true)), "model")
        XCTAssertNil(Shortcuts.id(for: .query, press("T", command: true)))
        XCTAssertEqual(Shortcuts.table.first { $0.id == "model" }?.keys, "Cmd+K")
        XCTAssertEqual(Shortcuts.inScope("query").first { $0.id == "model" }?.keys, "Cmd+K")
    }

    func testTheOtherTwoKeysMoveToo() {
        Shortcuts.setBindings(["effort": "Ctrl+E", "tabPrev": "Alt+Left"])
        XCTAssertEqual(Shortcuts.id(for: .query, press("E", control: true)), "effort")
        XCTAssertNil(Shortcuts.id(for: .query, press("Tab", shift: true)))
        XCTAssertEqual(Shortcuts.id(for: nil, KeyInput("Left", option: true)), "tabPrev")
        XCTAssertNil(Shortcuts.id(for: nil, press("Tab", control: true, shift: true)))
    }

    func testEmptyBindingsRestoreTheDefaults() {
        Shortcuts.setBindings(["model": "Cmd+K"])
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
        for good in ["Cmd+K", "Tab", "Alt+Shift+Left", "Ctrl+Shift+Tab"] {
            XCTAssertTrue(AskKeyRules.validShape(good), good)
        }
        for bad in ["Hyper+K", "Cmd+", "Cmd+Cmd+K", String(repeating: "K", count: 200), "Cmd+a b", ""] {
            XCTAssertFalse(AskKeyRules.validShape(bad), bad)
        }
    }

    func testCleanKeepsKnownIdsAndDropsEmptyOnes() throws {
        let kept = try AskKeyRules.clean(["model": " Cmd+K ", "effort": "  "])
        XCTAssertEqual(kept, ["model": "Cmd+K"])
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
        config.keys = try AskKeyRules.clean(["model": "Cmd+K", "tabPrev": "Ctrl+Shift+Left"])
        let again = try Config(TomlParser.parse(config.text()))
        XCTAssertEqual(again.keys, ["model": "Cmd+K", "tabPrev": "Ctrl+Shift+Left"])
    }

    // MARK: recording and saving

    func testARecordedKeyPressIsSpelledInTheTablesWords() {
        // kVK_ANSI_T is 17, kVK_Tab 48, kVK_LeftArrow 123, kVK_F5 96, kVK_ForwardDelete 117.
        let spell = { (code: UInt16, text: String?, cmd: Bool, ctrl: Bool, opt: Bool, shift: Bool) in
            AskKeyRules.recorded(
                keyCode: code, characters: text, command: cmd, control: ctrl, option: opt, shift: shift)
        }
        XCTAssertEqual(spell(17, "t", true, false, false, false), "Cmd+T")
        XCTAssertEqual(spell(17, "t", true, true, true, true), "Cmd+Ctrl+Alt+Shift+T")
        XCTAssertEqual(spell(48, nil, false, false, false, true), "Shift+Tab")
        XCTAssertEqual(spell(123, nil, false, false, true, false), "Alt+Left")
        XCTAssertEqual(spell(96, nil, false, false, false, false), "F5")
        XCTAssertEqual(spell(117, nil, false, false, false, false), "Delete")
        XCTAssertNil(spell(200, nil, true, false, false, false))
        for chord in ["Cmd+T", "Cmd+Ctrl+Alt+Shift+T", "Shift+Tab", "Alt+Left", "F5", "Delete"] {
            XCTAssertEqual(AskKeyRules.normalize(chord), chord, chord)
        }
    }

    func testKeycapsShowOptionForAlt() {
        XCTAssertEqual(AskKeyRules.caps("Cmd+T"), ["Cmd", "T"])
        XCTAssertEqual(AskKeyRules.caps("Ctrl+Alt+Left"), ["Ctrl", "Option", "Left"])
        XCTAssertEqual(AskKeyRules.caps("F5"), ["F5"])
    }

    func testAChordWithNoModifierIsAllowedButATypingKeyIsNot() {
        XCTAssertNil(AskKeyRules.validate("effort", "F5"))
        XCTAssertNil(AskKeyRules.validate("effort", "Tab"))
        XCTAssertEqual(AskKeyRules.validate("model", "K"), AskKeyRules.typing)
        XCTAssertEqual(AskKeyRules.validate("model", "Shift+K"), AskKeyRules.typing)
        XCTAssertNil(AskKeyRules.validate("model", "Alt+K"))
    }

    func testSetSavesTheChordAndEmptyResets() throws {
        var config = Config()
        try AskKeyRules.set("model", "Cmd+K", in: &config)
        XCTAssertEqual(config.keys, ["model": "Cmd+K"])
        try AskKeyRules.set("effort", "Ctrl+E", in: &config)
        XCTAssertEqual(config.keys.count, 2)
        try AskKeyRules.set("model", "", in: &config)
        XCTAssertEqual(config.keys, ["effort": "Ctrl+E"])
    }

    func testSetRefusesWithTheReasonAndChangesNothing() throws {
        var config = Config()
        try AskKeyRules.set("model", "Cmd+K", in: &config)
        let refused = { (id: String, chord: String) -> String? in
            var copy = config
            do {
                try AskKeyRules.set(id, chord, in: &copy)
                return nil
            } catch {
                return (error as? SettingsError)?.message
            }
        }
        XCTAssertEqual(refused("effort", "Cmd+Q"), "macOS or the text box already use that combination.")
        XCTAssertEqual(refused("effort", "Cmd+K"), "That combination already does \u{201C}Next model\u{201D}.")
        XCTAssertEqual(refused("open", "Cmd+K"), "That key cannot be changed.")
        XCTAssertEqual(refused("open", ""), "That key cannot be changed.")
        XCTAssertEqual(refused("effort", "Cmd+"), "That is not a valid key combination.")
        XCTAssertEqual(config.keys, ["model": "Cmd+K"])
    }
}
