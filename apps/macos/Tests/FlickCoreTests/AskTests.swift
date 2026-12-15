import XCTest

@testable import FlickCore

final class AskTests: XCTestCase {
    // Split so a scanner never sees one whole key.
    private let key = "sk-ant" + "-api03-" + "asktest" + "abcdefgh"

    private func enter() -> LauncherEvent {
        .key(KeyInput("Enter"))
    }

    private func asking(_ input: String = "why") -> LauncherState {
        var state = LauncherState(enabledSources: ["apps", "ask"])
        state.mode = .query
        state.input = input
        return state
    }

    private func modes() -> [ThinkingMode] {
        [
            ThinkingMode(
                providerId: "anthropic", providerLabel: "Anthropic", model: "a1", local: false,
                efforts: ["low", "high"]),
            ThinkingMode(providerId: "ollama", providerLabel: "Ollama", model: "o1", local: true, efforts: []),
        ]
    }

    private func config(enabled: [String]) -> Config {
        var config = Config()
        for id in enabled {
            config.providers.entries[id]?.enabled = true
            config.providers.entries[id]?.model = "m-\(id)"
        }
        return config
    }

    // MARK: service

    func testRefusesSecretTextAndAnEmptyHubBeforeAnyProvider() {
        let blocked = HubEvent.error(code: "secret_blocked", message: "the text looks like a secret")
        XCTAssertEqual(AskService.refusal("hello", attachment: key, noProvider: false), blocked)
        XCTAssertEqual(AskService.refusal(key, attachment: nil, noProvider: true), blocked)
        let none = HubEvent.error(code: "no_provider", message: "no provider is enabled")
        XCTAssertEqual(AskService.refusal("hello", attachment: nil, noProvider: true), none)
        XCTAssertNil(AskService.refusal("hello", attachment: "plain words", noProvider: false))
    }

    func testTheRequestIsTheQuestionThenTheAttachedText() {
        let joined = AskService.request("Explain this", attachment: "some text", effort: "high", maxTokens: 64)
        XCTAssertEqual(joined.messages, [ChatMessage(role: .user, content: "Explain this\n\nsome text")])
        XCTAssertEqual(joined.effort, "high")
        XCTAssertEqual(joined.maxTokens, 64)
        let alone = AskService.request("why", attachment: "", effort: nil, maxTokens: 64)
        XCTAssertEqual(alone.messages.first?.content, "why")
    }

    func testEffortIsSentOnlyWhenTheChosenModelListsIt() {
        XCTAssertEqual(AskService.effortToSend(modes(), thinkingMode: "anthropic/a1", effort: "high"), "high")
        XCTAssertNil(AskService.effortToSend(modes(), thinkingMode: "anthropic/a1", effort: "max"))
        XCTAssertNil(AskService.effortToSend(modes(), thinkingMode: "ollama/o1", effort: "high"))
        XCTAssertNil(AskService.effortToSend(modes(), thinkingMode: nil, effort: nil))
    }

    func testStreamsTheHubsEventsUnderItsToken() async {
        let provider = FakeProvider("a")
        let service = AskService(config: { Config() }, hub: { _ in ProviderHub([provider]) })
        let events = Locked<[HubEvent]>([])
        service.start(AskQuestion(token: 1, text: "why")) { event in events.withLock { $0.append(event) } }
        let finished = await eventually { events.withLock { $0.last } == .done(provider: "a") }
        XCTAssertTrue(finished)
        let expected: [HubEvent] = [.started(provider: "a", model: "model"), .delta("answer"), .done(provider: "a")]
        XCTAssertEqual(events.withLock { $0 }, expected)
        XCTAssertEqual(provider.seen.withLock { $0.first?.messages.first?.content }, "why")
    }

    func testACancelledAskEmitsNothingMore() async {
        var slow = FakeProvider("a")
        slow.delayMs = 2000
        let provider = slow
        let service = AskService(config: { Config() }, hub: { _ in ProviderHub([provider]) })
        let events = Locked<[HubEvent]>([])
        service.start(AskQuestion(token: 1, text: "why")) { event in events.withLock { $0.append(event) } }
        let started = await eventually { !events.withLock { $0 }.isEmpty }
        XCTAssertTrue(started)
        service.cancel(1)
        try? await Task.sleep(nanoseconds: 300_000_000)
        XCTAssertEqual(events.withLock { $0 }, [.started(provider: "a", model: "model")])
    }

    func testAskIsRefusedWhileTheModeIsOff() async {
        var off = Config()
        off.modes.query.enabled = false
        let provider = FakeProvider("a")
        let config = off
        let service = AskService(config: { config }, hub: { _ in ProviderHub([provider]) })
        let events = Locked<[HubEvent]>([])
        await service.run(AskQuestion(token: 1, text: "why")) { event in events.withLock { $0.append(event) } }
        XCTAssertEqual(events.withLock { $0 }, [.error(code: "mode_disabled", message: AskService.modeOff)])
        XCTAssertTrue(provider.seen.withLock { $0.isEmpty })
    }

    func testSecretTextNeverReachesAProvider() async {
        let provider = FakeProvider("a")
        let service = AskService(config: { Config() }, hub: { _ in ProviderHub([provider]) })
        let events = Locked<[HubEvent]>([])
        let question = AskQuestion(token: 1, text: AskService.defaultQuestion, attachment: "here: \(key)")
        await service.run(question) { event in events.withLock { $0.append(event) } }
        let blocked = HubEvent.error(code: "secret_blocked", message: "the text looks like a secret")
        XCTAssertEqual(events.withLock { $0.first }, blocked)
        XCTAssertTrue(provider.seen.withLock { $0.isEmpty })
    }

    // MARK: thinking modes

    func testThinkingModesFollowTheProviderOrderAndPresets() {
        var config = self.config(enabled: ["ollama", "anthropic"])
        config.providers.entries["anthropic"]?.models = ["m-anthropic", " second ", ""]
        var index = ModelIndex()
        index.replace(
            "anthropic", [ModelRecord(id: "second", caps: ModelCaps(efforts: ["low", "high"]))], fetched: "t")
        let found = Thinking.modes(config, index)
        XCTAssertEqual(found.map(\.id), ["ollama/m-ollama", "anthropic/m-anthropic", "anthropic/second"])
        XCTAssertEqual(found.first?.efforts, [])
        XCTAssertEqual(found.first?.local, true)
        XCTAssertEqual(found[1].efforts, [])
        XCTAssertEqual(found.last?.efforts, ["low", "high"])
        config.setPick(.ask, "gone/x")
        XCTAssertEqual(Thinking.selected(config, index, found), "anthropic/second")
        XCTAssertNil(Thinking.selected(Config(), ModelIndex(), []))
    }

    func testEffortCyclesThroughAutoAndTheModelsLevels() {
        XCTAssertEqual(Thinking.next(["low", "high"], "auto"), "low")
        XCTAssertEqual(Thinking.next(["low", "high"], "high"), "auto")
        XCTAssertEqual(Thinking.next(["low", "high"], "max"), "low")
        XCTAssertNil(Thinking.next([], "auto"))
    }

    // MARK: reducer

    func testEnterStreamsUnderANewTokenAndAStaleEventIsDropped() {
        let sent = reduce(asking(), enter())
        XCTAssertEqual(sent.effects, [.ask(token: 1, text: "why")])
        XCTAssertEqual(sent.state.query.status, .streaming)
        let stale = reduce(sent.state, .ask(token: 0, .delta("old")))
        XCTAssertEqual(stale.state.query.text, "")
        var state = reduce(sent.state, .ask(token: 1, .started(provider: "a", model: "m"))).state
        state = reduce(state, .ask(token: 1, .thinking)).state
        XCTAssertTrue(state.query.thinking)
        state = reduce(state, .ask(token: 1, .delta("hi "))).state
        state = reduce(state, .ask(token: 1, .delta("there"))).state
        XCTAssertFalse(state.query.thinking)
        state = reduce(state, .ask(token: 1, .done(provider: "a"))).state
        XCTAssertEqual(state.query.text, "hi there")
        XCTAssertEqual(state.query.status, .done)
        XCTAssertEqual(reduce(state, .ask(token: 1, .delta("late"))).state.query.text, "hi there")
    }

    func testEscCancelsTheAnswerStreamingIn() {
        let sent = reduce(asking(), enter()).state
        let cancelled = reduce(sent, .key(KeyInput("Esc")))
        XCTAssertEqual(cancelled.effects, [.cancelAsk(token: 1)])
        XCTAssertEqual(cancelled.state.query.status, .idle)
        XCTAssertEqual(cancelled.state.input, "why", "the first Esc only stops the answer")
        XCTAssertEqual(reduce(cancelled.state, .ask(token: 1, .delta("x"))).state.query.text, "")
    }

    func testHidingOrLeavingAskCancelsIt() {
        let sent = reduce(asking(), enter()).state
        XCTAssertEqual(reduce(sent, .hidden).effects, [.cancelAsk(token: 1)])
        XCTAssertEqual(reduce(sent, .tab(.find)).effects.first, .cancelAsk(token: 1))
    }

    func testNoProviderOpensSettingsAtProvidersAndShowsTheWindowsCopy() {
        let sent = reduce(asking(), enter()).state
        let failed = reduce(sent, .ask(token: 1, .error(code: "no_provider", message: "no provider is enabled")))
        XCTAssertEqual(failed.effects, [.openSettings(section: "providers")])
        let display = AskDisplay(failed.state)
        XCTAssertTrue(display.noProvider)
        XCTAssertNil(display.error)
        XCTAssertEqual(AskDisplay.emptyTitle, "Connect a model to ask questions")
        XCTAssertEqual(AskDisplay.emptyBody, "Local models are free. Commands, apps and files work without AI.")
        let other = reduce(sent, .ask(token: 1, .error(code: "provider_error", message: "server returned HTTP 400")))
        XCTAssertEqual(other.effects, [])
        XCTAssertEqual(AskDisplay(other.state).error, "server returned HTTP 400")
    }

    func testTheModelAndEffortKeysCycleAndAreRemembered() {
        var state = asking()
        state.thinkingModes = modes()
        state.thinkingSelected = "anthropic/a1"
        let effort = reduce(state, .key(KeyInput("Tab", shift: true)))
        XCTAssertEqual(effort.effects, [.setEffort("low")])
        let sent = reduce(effort.state, enter())
        XCTAssertEqual(sent.effects, [.ask(token: 1, text: "why", effort: "low", thinkingMode: "anthropic/a1")])
        let model = reduce(state, .key(KeyInput("T", command: true)))
        XCTAssertEqual(model.effects, [.setThinkingMode("ollama/o1")])
        XCTAssertEqual(reduce(model.state, .key(KeyInput("Tab", shift: true))).effects, [], "no levels")
    }

    func testCopyAnswerCopiesTheText() {
        var state = asking()
        XCTAssertEqual(reduce(state, .key(KeyInput("C", command: true, shift: true))).effects, [])
        state.query.text = "the answer"
        let copy = LauncherEvent.key(KeyInput("C", command: true, shift: true))
        XCTAssertEqual(reduce(state, copy).effects, [.copyText("the answer")])
    }

    func testTheAskRowNamesTheChosenModel() {
        var state = LauncherState(enabledSources: ["apps", "ask"])
        state = reduce(state, .text("why")).state
        let loaded = reduce(state, .thinkingModesLoaded(modes: modes(), selected: "anthropic/a1", effort: "auto"))
        XCTAssertEqual(loaded.state.items.last?.title, "Ask Anthropic \u{00B7} a1: \u{201C}why\u{201D}")
    }

    // MARK: Explain this

    func testCapturedTextOpensAskAndIsShownBeforeSending() {
        let capture = ExplainFeature.analyze("some text", sourceApp: "Notes")
        let opened = reduce(LauncherState(enabledSources: ["ask"]), .captured(capture))
        XCTAssertEqual(opened.state.mode, .query)
        XCTAssertEqual(opened.effects, [.loadThinkingModes])
        let display = AskDisplay(opened.state)
        XCTAssertEqual(display.attachmentHead, "From Notes \u{00B7} 9 characters")
        XCTAssertEqual(display.attachmentBody, "some text")
        let sent = reduce(opened.state, enter())
        XCTAssertEqual(sent.effects, [.ask(token: 1, text: "Explain this", attachment: "some text")])
    }

    func testNothingSelectedSaysSoAndAskOffIgnoresTheHotkey() {
        let opened = reduce(LauncherState(enabledSources: ["ask"]), .captured(nil))
        XCTAssertEqual(opened.state.notice, "No text selected")
        XCTAssertEqual(reduce(opened.state, enter()).effects, [])
        let off = LauncherState(enabledSources: ["apps"])
        XCTAssertEqual(reduce(off, .captured(nil)).state, off)
    }

    func testSecretTextIsBlockedHiddenAndNeverSent() {
        let capture = ExplainFeature.analyze("here: \(key)", sourceApp: "")
        XCTAssertTrue(capture.blocked)
        XCTAssertEqual(capture.preview, "")
        XCTAssertEqual(capture.reason, ExplainFeature.secretReason)
        var opened = reduce(LauncherState(enabledSources: ["ask"]), .captured(capture)).state
        XCTAssertEqual(AskDisplay(opened).attachmentBody, ExplainFeature.secretReason)
        opened.input = "what is this"
        XCTAssertEqual(reduce(opened, enter()).effects, [])
        let removed = reduce(opened, .key(KeyInput("X", command: true, shift: true)))
        XCTAssertNil(removed.state.attachment)
    }

    func testThePreviewIsCappedAndTheLengthCountsTheWholeSelection() {
        let prose = String(repeating: "The quick brown fox jumps over the lazy dog. ", count: 100)
        let capture = ExplainFeature.analyze(prose, sourceApp: "x")
        XCTAssertFalse(capture.blocked)
        XCTAssertEqual(capture.preview.unicodeScalars.count, ExplainFeature.previewChars)
        XCTAssertEqual(capture.length, prose.unicodeScalars.count)
        XCTAssertEqual(ExplainFeature.analyze(nil, sourceApp: "x").length, 0)
    }

    // MARK: display and Markdown

    func testTheDisclosureLineNamesProviderModelAndEffort() {
        var state = asking()
        state.thinkingModes = modes()
        state = reduce(state, enter()).state
        state = reduce(state, .ask(token: 1, .started(provider: "anthropic", model: "a1"))).state
        let display = AskDisplay(state)
        XCTAssertEqual(display.marker, "AI answer \u{00B7} anthropic \u{00B7} a1 \u{00B7} auto")
        XCTAssertEqual(display.question, "why")
        XCTAssertEqual(display.models, ["Anthropic/a1", "Ollama/o1"])
        XCTAssertEqual(display.selectedModel, 0)
        XCTAssertNil(AskDisplay(asking()).marker, "no answer, no disclosure")
    }

    func testMarkdownKeepsTheInlineSubsetAndOnlyWebLinks() {
        let runs = AnswerMarkdown.runs("a **b** *c* `d` [e](https://example.com) [f](javascript:alert(1))\nnext")
        XCTAssertEqual(runs.map(\.text).joined(), "a b c d e f\nnext")
        XCTAssertTrue(runs.contains { $0.text == "b" && $0.strong })
        XCTAssertTrue(runs.contains { $0.text == "c" && $0.emphasis })
        XCTAssertTrue(runs.contains { $0.text == "d" && $0.code })
        XCTAssertEqual(runs.first { $0.text == "e" }?.link, URL(string: "https://example.com"))
        XCTAssertNil(runs.first { $0.text == "f" }?.link)
        XCTAssertTrue(runs.allSatisfy { $0.link == nil || $0.text == "e" })
    }

    func testTooLongAnswersArePlainText() {
        let long = String(repeating: "*", count: AnswerMarkdown.maxInput + 1)
        XCTAssertEqual(AnswerMarkdown.runs(long), [AnswerRun(text: long)])
    }

    func testExplainQuerySpeed() {
        let feature = ExplainFeature()
        let typed = Input(raw: "hello", text: "hello", mode: .command, seq: 1)
        var times: [Double] = []
        for _ in 0..<40 {
            times.append(milliseconds { _ = feature.query(typed) })
        }
        let debug = _isDebugAssertConfiguration()
        let budget = debug ? 10.0 : 0.5
        let p95 = percentile95(times)
        print("bench: explain query() p95 \(p95) ms (budget \(budget) ms, \(debug ? "debug" : "release"))")
        XCTAssertLessThan(p95, budget)
    }
}

final class RouteTests: XCTestCase {
    private func config(_ ids: [String]) -> Config {
        var config = Config()
        for id in ids {
            var entry = ProviderEntry()
            entry.enabled = true
            entry.baseUrl = "https://\(id).example.com/v1"
            config.providers.entries[id] = entry
            config.providers.order.append(id)
        }
        return config
    }

    private func index() -> ModelIndex {
        var index = ModelIndex()
        index.replace("a", [ModelRecord(id: "dear", caps: ModelCaps(priceIn: 9, priceOut: 9))], fetched: "t")
        index.replace("b", [ModelRecord(id: "cheap", caps: ModelCaps(priceIn: 1, priceOut: 1))], fetched: "t")
        return index
    }

    func testTheFourRoutes() {
        var settings = config(["a", "b"])
        XCTAssertEqual(ModelRoute.forRole(settings, index(), .ask), .auto(provider: "b", model: "cheap"))
        XCTAssertEqual(ModelRoute.forRole(settings, ModelIndex(), .ask), .unrouted)
        settings.setPick(.ask, "a/dear")
        XCTAssertEqual(ModelRoute.forRole(settings, index(), .ask), .pinned(provider: "a", model: "dear"))
        settings.setPick(.ask, "a/gone")
        XCTAssertEqual(ModelRoute.forRole(settings, index(), .ask), .auto(provider: "b", model: "cheap"))
    }

    func testTheBarsDefaultModeIsNotAChoice() {
        let settings = config(["a", "b"])
        let cheapest = ModelRoute.forRole(settings, index(), .ask, bar: "b/cheap")
        XCTAssertEqual(cheapest, .auto(provider: "b", model: "cheap"))
        XCTAssertEqual(
            ModelRoute.forRole(settings, index(), .ask, bar: "a/dear"), .pinned(provider: "a", model: "dear"))
    }

    func testAPinnedProviderFailureIsAProviderErrorWithoutFallback() async {
        var down = FakeProvider("a")
        down.deltas = []
        down.failure = .status(500)
        let spare = FakeProvider("b")
        let hub = ProviderHub([down, spare])
        let events = Locked<[HubEvent]>([])
        await hub.askPinned(ChatRequest(messages: [ChatMessage(role: .user, content: "q")]), down) { event in
            events.withLock { $0.append(event) }
        }
        XCTAssertEqual(events.withLock { $0.last }, .error(code: "provider_error", message: "server returned HTTP 500"))
        XCTAssertTrue(spare.seen.withLock { $0.isEmpty })
    }

    func testAPinnedFailureAfterTextIsStillAProviderError() async {
        var broken = FakeProvider("a")
        broken.deltas = [.text("half")]
        broken.failure = .network("request failed")
        let events = Locked<[HubEvent]>([])
        await ProviderHub([broken]).askPinned(
            ChatRequest(messages: [ChatMessage(role: .user, content: "q")]), broken
        ) { event in events.withLock { $0.append(event) } }
        XCTAssertEqual(
            events.withLock { $0.last }, .error(code: "provider_error", message: "network error: request failed"))
    }

    func testAPinnedAskSendsImagesAsGiven() async {
        let provider = FakeProvider("a", wire: .openAi, model: "text-only-model")
        let image = ChatMessage(role: .user, content: "q", images: [PngImage(base64: "AAAA")])
        await ProviderHub([provider]).askPinned(ChatRequest(messages: [image]), provider) { _ in }
        XCTAssertEqual(provider.seen.withLock { $0.first?.messages.first?.images.count }, 1)
    }
}
