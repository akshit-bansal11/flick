import XCTest

@testable import FlickCore

final class ReducerModesTests: XCTestCase {
    func testEveryModeSearchesWithItsWireAndSources() {
        XCTAssertEqual(Mode.find.search.wire, .find)
        XCTAssertEqual(Mode.commands.search.wire, .command)
        XCTAssertEqual(Mode.translate.search.wire, .query)
        XCTAssertEqual(Mode.windows.search.sources, ["windows"])
        XCTAssertEqual(Mode.emoji.search.limit, 16)
        for mode in Mode.allCases where mode.isConversational {
            XCTAssertTrue(mode.search.sources.isEmpty, "\(mode) never searches")
        }
        for mode in Mode.allCases where !mode.isConversational {
            XCTAssertFalse(mode.search.sources.isEmpty, "\(mode)")
        }
    }

    func testOnlyAskAndTranslateAreConversational() {
        XCTAssertEqual(Mode.allCases.filter(\.isConversational), [.query, .translate])
    }

    func testAvailableFollowsTheLiveSources() {
        XCTAssertEqual(Mode.available(nil), Mode.allCases)
        XCTAssertEqual(Mode.available([]), [])
        XCTAssertEqual(Mode.available(["apps", "ask"]), [.find, .query])
        XCTAssertEqual(Mode.available(["web"]), [.commands])
        XCTAssertEqual(Mode.available(["math"]), [.calc])
        XCTAssertEqual(Mode.available(["links"]), [], "links alone does not offer Commands")
    }

    func testPlainSearchAsksApps() {
        XCTAssertEqual(PlainSearch.wire, .command)
        XCTAssertEqual(PlainSearch.sources, ["apps", "features"])
    }

    // MARK: shortcut table

    func testNoTwoShortcutsShareAChordInOneScope() {
        for scope in ["launcher", "none"] + Mode.allCases.map(\.rawValue) {
            let chords = Shortcuts.inScope(scope).map(\.keys)
            XCTAssertEqual(Set(chords).count, chords.count, "duplicate chord in \(scope): \(chords)")
        }
    }

    func testNoModeShortcutShadowsALauncherWideOne() {
        let wide = Set(Shortcuts.inScope("launcher").map(\.keys))
        for mode in Mode.allCases {
            for shortcut in Shortcuts.inScope(mode.rawValue) {
                XCTAssertFalse(wide.contains(shortcut.keys), "\(shortcut.id) in \(mode)")
            }
        }
    }

    func testChordsUseCommandNotControlForActions() {
        XCTAssertEqual(KeyInput("C", command: true, shift: true).chord, "Cmd+Shift+C")
        XCTAssertEqual(KeyInput("Tab", control: true, shift: true).chord, "Ctrl+Shift+Tab")
        XCTAssertEqual(Shortcuts.id(for: .find, KeyInput("Enter", command: true)), "location")
        XCTAssertEqual(Shortcuts.id(for: .windows, KeyInput("W", command: true)), "closeWindow")
        XCTAssertNil(Shortcuts.id(for: .find, KeyInput("Enter", control: true)), "Control+Enter is not Command+Enter")
        let admin = KeyInput("Enter", command: true, shift: true)
        XCTAssertNil(Shortcuts.id(for: nil, admin), "no Run as admin on the Mac")
    }

    func testGoToModeChordsAreNumberedInTabOrder() {
        for (offset, mode) in Mode.allCases.enumerated() {
            XCTAssertEqual(Shortcuts.id(for: nil, KeyInput("\(offset + 1)", command: true)), "go:\(mode.rawValue)")
        }
    }

    func testEnterMeansTheModesOwnAction() {
        let enter = KeyInput("Enter")
        XCTAssertEqual(Shortcuts.id(for: nil, enter), "open")
        XCTAssertEqual(Shortcuts.id(for: .query, enter), "ask")
        XCTAssertEqual(Shortcuts.id(for: .translate, enter), "translate")
        XCTAssertEqual(Shortcuts.id(for: .windows, enter), "focus")
        XCTAssertEqual(Shortcuts.id(for: .emoji, enter), "paste")
    }

    func testArrowsAndEscapeWorkInEveryMode() {
        for mode in [nil] + Mode.allCases.map({ Optional($0) }) {
            XCTAssertEqual(Shortcuts.id(for: mode, KeyInput("Down")), "down")
            XCTAssertEqual(Shortcuts.id(for: mode, KeyInput("Esc")), "back")
        }
    }
}
