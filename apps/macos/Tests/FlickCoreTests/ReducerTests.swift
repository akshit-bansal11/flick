import XCTest

@testable import FlickCore

final class ReducerTests: XCTestCase {
    private func item(_ id: String, kind: ItemKind = .app, actions: [ActionKind] = [.primary]) -> Item {
        Item(id: id, kind: kind, title: id, score: 1, source: "apps", actions: actions)
    }

    private func located(_ id: String) -> Item {
        item(id, actions: [.primary, .location])
    }

    private func withItems(_ state: LauncherState, _ count: Int = 3) -> LauncherState {
        var next = state
        next.items = (0..<count).map { item("i\($0)") }
        return next
    }

    private func inMode(_ mode: Mode?, _ edit: (inout LauncherState) -> Void = { _ in }) -> LauncherState {
        var state = LauncherState()
        state.mode = mode
        edit(&state)
        return state
    }

    private func key(_ name: String, command: Bool = false, control: Bool = false, shift: Bool = false)
        -> LauncherEvent
    {
        .key(KeyInput(name, command: command, control: control, shift: shift))
    }

    // MARK: show and hide

    func testShownResetsToTheAllTabAndLoadsHome() {
        let result = reduce(inMode(.find) { $0.input = "x" }, .shown)
        XCTAssertEqual(result.effects, [.loadHome])
        XCTAssertNil(result.state.mode)
        XCTAssertEqual(result.state.input, "")
        XCTAssertTrue(result.state.visible)
    }

    func testHiddenKeepsHomePinsAndTheSequence() {
        var state = inMode(.find) {
            $0.input = "x"
            $0.seq = 7
            $0.visible = true
            $0.requestToken = 3
        }
        state.home = [item("h")]
        state.homeReady = true
        state.pins = ["app:h"]
        let result = reduce(state, .hidden)
        XCTAssertEqual(result.state.home.map(\.id), ["h"])
        XCTAssertEqual(result.state.items.map(\.id), ["h"])
        XCTAssertEqual(result.state.pins, ["app:h"])
        XCTAssertEqual(result.state.seq, 7)
        XCTAssertEqual(result.state.requestToken, 3)
        XCTAssertFalse(result.state.visible)
        XCTAssertEqual(result.state.input, "")
        XCTAssertTrue(result.effects.isEmpty)
    }

    func testShownKeepsTheReportedSources() {
        let state = LauncherState(enabledSources: ["apps"], webTitle: "Google")
        let result = reduce(state, .shown)
        XCTAssertEqual(result.state.enabledSources, ["apps"])
        XCTAssertEqual(result.state.webTitle, "Google")
    }

    // MARK: text and search

    func testTextChangeSearchesWithAGrowingSeqAndTheModeSources() {
        let first = reduce(inMode(.commands), .text("ab"))
        let second = reduce(first.state, .text("abc"))
        let sources = Mode.commands.search.sources
        XCTAssertEqual(first.effects, [.search(seq: 1, mode: .command, text: "ab", sources: sources, limit: nil)])
        XCTAssertEqual(second.effects, [.search(seq: 2, mode: .command, text: "abc", sources: sources, limit: nil)])
        XCTAssertTrue(second.state.pending)
    }

    func testPlainTextSearchesAppsAndFeaturesAndShowsFallbackRowsAtOnce() {
        let result = reduce(LauncherState(), .text("saf"))
        XCTAssertEqual(
            result.effects, [.search(seq: 1, mode: .command, text: "saf", sources: ["apps", "features"], limit: nil)])
        XCTAssertEqual(result.state.items.map(\.id), ["ui:find", "ui:ask"])
    }

    func testPlainTextKeepsPreviousResultsUnderTheFallbackRows() {
        let typed = reduce(LauncherState(), .text("sa")).state
        let landed = reduce(typed, .results(seq: 1, items: [item("app:a")])).state
        XCTAssertEqual(landed.items.map(\.id), ["app:a", "ui:find", "ui:ask"])
        let next = reduce(landed, .text("saf")).state
        XCTAssertEqual(next.items.map(\.id), ["app:a", "ui:find", "ui:ask"])
    }

    func testTheWebRowNamesTheFirstShortcut() {
        let state = LauncherState(enabledSources: ["apps", "ask", "web"], webTitle: "Google")
        let rows = reduce(state, .text("cat")).state.items
        XCTAssertEqual(rows.map(\.id), ["ui:find", "ui:web", "ui:ask"])
        XCTAssertEqual(rows[1].title, "Search Google for \u{201C}cat\u{201D}")
    }

    func testAskRowIsAbsentWhenAskIsOff() {
        let state = LauncherState(enabledSources: ["apps"])
        XCTAssertEqual(reduce(state, .text("cat")).state.items.map(\.id), ["ui:find"])
    }

    func testBlankTextOnTheAllTabListsHomeInsteadOfSearching() {
        var state = LauncherState()
        state.home = [item("h")]
        let result = reduce(state, .text(""))
        XCTAssertEqual(result.state.items.map(\.id), ["h"])
        XCTAssertTrue(result.effects.isEmpty)
    }

    func testClearingTheFieldLoadsHomeOnce() {
        let typed = reduce(LauncherState(), .text("a")).state
        let cleared = reduce(typed, .text(""))
        XCTAssertEqual(cleared.effects, [.loadHome])
        XCTAssertEqual(reduce(cleared.state, .text("")).effects, [])
    }

    func testStaleResultsAreDropped() {
        let state = reduce(inMode(.find), .text("a")).state
        XCTAssertEqual(reduce(state, .results(seq: 5, items: [item("x")])).state.items, [])
        let landed = reduce(state, .results(seq: 1, items: [item("x")])).state
        XCTAssertEqual(landed.items.map(\.id), ["x"])
        XCTAssertFalse(landed.pending)
    }

    func testResultsResetSelectionAndArming() {
        var state = reduce(inMode(.find), .text("a")).state
        state.selected = 2
        state.armed = true
        let landed = reduce(state, .results(seq: 1, items: [item("x"), item("y")])).state
        XCTAssertEqual(landed.selected, 0)
        XCTAssertFalse(landed.armed)
    }

    func testSearchFailureEndsPendingForTheCurrentSeqOnly() {
        let state = reduce(inMode(.find), .text("a")).state
        XCTAssertTrue(reduce(state, .searchFailed(seq: 9)).state.pending)
        XCTAssertFalse(reduce(state, .searchFailed(seq: 1)).state.pending)
    }

    /// A calc row whose Enter copies `value`.
    private func answer(_ value: String) -> Item {
        var row = item("calc:\(value)", kind: .result, actions: [.primary, .copyResult])
        row.payload = .object(["value": .string(value)])
        return row
    }

    /// "12*3" answered with 36, then "12*34" typed and its search still pending.
    private func typedPastAnAnswer() -> LauncherState {
        let first = reduce(inMode(.calc), .text("12*3")).state
        let shown = reduce(first, .results(seq: first.seq, items: [answer("36")])).state
        return reduce(shown, .text("12*34")).state
    }

    func testEnterWhileSearchingWaitsForTheCurrentResults() {
        let state = typedPastAnAnswer()
        XCTAssertTrue(state.pending)
        let pressed = reduce(state, key("Enter"))
        XCTAssertEqual(pressed.effects, [])
        XCTAssertTrue(pressed.state.enterQueued)
        // Late results of the earlier text do not run it.
        let stale = reduce(pressed.state, .results(seq: state.seq - 1, items: []))
        XCTAssertEqual(stale.effects, [])
        let done = reduce(stale.state, .results(seq: state.seq, items: [answer("408")]))
        XCTAssertEqual(done.effects, [.copyText("408")])
        XCTAssertFalse(done.state.enterQueued)
    }

    func testAQueuedEnterIsDroppedByNewTextOrAFailedSearch() {
        let pressed = reduce(typedPastAnAnswer(), key("Enter")).state
        let edited = reduce(pressed, .text("12*345")).state
        XCTAssertFalse(edited.enterQueued)
        XCTAssertEqual(reduce(edited, .results(seq: edited.seq, items: [answer("4140")])).effects, [])
        let failed = reduce(pressed, .searchFailed(seq: pressed.seq))
        XCTAssertFalse(failed.state.enterQueued)
        XCTAssertEqual(failed.effects, [])
    }

    func testEmojiAsksForSixteenRowsAtMost() {
        let result = reduce(inMode(.emoji), .text("smi"))
        XCTAssertEqual(result.effects, [.search(seq: 1, mode: .emoji, text: "smi", sources: ["emoji"], limit: 16)])
    }

    // MARK: prefixes

    func testAPrefixIntoAnEmptyFieldEntersTheMode() {
        let result = reduce(LauncherState(), .text(">lock"))
        XCTAssertEqual(result.state.mode, .commands)
        XCTAssertEqual(result.state.input, "lock")
        guard case .search(_, .command, "lock", _, _)? = result.effects.first else {
            return XCTFail("\(result.effects)")
        }
    }

    func testAskStaysATextModeAndNeverSearches() {
        let result = reduce(LauncherState(), .text("?"))
        XCTAssertEqual(result.state.mode, .query)
        XCTAssertEqual(result.effects, [.loadThinkingModes])
        let typed = reduce(result.state, .text("why"))
        XCTAssertEqual(typed.state.input, "why")
        XCTAssertEqual(typed.effects, [])
    }

    func testEqualsAfterQuestionMarkEntersTranslate() {
        let ask = reduce(LauncherState(), .text("?")).state
        let translate = reduce(ask, .text("="))
        XCTAssertEqual(translate.state.mode, .translate)
        XCTAssertEqual(translate.state.input, "")
    }

    func testQuestionThenEqualsTypedIntoTheAllTabAlsoEntersTranslate() {
        let off = LauncherState(enabledSources: ["apps", "translate"])
        let first = reduce(off, .text("?"))
        XCTAssertNil(first.state.mode, "Ask is off, so ? stays text")
        XCTAssertEqual(first.state.input, "?")
        let second = reduce(first.state, .text("?="))
        XCTAssertEqual(second.state.mode, .translate)
        XCTAssertEqual(second.state.input, "")
    }

    func testWithoutAProviderQuestionMarkAndItsTabsStayOut() {
        let sources = Mode.liveSources(Config(), running: ["apps", "math", "translate"])
        let state = LauncherState(enabledSources: sources)
        for text in ["?", "?=", "?why"] {
            let result = reduce(state, .text(text))
            XCTAssertNil(result.state.mode, text)
            XCTAssertEqual(result.state.input, text)
        }
        XCTAssertNil(reduce(state, .tab(.query)).state.mode)
        XCTAssertNil(reduce(state, .tab(.translate)).state.mode)
        var cycled = state
        for _ in 0..<Mode.available(sources).count + 1 {
            cycled = reduce(cycled, key("Tab", control: true)).state
            XCTAssertNotEqual(cycled.mode, .query)
            XCTAssertNotEqual(cycled.mode, .translate)
        }
    }

    func testWithAProviderAskAndTranslateComeBack() {
        var config = Config()
        config.providers.entries["ollama"]?.enabled = true
        let sources = Mode.liveSources(config, running: ["apps", "translate"])
        XCTAssertEqual(reduce(LauncherState(enabledSources: sources), .text("?")).state.mode, .query)
        XCTAssertEqual(reduce(LauncherState(enabledSources: sources), .text("?=")).state.mode, .translate)
    }

    func testAPrefixOfAModeThatIsOffStaysText() {
        let state = LauncherState(enabledSources: ["apps"])
        let result = reduce(state, .text(">lock"))
        XCTAssertNil(result.state.mode)
        XCTAssertEqual(result.state.input, ">lock")
    }

    func testPastedPrefixAndTextEnterTheMode() {
        let result = reduce(LauncherState(), .text("@slack"))
        XCTAssertEqual(result.state.mode, .windows)
        XCTAssertEqual(result.state.input, "slack")
    }

    func testTypingAPrefixCharacterLaterIsJustText() {
        let typed = reduce(LauncherState(), .text("a")).state
        let result = reduce(typed, .text("a>"))
        XCTAssertNil(result.state.mode)
        XCTAssertEqual(result.state.input, "a>")
    }

    // MARK: tabs

    func testGoToATabCarriesTheTypedText() {
        let typed = reduce(LauncherState(), .text("lock")).state
        let result = reduce(typed, key("2", command: true))
        XCTAssertEqual(result.state.mode, .commands)
        XCTAssertEqual(result.state.input, "lock")
        XCTAssertEqual(result.effects.count, 1)
    }

    func testGoToTheCurrentOrADisabledTabDoesNothing() {
        let state = inMode(.find)
        XCTAssertEqual(reduce(state, .tab(.find)).effects, [])
        let narrow = LauncherState(enabledSources: ["apps"])
        XCTAssertNil(reduce(narrow, .tab(.windows)).state.mode)
    }

    func testControlTabCyclesAllThenEveryModeAndWraps() {
        var state = LauncherState()
        var seen: [Mode?] = [state.mode]
        for _ in 0..<Mode.allCases.count + 1 {
            state = reduce(state, key("Tab", control: true)).state
            seen.append(state.mode)
        }
        XCTAssertEqual(seen, [nil] + Mode.allCases.map { Optional($0) } + [nil])
        XCTAssertEqual(reduce(LauncherState(), key("Tab", control: true, shift: true)).state.mode, .emoji)
    }

    func testBackspaceOnEmptyInputLeavesTheMode() {
        let result = reduce(inMode(.windows), key("Backspace"))
        XCTAssertNil(result.state.mode)
        XCTAssertEqual(reduce(inMode(.windows) { $0.input = "x" }, key("Backspace")).state.mode, .windows)
    }

    // MARK: selection

    func testArrowsMoveAndWrapAndArm() {
        let state = withItems(LauncherState())
        let down = reduce(state, key("Down")).state
        XCTAssertEqual(down.selected, 1)
        XCTAssertTrue(down.armed)
        XCTAssertEqual(reduce(state, key("Up")).state.selected, 2)
        XCTAssertEqual(reduce(LauncherState(), key("Down")).state.selected, 0)
        XCTAssertFalse(reduce(LauncherState(), key("Down")).state.armed)
    }

    func testAKeyOutsideTheTableEndsArming() {
        var state = withItems(LauncherState())
        state.armed = true
        XCTAssertFalse(reduce(state, key("Left")).state.armed)
    }

    // MARK: enter

    func testEnterLaunchesTheSelectedRow() {
        var state = withItems(LauncherState())
        state.selected = 1
        XCTAssertEqual(reduce(state, key("Enter")).effects, [.launch(itemId: "i1")])
    }

    func testEnterOnAnEmptyListDoesNothing() {
        XCTAssertEqual(reduce(LauncherState(), key("Enter")).effects, [])
    }

    func testEnterOnAResultWithACopyActionCopiesItsValue() {
        var row = item("r", kind: .result, actions: [.primary, .copyResult])
        row.payload = .object(["value": .string("42")])
        var state = LauncherState()
        state.items = [row]
        XCTAssertEqual(reduce(state, key("Enter")).effects, [.copyText("42")])
    }

    func testPasteKindsLaunchOnEnterAndCopyOnTheCopyChord() {
        var row = item("s", kind: .symbol, actions: [.primary, .copyResult])
        row.payload = .object(["value": .string("x")])
        var state = inMode(.emoji)
        state.items = [row]
        XCTAssertEqual(reduce(state, key("Enter")).effects, [.launch(itemId: "s")])
        XCTAssertEqual(reduce(state, key("C", command: true, shift: true)).effects, [.copyText("x")])
    }

    func testCommandEnterRevealsOnlyRowsWithALocation() {
        var state = LauncherState()
        state.items = [located("a")]
        XCTAssertEqual(reduce(state, key("Enter", command: true)).effects, [.reveal(itemId: "a")])
        state.items = [item("b")]
        XCTAssertEqual(reduce(state, key("Enter", command: true)).effects, [])
    }

    func testClickActivatesTheRowAndCommandClickReveals() {
        var state = LauncherState()
        state.items = [located("a"), located("b")]
        let click = reduce(state, .activate(index: 1, command: false))
        XCTAssertEqual(click.effects, [.launch(itemId: "b")])
        XCTAssertEqual(click.state.selected, 1)
        XCTAssertEqual(reduce(state, .activate(index: 0, command: true)).effects, [.reveal(itemId: "a")])
        XCTAssertEqual(reduce(state, .activate(index: 9, command: false)).effects, [])
    }

    func testCopyPathOnlyForFileRows() {
        var state = inMode(.find)
        state.items = [item("file:/a")]
        XCTAssertEqual(reduce(state, key("C", command: true, shift: true)).effects, [.copyPath(itemId: "file:/a")])
        state.items = [item("app:/a")]
        XCTAssertEqual(reduce(state, key("C", command: true, shift: true)).effects, [])
    }

    // MARK: fallback rows

    func testTheFindRowEntersOpenWithTheTypedText() {
        var state = reduce(LauncherState(), .text("notes")).state
        state = reduce(state, .results(seq: state.seq, items: [])).state
        state.selected = state.items.firstIndex { $0.id == "ui:find" } ?? 0
        let result = reduce(state, key("Enter"))
        XCTAssertEqual(result.state.mode, .find)
        XCTAssertEqual(result.state.input, "notes")
        XCTAssertEqual(result.effects.count, 1)
    }

    func testTheWebRowSearchesTheWeb() {
        var state = reduce(LauncherState(webTitle: "Google"), .text(" cats ")).state
        state = reduce(state, .results(seq: state.seq, items: [])).state
        state.selected = state.items.firstIndex { $0.id == "ui:web" } ?? 0
        XCTAssertEqual(reduce(state, key("Enter")).effects, [.webSearch(text: "cats")])
    }

    func testTheAskRowAsksAtOnce() {
        var state = reduce(LauncherState(), .text("why")).state
        state = reduce(state, .results(seq: state.seq, items: [])).state
        state.selected = state.items.firstIndex { $0.id == "ui:ask" } ?? 0
        let result = reduce(state, key("Enter"))
        XCTAssertEqual(result.state.mode, .query)
        XCTAssertEqual(result.effects.last, .ask(token: 1, text: "why"))
    }

    func testFallbackRowsIgnoreTheRevealChord() {
        var state = reduce(LauncherState(), .text("why")).state
        state.selected = 0
        XCTAssertEqual(reduce(state, key("Enter", command: true)).effects, [])
    }

    // MARK: ask and translate

    func testEnterInAskSendsTheTrimmedTextWithANewToken() {
        let state = inMode(.query) { $0.input = "  hi  " }
        let first = reduce(state, key("Enter"))
        XCTAssertEqual(first.effects, [.ask(token: 1, text: "hi")])
        XCTAssertEqual(reduce(first.state, key("Enter")).effects, [.cancelAsk(token: 1), .ask(token: 2, text: "hi")])
        XCTAssertEqual(reduce(inMode(.query), key("Enter")).effects, [])
    }

    func testEnterInTranslateSendsATranslateRequest() {
        let state = inMode(.translate) { $0.input = "bonjour" }
        XCTAssertEqual(reduce(state, key("Enter")).effects, [.translate(token: 1, text: "bonjour")])
    }

    // MARK: confirm and outcomes

    func testNeedsConfirmThenEnterAgainConfirmsOnce() {
        var state = LauncherState()
        state.items = [item("cmd:restart", kind: .command)]
        let asked = reduce(state, .outcome(commandId: "cmd:restart", .needsConfirm(token: "t", expiresMs: 3000)))
        XCTAssertEqual(asked.state.pendingConfirm, LauncherState.PendingConfirm(commandId: "cmd:restart", token: "t"))
        let confirmed = reduce(asked.state, key("Enter"))
        XCTAssertEqual(confirmed.effects, [.confirm(commandId: "cmd:restart", token: "t", kill: false)])
        XCTAssertNil(confirmed.state.pendingConfirm)
        XCTAssertEqual(reduce(confirmed.state, key("Enter")).effects, [.launch(itemId: "cmd:restart")])
    }

    func testConfirmForAProcessRowKills() {
        var state = LauncherState()
        state.items = [item("proc:1", kind: .process)]
        state.pendingConfirm = LauncherState.PendingConfirm(commandId: "proc:1", token: "t")
        XCTAssertEqual(reduce(state, key("Enter")).effects, [.confirm(commandId: "proc:1", token: "t", kill: true)])
    }

    func testAConfirmForAnotherRowIsNotUsed() {
        var state = LauncherState()
        state.items = [item("a")]
        state.pendingConfirm = LauncherState.PendingConfirm(commandId: "b", token: "t")
        XCTAssertEqual(reduce(state, key("Enter")).effects, [.launch(itemId: "a")])
    }

    func testOutcomesClearTheConfirmAndTheNotice() {
        var state = LauncherState()
        state.notice = "old"
        state.pendingConfirm = LauncherState.PendingConfirm(commandId: "a", token: "t")
        for outcome in [Outcome.done, .copied, .paste(text: "x", caretBack: 1)] {
            let result = reduce(state, .outcome(commandId: "a", outcome))
            XCTAssertNil(result.state.pendingConfirm)
            XCTAssertNil(result.state.notice)
            XCTAssertEqual(result.effects, [])
        }
        XCTAssertEqual(reduce(state, .outcome(commandId: "a", .hideLauncher)).effects, [.hide])
    }

    func testShowItemsReplacesTheList() {
        var state = withItems(LauncherState())
        state.selected = 2
        state.armed = true
        let result = reduce(state, .outcome(commandId: "a", .showItems([item("n")])))
        XCTAssertEqual(result.state.items.map(\.id), ["n"])
        XCTAssertEqual(result.state.selected, 0)
        XCTAssertFalse(result.state.armed)
    }

    func testActionFailedShowsANoticeAndDropsTheConfirm() {
        var state = LauncherState()
        state.pendingConfirm = LauncherState.PendingConfirm(commandId: "a", token: "t")
        let result = reduce(state, .actionFailed(message: "boom"))
        XCTAssertEqual(result.state.notice, "boom")
        XCTAssertNil(result.state.pendingConfirm)
    }

    func testTypingClearsTheNotice() {
        var state = LauncherState()
        state.notice = "boom"
        XCTAssertNil(reduce(state, .text("a")).state.notice)
    }

    // MARK: delete keys

    func testDeleteEndsAProcessOnlyAfterAnArrow() {
        var state = inMode(.commands)
        state.items = [item("p1", kind: .process), item("p2", kind: .process)]
        XCTAssertEqual(reduce(state, key("Delete")).effects, [])
        let armed = reduce(state, key("Down")).state
        XCTAssertEqual(reduce(armed, key("Delete")).effects, [.kill(itemId: "p2")])
    }

    func testDeleteOnANonProcessDoesNothing() {
        var state = inMode(.commands)
        state.items = [item("a"), item("b")]
        let armed = reduce(state, key("Down")).state
        XCTAssertEqual(reduce(armed, key("Delete")).effects, [])
    }

    func testDeleteRemovesAClipOnlyAfterAnArrow() {
        var state = inMode(.clipboard)
        state.items = [item("c1", kind: .clip), item("c2", kind: .clip)]
        XCTAssertEqual(reduce(state, key("Delete")).effects, [])
        let armed = reduce(state, key("Down")).state
        XCTAssertEqual(reduce(armed, key("Delete")).effects, [.act(itemId: "c2", action: "delete")])
    }

    func testCommandWClosesAWindowRowOnly() {
        var state = inMode(.windows)
        state.items = [item("w1", kind: .window), item("a")]
        XCTAssertEqual(reduce(state, key("W", command: true)).effects, [.act(itemId: "w1", action: "close")])
        state.selected = 1
        XCTAssertEqual(reduce(state, key("W", command: true)).effects, [])
    }

    // MARK: escape, sheet, settings

    func testEscapeClearsTheInputThenHides() {
        let typed = reduce(LauncherState(), .text("abc")).state
        let cleared = reduce(typed, key("Esc"))
        XCTAssertEqual(cleared.state.input, "")
        XCTAssertEqual(cleared.effects, [.loadHome])
        XCTAssertEqual(reduce(cleared.state, key("Esc")).effects, [.hide])
    }

    func testEscapeInAModeClearsTextButKeepsTheMode() {
        let state = inMode(.commands) { $0.input = "lo" }
        let result = reduce(state, key("Esc"))
        XCTAssertEqual(result.state.mode, .commands)
        XCTAssertEqual(result.state.input, "")
    }

    func testTheSheetCoversTheBodyAndOnlyItsKeysAct() {
        var state = withItems(LauncherState())
        state = reduce(state, key("F1")).state
        XCTAssertTrue(state.sheet)
        XCTAssertEqual(reduce(state, key("Down")).state.selected, 0)
        XCTAssertEqual(reduce(state, key("Enter")).effects, [])
        XCTAssertFalse(reduce(state, key("Esc")).state.sheet)
        XCTAssertFalse(reduce(state, key("/", command: true)).state.sheet)
        XCTAssertFalse(reduce(state, key("F1")).state.sheet)
        XCTAssertEqual(reduce(state, key("Esc")).effects, [], "Esc closes the sheet and does not hide")
    }

    func testCommandCommaOpensSettings() {
        XCTAssertEqual(reduce(LauncherState(), key(",", command: true)).effects, [.openSettings(section: "general")])
    }

    // MARK: pins and home

    func testCommandPPinsAppsAndFilesOnly() {
        var state = LauncherState()
        state.items = [item("app:a"), item("cmd:x", kind: .command)]
        XCTAssertEqual(reduce(state, key("P", command: true)).effects, [.togglePin(itemId: "app:a")])
        state.selected = 1
        XCTAssertEqual(reduce(state, key("P", command: true)).effects, [])
    }

    func testHomeLoadedFillsTheBlankTabAndFollowsTheSelectedRow() {
        var state = LauncherState()
        state.items = [item("a"), item("b"), item("c")]
        state.selected = 1
        let result = reduce(state, .homeLoaded(items: [item("c"), item("b"), item("a")], pins: ["app:b"]))
        XCTAssertEqual(result.state.items.map(\.id), ["c", "b", "a"])
        XCTAssertEqual(result.state.selected, 1)
        XCTAssertEqual(result.state.pins, ["app:b"])
        XCTAssertTrue(result.state.homeReady)
        let moved = reduce(state, .homeLoaded(items: [item("b"), item("a")], pins: []))
        XCTAssertEqual(moved.state.selected, 0, "the selected row moved, so the selection follows it")
        let gone = reduce(state, .homeLoaded(items: [item("x")], pins: []))
        XCTAssertEqual(gone.state.selected, 0, "clamped")
    }

    func testHomeLoadedInAModeOnlyStoresHome() {
        var state = inMode(.find)
        state.items = [item("r")]
        let result = reduce(state, .homeLoaded(items: [item("h")], pins: []))
        XCTAssertEqual(result.state.items.map(\.id), ["r"])
        XCTAssertEqual(result.state.home.map(\.id), ["h"])
    }

    func testEnabledSourcesNarrowTheTabs() {
        let result = reduce(LauncherState(), .enabledSources(sources: ["apps", "math"], webTitle: nil))
        XCTAssertEqual(Mode.available(result.state.enabledSources), [.find, .calc])
    }

    // MARK: copy

    func testCopyDoneShowsAndClearsTheCopiedFlag() {
        let ok = reduce(LauncherState(), .copyDone(ok: true))
        XCTAssertTrue(ok.state.copied)
        XCTAssertFalse(ok.state.copyFailed)
        XCTAssertEqual(ok.effects, [.clearCopied(afterMs: copiedMs)])
        let failed = reduce(LauncherState(), .copyDone(ok: false))
        XCTAssertTrue(failed.state.copyFailed)
        XCTAssertFalse(failed.state.copied)
        let cleared = reduce(failed.state, .copiedDone)
        XCTAssertFalse(cleared.state.copyFailed)
        XCTAssertFalse(cleared.state.copied)
    }
}
