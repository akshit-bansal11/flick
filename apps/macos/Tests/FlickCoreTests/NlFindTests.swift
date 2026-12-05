import XCTest

@testable import FlickCore

private final class FakeEngine: DecisionEngine, @unchecked Sendable {
    let id: String
    private let answer: ChoiceAnswer?
    private let asked = Locked<[ChoiceQuestion]>([])

    init(_ id: String, answer: ChoiceAnswer?) {
        self.id = id
        self.answer = answer
    }

    var questions: [ChoiceQuestion] { asked.withLock { $0 } }

    func choose(_ question: ChoiceQuestion) async throws -> ChoiceAnswer {
        asked.withLock { $0.append(question) }
        guard let answer else { throw FeatureError.other("engine down") }
        return answer
    }
}

final class NlFindTests: XCTestCase {
    private func index(_ names: [String], minutes: UInt32) -> FileIndex {
        var builder = FileStoreBuilder()
        _ = builder.push(name: "/r", parent: noParent, isDir: true, minutes: 0, root: 0)
        for name in names {
            _ = builder.push(name: name, parent: 0, isDir: false, minutes: minutes, root: 0)
        }
        let found = FileIndex()
        found.replace(builder.finish(roots: [FileRoot(id: 0, path: "/r", label: "Downloads")]))
        return found
    }

    private func started(
        _ files: [String], store: Store? = nil, engines: [DecisionEngine] = [], minutes: UInt32 = 100
    ) async throws -> (NlFindFeature, FakeOpener) {
        let opener = FakeOpener()
        let feature = NlFindFeature(
            index: index(files, minutes: minutes), opener: opener, home: "/Users/me", today: { CivilDate(2024, 5, 15) },
            engines: { _ in engines }, realFile: { $0 })
        let ctx = FeatureCtx(config: ConfigBox(), store: store, events: NullEvents(), tasks: TaskScope())
        try feature.start(ctx)
        return (feature, opener)
    }

    private func row(_ feature: NlFindFeature, _ text: String) throws -> Item {
        try XCTUnwrap(feature.query(Input(raw: text, text: text, mode: .find, seq: 1)).first)
    }

    func testOnlyAPlainLanguagePhraseInOpenModeGetsARow() async throws {
        let (feature, _) = try await started([])
        let phrase = try row(feature, "the invoice i downloaded last week")
        XCTAssertEqual(phrase.id, "nlfind:run")
        XCTAssertEqual(phrase.title, "Find: the invoice i downloaded last week")
        XCTAssertEqual(phrase.source, "nlfind")
        XCTAssertEqual(phrase.payload.string("text"), "the invoice i downloaded last week")
        XCTAssertTrue(feature.query(Input(raw: "budget", text: "budget", mode: .find, seq: 1)).isEmpty)
        XCTAssertTrue(feature.query(Input(raw: "the x", text: "the x", mode: .command, seq: 1)).isEmpty)
        feature.stop()
        XCTAssertTrue(feature.query(Input(raw: "the x", text: "the x", mode: .find, seq: 1)).isEmpty)
        do {
            _ = try await feature.execute(phrase, Action(kind: .primary))
            XCTFail("a stopped finder runs nothing")
        } catch {
            XCTAssertEqual(String(describing: error), "natural-language finder is off")
        }
    }

    func testAClearWinnerOfASafeTypeOpens() async throws {
        let (feature, opener) = try await started(["invoice-2024.pdf", "holiday.png"])
        let outcome = try await feature.execute(
            row(feature, "the invoice-2024 pdf from downloads"), Action(kind: .primary))
        XCTAssertEqual(outcome, .hideLauncher)
        XCTAssertEqual(opener.calls, ["open /r/invoice-2024.pdf"])
    }

    func testAnUnclearWinnerIsListedNeverOpened() async throws {
        let (feature, opener) = try await started(["invoice-a.pdf", "invoice-b.pdf"])
        let outcome = try await feature.execute(row(feature, "the invoice pdf"), Action(kind: .primary))
        guard case .showItems(let items) = outcome else { return XCTFail("expected a list, got \(outcome)") }
        XCTAssertEqual(Set(items.map(\.title)), ["invoice-a.pdf", "invoice-b.pdf"])
        XCTAssertTrue(opener.calls.isEmpty)
    }

    func testAProgramNeverOpensFromAPhrase() async throws {
        let (feature, opener) = try await started(["setup-tool.sh"])
        let outcome = try await feature.execute(row(feature, "the setup-tool.sh"), Action(kind: .primary))
        guard case .showItems(let items) = outcome else { return XCTFail("expected a list, got \(outcome)") }
        XCTAssertEqual(items.map(\.title), ["setup-tool.sh"])
        XCTAssertTrue(opener.calls.isEmpty)
    }

    func testNoMatchListsNothingAndOpensNothing() async throws {
        let (feature, opener) = try await started(["holiday.png"])
        let outcome = try await feature.execute(row(feature, "the invoice pdf"), Action(kind: .primary))
        XCTAssertEqual(outcome, .showItems([]))
        XCTAssertTrue(opener.calls.isEmpty)
    }

    // MARK: engines

    func testAnEngineAnswerAboveTheThresholdOpensThatCandidateAndSeesOnlyNamesAndFolders() async throws {
        let engine = FakeEngine("laya", answer: ChoiceAnswer(index: 1, probability: 0.9, engine: "laya"))
        let (feature, opener) = try await started(["invoice-a.pdf", "invoice-b.pdf"], engines: [engine])
        let outcome = try await feature.execute(row(feature, "the invoice pdf"), Action(kind: .primary))
        XCTAssertEqual(outcome, .hideLauncher)
        let question = try XCTUnwrap(engine.questions.first)
        XCTAssertEqual(question.phrase, "the invoice pdf")
        XCTAssertEqual(Set(question.candidates.map(\.name)), ["invoice-a.pdf", "invoice-b.pdf"])
        XCTAssertEqual(Set(question.candidates.map(\.parent)), ["/r"])
        let picked = question.candidates[1]
        XCTAssertEqual(opener.calls, ["open /r/\(picked.name)"])
    }

    func testAnAnswerBelowTheThresholdEndsTheChainAndListsTheCandidates() async throws {
        let unsure = FakeEngine("laya", answer: ChoiceAnswer(index: 0, probability: 0.3, engine: "laya"))
        let sure = FakeEngine("kev", answer: ChoiceAnswer(index: 0, probability: 0.99, engine: "kev"))
        let (feature, opener) = try await started(["invoice-a.pdf", "invoice-b.pdf"], engines: [unsure, sure])
        let outcome = try await feature.execute(row(feature, "the invoice pdf"), Action(kind: .primary))
        guard case .showItems = outcome else { return XCTFail("expected a list, got \(outcome)") }
        XCTAssertEqual(sure.questions.count, 0, "an answer, accepted or not, ends the chain")
        XCTAssertTrue(opener.calls.isEmpty)
    }

    func testAnEngineThatFailsIsSkipped() async throws {
        let down = FakeEngine("laya", answer: nil)
        let sure = FakeEngine("kev", answer: ChoiceAnswer(index: 0, probability: 0.99, engine: "kev"))
        let (feature, opener) = try await started(["invoice-a.pdf", "invoice-b.pdf"], engines: [down, sure])
        let outcome = try await feature.execute(row(feature, "the invoice pdf"), Action(kind: .primary))
        XCTAssertEqual(outcome, .hideLauncher)
        XCTAssertEqual(down.questions.count, 1)
        XCTAssertEqual(opener.calls.count, 1)
    }

    func testAnEngineCannotOpenAProgram() async throws {
        let engine = FakeEngine("laya", answer: ChoiceAnswer(index: 0, probability: 0.99, engine: "laya"))
        let (feature, opener) = try await started(["setup-a.sh", "setup-b.sh"], engines: [engine])
        let outcome = try await feature.execute(row(feature, "the setup sh"), Action(kind: .primary))
        guard case .showItems = outcome else { return XCTFail("expected a list, got \(outcome)") }
        XCTAssertTrue(opener.calls.isEmpty)
    }

    func testNoEngineIsAskedForASingleHit() async throws {
        let engine = FakeEngine("laya", answer: ChoiceAnswer(index: 0, probability: 0.99, engine: "laya"))
        let (feature, _) = try await started(["setup-tool.sh"], engines: [engine])
        _ = try await feature.execute(row(feature, "the setup-tool.sh"), Action(kind: .primary))
        XCTAssertTrue(engine.questions.isEmpty)
    }

    // MARK: cache

    func testAChoiceIsCachedAndALaterPhraseOpensItWithoutSearching() async throws {
        let file = FileManager.default.temporaryDirectory.appendingPathComponent("flick-nl-\(UUID()).pdf")
        try Data("x".utf8).write(to: file)
        defer { try? FileManager.default.removeItem(at: file) }
        let store = try Store.openInMemory()
        let (first, firstOpener) = try await started([], store: store)
        store.nlCachePut(
            NlCacheEntry(
                cacheKey: "the report", phrase: "The  Report", chosenPath: file.path, engine: "parser", p: nil))
        _ = try await first.execute(row(first, "The  report"), Action(kind: .primary))
        XCTAssertEqual(firstOpener.calls, ["open \(file.path)"], "the key ignores case and spacing")

        let (dated, datedOpener) = try await started([], store: store)
        store.nlCachePut(
            NlCacheEntry(
                cacheKey: "the report from last week", phrase: "x", chosenPath: file.path, engine: "parser", p: nil))
        let outcome = try await dated.execute(row(dated, "the report from last week"), Action(kind: .primary))
        XCTAssertEqual(outcome, .showItems([]), "a relative date is never answered from the cache")
        XCTAssertTrue(datedOpener.calls.isEmpty)
    }

    func testAParserChoiceIsWrittenToTheCache() async throws {
        let store = try Store.openInMemory()
        let (feature, _) = try await started(["invoice-2024.pdf"], store: store)
        _ = try await feature.execute(row(feature, "the invoice-2024 pdf"), Action(kind: .primary))
        let cached = try XCTUnwrap(try store.nlCacheGet("the invoice-2024 pdf"))
        XCTAssertEqual(cached.chosenPath, "/r/invoice-2024.pdf")
        XCTAssertEqual(cached.engine, "parser")
        XCTAssertNil(cached.p)
    }

    func testAPhraseWithADateIsNeverCached() async throws {
        let store = try Store.openInMemory()
        let june2023 = UInt32(CivilDate(2023, 6, 1).days * 1440)
        let (feature, opener) = try await started(["invoice-2024.pdf"], store: store, minutes: june2023)
        _ = try await feature.execute(row(feature, "the invoice-2024 pdf from last year"), Action(kind: .primary))
        XCTAssertEqual(opener.calls, ["open /r/invoice-2024.pdf"], "the dated phrase still finds and opens it")
        XCTAssertNil(try store.nlCacheGet("the invoice-2024 pdf from last year"))
    }

    func testAutoOpenFollowsLinksAndRefusesWhatTheTargetIs() throws {
        let dir = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: dir) }
        let app = dir.appendingPathComponent("Tool.app")
        try FileManager.default.createDirectory(at: app, withIntermediateDirectories: true)
        let pdf = dir.appendingPathComponent("real.pdf")
        try Data("%PDF".utf8).write(to: pdf)
        let disguised = dir.appendingPathComponent("invoice.pdf")
        try FileManager.default.createSymbolicLink(at: disguised, withDestinationURL: app)
        let alias = dir.appendingPathComponent("alias.pdf")
        try FileManager.default.createSymbolicLink(at: alias, withDestinationURL: pdf)

        XCTAssertNil(NlFindFeature.autoOpenTarget(disguised.path), "a .pdf link to an app is never opened")
        XCTAssertNil(NlFindFeature.autoOpenTarget(app.path), "a bundle is never opened")
        XCTAssertNil(NlFindFeature.autoOpenTarget(dir.appendingPathComponent("gone.pdf").path))
        let real = pdf.resolvingSymlinksInPath().path
        XCTAssertEqual(NlFindFeature.autoOpenTarget(pdf.path), real)
        XCTAssertEqual(NlFindFeature.autoOpenTarget(alias.path), real, "a link to a document opens the document")
    }
}
