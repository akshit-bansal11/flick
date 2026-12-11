import XCTest

@testable import FlickCore

final class TranslateTests: XCTestCase {
    private func translating(_ input: String) -> LauncherState {
        var state = LauncherState(enabledSources: ["apps", "translate"])
        state.mode = .translate
        state.input = input
        return state
    }

    private func enter() -> LauncherEvent {
        .key(KeyInput("Enter"))
    }

    private func result() -> SnipTranslated {
        var out = SnipTranslated()
        out.target = "English"
        out.conversational = "Hello, world"
        out.strict = "Hello world"
        out.provider = "a"
        return out
    }

    // MARK: reducer

    func testTypingSendsNothing() {
        let typed = reduce(translating(""), .text("bonjour"))
        XCTAssertEqual(typed.effects, [])
        XCTAssertEqual(typed.state.input, "bonjour")
        XCTAssertEqual(typed.state.translate.status, .idle)
    }

    func testEnterSendsOnceAndAgainWhileBusySendsNothing() {
        let sent = reduce(translating(" bonjour "), enter())
        XCTAssertEqual(sent.effects, [.translate(token: 1, text: "bonjour")])
        XCTAssertEqual(sent.state.translate.status, .busy)
        XCTAssertEqual(reduce(sent.state, enter()).effects, [])
        XCTAssertEqual(reduce(translating("  "), enter()).effects, [])
    }

    func testStaleTokensAreDropped() {
        let first = reduce(translating("bonjour"), enter()).state
        var edited = first
        edited.input = "salut"
        let second = reduce(edited, enter())
        XCTAssertEqual(second.effects, [.translate(token: 2, text: "salut")])
        let stale = reduce(second.state, .translated(token: 1, result()))
        XCTAssertEqual(stale.state.translate.status, .busy)
        XCTAssertNil(stale.state.translate.result)
        let failed = reduce(second.state, .translateFailed(token: 1, code: "provider", message: "x"))
        XCTAssertEqual(failed.state.translate.status, .busy)
        let live = reduce(second.state, .translated(token: 2, result()))
        XCTAssertEqual(live.state.translate.status, .done)
        XCTAssertEqual(live.state.translate.result, result())
    }

    func testSecondEnterCopiesNaturalAndCommandShiftCCopiesLiteral() {
        let sent = reduce(translating("bonjour"), enter()).state
        let done = reduce(sent, .translated(token: 1, result())).state
        let natural = reduce(done, enter())
        XCTAssertEqual(natural.effects, [.copyText("Hello, world")])
        XCTAssertEqual(natural.state.translate.copiedPart, .natural)
        let literal = reduce(done, .key(KeyInput("C", command: true, shift: true)))
        XCTAssertEqual(literal.effects, [.copyText("Hello world")])
        XCTAssertEqual(literal.state.translate.copiedPart, .literal)
    }

    func testChangedTextAfterAResultSendsAgain() {
        let sent = reduce(translating("bonjour"), enter()).state
        var done = reduce(sent, .translated(token: 1, result())).state
        done.input = "bonsoir"
        XCTAssertEqual(reduce(done, enter()).effects, [.translate(token: 2, text: "bonsoir")])
    }

    func testNoProviderOpensProvidersSettings() {
        let sent = reduce(translating("bonjour"), enter()).state
        let failed = reduce(sent, .translateFailed(token: 1, code: "no_provider", message: "needs a provider"))
        XCTAssertEqual(failed.effects, [.openSettings(section: "providers")])
        XCTAssertEqual(failed.state.translate.status, .error)
        XCTAssertEqual(failed.state.translate.error, "needs a provider")
    }

    func testEscapeLeavingAndHidingCancelTheRequestInFlight() {
        let sent = reduce(translating("bonjour"), enter()).state
        let escaped = reduce(sent, .key(KeyInput("Esc")))
        XCTAssertEqual(escaped.effects, [.cancelTranslate])
        XCTAssertEqual(escaped.state.translate.status, .idle)
        XCTAssertEqual(escaped.state.translate.token, 1)
        XCTAssertTrue(reduce(sent, .hidden).effects.contains(.cancelTranslate))
        XCTAssertTrue(reduce(sent, .tab(nil)).effects.contains(.cancelTranslate))
    }

    // MARK: service

    func testTextChecksRunBeforeAnyProvider() {
        XCTAssertEqual(TranslateText.checked("   "), .failure(TranslateText.empty))
        XCTAssertEqual(
            TranslateText.checked(String(repeating: "a", count: TranslateText.maxChars + 1)),
            .failure(TranslateText.tooLong))
        let accents = String(repeating: "\u{E9}", count: TranslateText.maxChars)
        XCTAssertEqual(TranslateText.checked(accents), .success(accents))
        XCTAssertEqual(TranslateText.checked("  hola mundo \n"), .success("hola mundo"))
    }

    func testSecretTextIsBlockedBeforeTheHub() async {
        let provider = FakeProvider("a")
        let key = "sk-" + String(repeating: "aB3xK9mQ", count: 5)
        let result = await TranslateText.run(
            "translate \(key)", running: true, target: "English", hub: ProviderHub([provider]))
        XCTAssertEqual(result, .failure(TranslateText.secretBlocked))
        XCTAssertFalse(TranslateText.secretBlocked.message.contains(key))
        XCTAssertEqual(provider.seen.withLock { $0.count }, 0)
    }

    func testOffGateAndMissingProvider() async {
        let provider = FakeProvider("a")
        let off = await TranslateText.run("hola", running: false, target: "English", hub: ProviderHub([provider]))
        XCTAssertEqual(off, .failure(TranslateText.modeDisabled))
        XCTAssertEqual(provider.seen.withLock { $0.count }, 0)
        let none = await TranslateText.run("hola", running: true, target: "English", hub: ProviderHub([]))
        XCTAssertEqual(none, .failure(.noProvider))
    }

    func testSendsSnipsPromptAndParsesTheReply() async {
        var provider = FakeProvider("a")
        provider.deltas = [
            .text(#"{"strict": "Hello world", "conversational": "Hello, world", "source_language": "Spanish"}"#),
            .done(ProviderUsage()),
        ]
        let hub = ProviderHub([provider])
        let result = await TranslateText.run("hola mundo", running: true, target: "English", hub: hub)
        guard case .success(let translated) = result else { return XCTFail("\(result)") }
        XCTAssertEqual(translated.conversational, "Hello, world")
        XCTAssertEqual(translated.strict, "Hello world")
        XCTAssertEqual(translated.sourceLanguage, "Spanish")
        XCTAssertEqual(translated.source, "hola mundo")
        XCTAssertEqual(translated.target, "English")
        XCTAssertEqual(translated.provider, "a")
        let request = provider.seen.withLock { $0.first }
        XCTAssertEqual(request?.system, SnipTranslate.instructions("English"))
        XCTAssertEqual(request?.messages.first?.content, SnipTranslate.block("hola mundo"))
    }

    func testOfflineWordingIsAboutTypedText() async {
        // Both providers fail on the network: the hub reports the last fallback reason.
        var first = FakeProvider("a")
        first.deltas = []
        first.failure = .network("dns")
        var second = FakeProvider("b")
        second.deltas = []
        second.failure = .network("dns")
        let hub = ProviderHub([first, second])
        let result = await TranslateText.run("hola", running: true, target: "English", hub: hub)
        XCTAssertEqual(result, .failure(TranslateText.offline))
    }
}
