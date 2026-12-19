import XCTest

@testable import FlickCore

final class PrefixTests: XCTestCase {
    override func tearDown() {
        Mode.setPrefixes([:])
        super.tearDown()
    }

    private func typed(_ text: String, from state: LauncherState = LauncherState()) -> LauncherResult {
        reduce(state, .text(text))
    }

    private func loaded(_ shown: [Mode]) -> LauncherState {
        reduce(LauncherState(), .hintsLoaded(shown)).state
    }

    // MARK: rules

    func testChangesAreKeptAndBlanksAndDefaultsDropped() throws {
        let got = try PrefixRules.validate(["windows": "!", "emoji": "::", "calc": " ", "find": "/"])
        XCTAssertEqual(got, ["windows": "!", "emoji": "::"])
    }

    func testTwoModesNeverShareASymbol() throws {
        for clash in [["windows": "/"], ["find": "@"], ["windows": "!", "emoji": "!"]] {
            XCTAssertThrowsError(try PrefixRules.validate(clash), "\(clash)")
        }
        // A symbol its mode gave up can be taken, so two modes can swap.
        XCTAssertEqual(try PrefixRules.validate(["windows": "/", "find": "@"]).count, 2)
    }

    func testLettersSpacesAndLongTextAreRefused() throws {
        for bad in ["a", "1", "/x", "///", "\u{E9}", "! !", "\u{1F600}", "\u{AD}"] {
            XCTAssertThrowsError(try PrefixRules.validate(["find": bad]), bad)
        }
        for good in ["\u{A7}", "\u{A3}", "\u{20AC}", "\\", "!!"] {
            XCTAssertEqual(try PrefixRules.validate(["find": good]).count, 1, good)
        }
        XCTAssertThrowsError(try PrefixRules.validate(["nope": "!"]))
    }

    func testABadHandEditPutsEveryPrefixBackToItsDefault() throws {
        XCTAssertEqual(PrefixRules.sanitize(["windows": "/", "emoji": "!"]), [:])
        XCTAssertEqual(PrefixRules.sanitize(["windows": "!"]).count, 1)
        let document = try TomlParser.parse("[prefixes]\nwindows = \"/\"\nemoji = \"!\"\n")
        XCTAssertEqual(try Config(document).prefixes, [:])
    }

    func testOnlyChangesAreWrittenAndRead() throws {
        var config = Config()
        XCTAssertFalse(config.text().contains("[prefixes]"))
        try PrefixRules.set(.windows, "!", in: &config)
        XCTAssertEqual(try Config(TomlParser.parse(config.text())).prefixes, ["windows": "!"])
        try PrefixRules.set(.windows, "", in: &config)
        XCTAssertEqual(config.prefixes, [:])
    }

    func testTheHintFileKeepsKnownModesOnce() {
        XCTAssertEqual(PrefixHints.parse("find, windows,find,nope,"), [.find, .windows])
    }

    // MARK: the bar

    func testAChangedPrefixEntersItsModeAndTheOldOneIsText() {
        Mode.setPrefixes(["windows": "!"])
        XCTAssertEqual(Mode.windows.defaultPrefix, "@")
        let entered = typed("!ab").state
        XCTAssertEqual(entered.mode, .windows)
        XCTAssertEqual(entered.input, "ab")
        XCTAssertNil(typed("@").state.mode)
    }

    func testATwoSymbolPrefixWorksNextToAOneSymbolOneThatStartsTheSame() {
        Mode.setPrefixes(["emoji": "!!", "windows": "!"])
        let one = typed("!").state
        XCTAssertEqual(one.mode, .windows)
        XCTAssertEqual(typed("!", from: one).state.mode, .emoji)
        let two = typed("!!").state
        XCTAssertEqual(two.mode, .emoji)
        XCTAssertEqual(two.input, "")
    }

    func testTheHintShowsOnceAndStaysWhileTheModeIsOpen() {
        let first = typed("@", from: loaded([.find]))
        XCTAssertEqual(first.state.firstHint, .windows)
        XCTAssertTrue(first.effects.contains(.saveHinted([.find, .windows])))
        XCTAssertEqual(first.state.firstHint?.hintLine, "@ searches open windows. Press backspace to go back.")
        let typing = typed("no", from: first.state).state
        XCTAssertEqual(typing.firstHint, .windows)

        let left = reduce(typing, .tab(nil)).state
        XCTAssertNil(left.firstHint)
        XCTAssertNil(typed("@", from: left).state.firstHint)

        let hidden = reduce(reduce(first.state, .hidden).state, .shown).state
        XCTAssertNil(hidden.firstHint)
        XCTAssertNil(typed("@", from: hidden).state.firstHint)
    }

    func testNoHintForASeenPrefixATabClickOrBeforeTheListIsLoaded() {
        XCTAssertNil(typed("/", from: loaded([.find])).state.firstHint)
        XCTAssertNil(reduce(loaded([.find]), .tab(.calc)).state.firstHint)
        XCTAssertNil(typed("@").state.firstHint)
    }

    func testThePlaceholderUsesTheCurrentPrefixes() {
        Mode.setPrefixes(["find": "!"])
        XCTAssertEqual(
            Mode.plainPlaceholder(among: Mode.available(["apps", "math"])), "Search, or type ! files \u{00B7} = math")
        XCTAssertEqual(Mode.find.defaultPrefix, "/")
    }
}

final class PrefixRowTests: XCTestCase {
    private func typed(_ text: String, from state: LauncherState = LauncherState()) -> LauncherResult {
        reduce(state, .text(text))
    }

    private func pendingWindows() -> LauncherState {
        var state = typed("@").state
        let window = Item(id: "win:1", kind: .window, title: "old", source: "windows", actions: [.primary])
        state.items = [window]
        return reduce(state, .text("fire")).state
    }

    func testRowShortcutsDoNothingWhilePendingThenActOnTheNewRow() {
        let pending = pendingWindows()
        XCTAssertTrue(pending.pending)
        XCTAssertTrue(reduce(pending, .key(KeyInput("W", command: true))).effects.isEmpty)
        XCTAssertTrue(reduce(pending, .key(KeyInput("Enter", command: true))).effects.isEmpty)
        let fresh = Item(id: "win:2", kind: .window, title: "Firefox", source: "windows", actions: [.primary])
        let landed = reduce(pending, .results(seq: pending.seq, items: [fresh])).state
        XCTAssertEqual(
            reduce(landed, .key(KeyInput("W", command: true))).effects, [.act(itemId: "win:2", action: "close")])
    }

    func testAPrefixFollowedByACombiningAccentStillEntersItsMode() {
        let state = typed("/e\u{301}").state
        XCTAssertEqual(state.mode, .find)
        XCTAssertEqual(state.input, "e\u{301}")
    }
}
