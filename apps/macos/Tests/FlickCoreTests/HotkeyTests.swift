import XCTest

@testable import FlickCore

final class HotkeyTests: XCTestCase {
    func testSharedVectors() throws {
        let rows = try Vectors.rows("hotkeys.txt")
        XCTAssertFalse(rows.isEmpty)
        for row in rows {
            switch row[0] {
            case "N":
                XCTAssertEqual(Hotkeys.normalize(row[1]), row[2] == "-" ? nil : row[2], "\(row)")
            case "C":
                let bindings = row[1].split(separator: ";").map { binding -> (label: String, accelerator: String) in
                    let pair = binding.split(separator: "=", maxSplits: 1, omittingEmptySubsequences: false)
                    let label = pair[0].trimmingCharacters(in: .whitespaces)
                    let accelerator = pair.count > 1 ? pair[1].trimmingCharacters(in: .whitespaces) : ""
                    return (label, accelerator)
                }
                let got = Hotkeys.conflicts(bindings).map { "\($0.first)>\($0.second)>\($0.accelerator)" }
                XCTAssertEqual(got.isEmpty ? "-" : got.joined(separator: " ; "), row[2], "\(row)")
            default:
                XCTFail("unknown hotkeys row kind \(row[0])")
            }
        }
    }

    func testAliasesAndCase() {
        XCTAssertEqual(Hotkeys.normalize("control+alt+t"), "Ctrl+Alt+T")
        XCTAssertEqual(Hotkeys.normalize("Cmd+Option+Space"), "Alt+Super+SPACE")
    }

    func testEmptyAndMalformedAreNil() {
        XCTAssertNil(Hotkeys.normalize(""))
        XCTAssertNil(Hotkeys.normalize("Ctrl+"))
        XCTAssertNil(Hotkeys.normalize("Hyper+K"))
    }

    func testEmptyBindingsNeverClash() {
        XCTAssertTrue(Hotkeys.conflicts([("Pick colour", ""), ("Other", "")]).isEmpty)
    }

    func testChordParsesTheDefaultHotkey() {
        let chord = Chord.parse("Alt+Space")
        XCTAssertEqual(chord?.keyCode, 49)
        XCTAssertEqual(chord?.modifiers, .alt)
    }

    func testChordCombinesModifiersAndKnowsFunctionKeys() {
        let chord = Chord.parse("cmd+shift+F1")
        XCTAssertEqual(chord?.keyCode, 122)
        XCTAssertEqual(chord?.modifiers, [.command, .shift])
        XCTAssertEqual(Chord.parse("Ctrl+A")?.keyCode, 0)
        XCTAssertEqual(Chord.parse("Return")?.modifiers, [])
    }

    func testChordRejectsUnknownKeysAndMalformedText() {
        XCTAssertNil(Chord.parse("Alt+Banana"))
        XCTAssertNil(Chord.parse("Hyper+K"))
        XCTAssertNil(Chord.parse(""))
    }
}
