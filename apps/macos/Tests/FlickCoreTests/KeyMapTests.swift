import XCTest

@testable import FlickCore

final class KeyMapTests: XCTestCase {
    private func key(_ code: UInt16, _ chars: String?, command: Bool = false, shift: Bool = false) -> KeyInput? {
        KeyMap.input(keyCode: code, characters: chars, command: command, control: false, option: false, shift: shift)
    }

    func testNamedKeysAndCharacters() {
        XCTAssertEqual(key(36, "\r")?.key, "Enter")
        XCTAssertEqual(key(76, "\r")?.key, "Enter")
        XCTAssertEqual(key(53, nil)?.key, "Esc")
        XCTAssertEqual(key(122, nil)?.key, "F1")
        XCTAssertEqual(key(8, "c", command: true, shift: true)?.chord, "Cmd+Shift+C")
        XCTAssertEqual(key(43, ",", command: true)?.chord, "Cmd+,")
        XCTAssertNil(key(200, nil))
        XCTAssertNil(key(200, "ab"))
    }

    func testTypingAppendsAndBackspaceRemoves() throws {
        var state = LauncherState()
        state.input = "ab"
        XCTAssertEqual(KeyMap.edit(state, key: KeyInput("C"), typed: "c"), "abc")
        XCTAssertEqual(KeyMap.edit(state, key: KeyInput("Backspace"), typed: "\u{7F}"), "a")
        state.input = ""
        XCTAssertNil(KeyMap.edit(state, key: KeyInput("Backspace"), typed: "\u{7F}"))
    }

    func testShortcutsAndChordsDoNotType() {
        var state = LauncherState()
        state.input = "ab"
        XCTAssertNil(KeyMap.edit(state, key: KeyInput("Enter"), typed: "\r"))
        XCTAssertNil(KeyMap.edit(state, key: KeyInput("Down"), typed: "\u{F701}"))
        XCTAssertNil(KeyMap.edit(state, key: KeyInput("P", command: true), typed: "p"))
        XCTAssertNil(KeyMap.edit(state, key: KeyInput("Tab"), typed: "\t"))
    }
}
