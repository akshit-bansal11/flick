import XCTest

@testable import FlickCore

final class EnginesTests: XCTestCase {
    // Split so a scanner never sees one whole key.
    private let key = "engine" + "-key-" + "abcdefgh1234"

    private let question = ChoiceQuestion(phrase: "my cv", candidates: EnginesTests.candidates)

    private static let candidates = [
        NlCandidate(name: "a.pdf", parent: "/Users/me/Docs"), NlCandidate(name: "cv.pdf", parent: "/x"),
    ]

    private func stubbed(_ status: Int, _ reply: String) -> ProviderHttp {
        let body = Data(reply.utf8)
        StubProtocol.handler.withLock { $0 = { _ in (status, body) } }
        StubProtocol.seen.withLock { $0 = [] }
        let configuration = URLSessionConfiguration.ephemeral
        configuration.protocolClasses = [StubProtocol.self]
        return ProviderHttp(configuration: configuration)
    }

    private func engine(
        _ http: ProviderHttp, id: String = "laya", base: String = "http://127.0.0.1:8000", keyHost: String? = nil,
        keys: [String: String] = [:]
    ) throws -> SystemOneEngine {
        let url = try XCTUnwrap(URL(string: base))
        return SystemOneEngine(
            id: id, baseUrl: url, keyHost: keyHost, keys: FakeKeys(values: keys), keyRequired: id == "jev",
            timeoutMs: 2000, http: http)
    }

    /// The body a stubbed request carried (URLSession hands a protocol the body as a stream).
    private func body(of request: URLRequest) -> Data {
        if let data = request.httpBody {
            return data
        }
        guard let stream = request.httpBodyStream else { return Data() }
        stream.open()
        defer { stream.close() }
        var data = Data()
        var buffer = [UInt8](repeating: 0, count: 4096)
        while true {
            let read = stream.read(&buffer, maxLength: buffer.count)
            if read <= 0 {
                break
            }
            data.append(buffer, count: read)
        }
        return data
    }

    private func ok(_ choice: String) -> String {
        #"{"model":"laya-latest","answers":{"pick":{"type":"choice","choice":"\#(choice)","probabilities":{"1":0.9},"#
            + #""confidence":0.8}}}"#
    }

    // MARK: system one

    func testTheBodyHoldsOnlyThePhraseAndNamesWithTheirFolders() {
        let expected: JSONValue = .object([
            "state": .object(["phrase": .string("my cv")]), "model": .string("kev-latest"),
            "questions": .object([
                "pick": .object([
                    "type": .string("choice"), "instructions": .string(SystemOneEngine.instructions),
                    "criteria": .object(["0": .string("a.pdf in /Users/me/Docs"), "1": .string("cv.pdf in /x")]),
                ])
            ]),
        ])
        XCTAssertEqual(SystemOneEngine.body("kev", question), expected)
    }

    func testAnswersAreParsedStrictly() throws {
        let good = try SystemOneEngine.parse("laya", count: 2, body: Data(ok("1").utf8))
        XCTAssertEqual(good, ChoiceAnswer(index: 1, probability: 0.9, engine: "laya"))
        let confidence = try SystemOneEngine.parse("laya", count: 2, body: Data(ok("0").utf8))
        XCTAssertEqual(confidence.probability, 0.8)
        let bad = [ok("5"), ok("x"), "{nope", #"{"answers":{}}"#, #"{"answers":{"pick":{"choice":"1"}}}"#]
        for reply in bad {
            XCTAssertThrowsError(try SystemOneEngine.parse("laya", count: 2, body: Data(reply.utf8)), reply)
        }
        let high = #"{"answers":{"pick":{"choice":"1","probabilities":{"1":1.5}}}}"#
        XCTAssertThrowsError(try SystemOneEngine.parse("laya", count: 2, body: Data(high.utf8)))
    }

    func testAPickIsAskedWithTheBearerKeyInTheHeaderOnly() async throws {
        let http = stubbed(200, ok("1"))
        let laya = try engine(http, keys: ["engine.laya@127.0.0.1": key])
        let answer = try await laya.choose(question)
        XCTAssertEqual(answer, ChoiceAnswer(index: 1, probability: 0.9, engine: "laya"))
        let sent = try XCTUnwrap(StubProtocol.seen.withLock { $0.first })
        XCTAssertEqual(sent.url?.absoluteString, "http://127.0.0.1:8000/v1/systemone")
        XCTAssertEqual(sent.value(forHTTPHeaderField: "Authorization"), "Bearer \(key)")
        let text = String(decoding: body(of: sent), as: UTF8.self)
        XCTAssertFalse(text.contains(key), "the key never reaches the body")
        let decoded = try JSONSerialization.jsonObject(with: body(of: sent)) as? NSDictionary
        let wire = try CaptureJSON.encode(SystemOneEngine.body("laya", question))
        let expected = try JSONSerialization.jsonObject(with: wire)
        XCTAssertEqual(decoded, expected as? NSDictionary)
    }

    func testAKeyBoundToAnotherHostIsNeverSent() async throws {
        let http = stubbed(200, ok("1"))
        let laya = try engine(http, keyHost: "other.example", keys: ["engine.laya@other.example": key])
        do {
            _ = try await laya.choose(question)
            XCTFail("sent to the wrong host")
        } catch let error as EngineError {
            guard case .unreachable = error else { return XCTFail("\(error)") }
        }
        XCTAssertTrue(StubProtocol.seen.withLock { $0.isEmpty })
    }

    func testPlainHttpToARemoteIsRefusedEvenWithoutAKey() async throws {
        let http = stubbed(200, ok("1"))
        let remote = try engine(http, base: "http://example.invalid")
        do {
            _ = try await remote.choose(question)
            XCTFail("phrase sent over plain http")
        } catch let error as EngineError {
            XCTAssertTrue(error.description.contains("http"), error.description)
        }
        XCTAssertTrue(StubProtocol.seen.withLock { $0.isEmpty })
    }

    func testJevRefusesWithoutAKey() async throws {
        let http = stubbed(200, ok("1"))
        let jev = try engine(http, id: "jev", base: "https://api.typesafe.ai", keyHost: "api.typesafe.ai")
        do {
            _ = try await jev.choose(question)
            XCTFail("asked without a key")
        } catch let error as EngineError {
            XCTAssertEqual(error, .unreachable("no key"))
        }
        XCTAssertTrue(StubProtocol.seen.withLock { $0.isEmpty })
    }

    func testAServerErrorIsABadResponse() async throws {
        let laya = try engine(stubbed(500, ""))
        do {
            _ = try await laya.choose(question)
            XCTFail("accepted a 500")
        } catch let error as EngineError {
            XCTAssertEqual(error, .badResponse("status 500"))
        }
    }

    // MARK: LLM picker

    func testTheLlmReplyIsParsedStrictly() {
        func accepted(_ reply: String) -> Bool { (try? LlmPicker.parse(reply, count: 3)) != nil }
        XCTAssertTrue(accepted(#"{"index": 1, "p": 0.5}"#))
        XCTAssertTrue(accepted("```json\n{\"index\":2,\"p\":1}\n```"))
        XCTAssertFalse(accepted(#"Sure! {"index":1,"p":0.5}"#))
        XCTAssertFalse(accepted(#"{"index":1,"p":0.5,"why":"x"}"#))
        XCTAssertFalse(accepted(#"{"index":3,"p":0.5}"#))
        XCTAssertFalse(accepted(#"{"index":-1,"p":0.5}"#))
        XCTAssertFalse(accepted(#"{"index":1.5,"p":0.5}"#))
        XCTAssertFalse(accepted(#"{"index":1,"p":1.5}"#))
        XCTAssertFalse(accepted(#"{"index":true,"p":0.5}"#))
        XCTAssertFalse(accepted("```json\n{\"index\":1,\"p\":0.5}"))
        XCTAssertFalse(accepted(""))
    }

    func testTheLlmPickerSendsOnlyNamesAndFolders() async throws {
        var provider = FakeProvider("a")
        provider.deltas = [.text(#"{"index":1,"#), .text(#""p":0.7}"#), .done(ProviderUsage())]
        let answer = try await LlmPicker(provider: provider, timeoutMs: 2000).choose(question)
        XCTAssertEqual(answer, ChoiceAnswer(index: 1, probability: 0.7, engine: "llm"))
        let sent = try XCTUnwrap(provider.seen.withLock { $0.first })
        XCTAssertEqual(sent.messages.count, 1)
        let prompt = try XCTUnwrap(sent.messages.first?.content)
        XCTAssertEqual(prompt, LlmPicker.prompt(question))
        let listed = "Phrase: my cv\nCandidates:\n0. a.pdf (in /Users/me/Docs)\n1. cv.pdf (in /x)\n"
        XCTAssertTrue(prompt.hasSuffix(listed))
    }

    func testAnUnclearLlmReplyOrASlowOneIsRefused() async {
        var chatty = FakeProvider("a")
        chatty.deltas = [.text("pick b"), .done(ProviderUsage())]
        var slow = FakeProvider("b")
        slow.delayMs = 1000
        let cases: [(ChatProvider, EngineError)] = [(chatty, .badResponse("not strict json")), (slow, .timeout)]
        for (provider, expected) in cases {
            do {
                _ = try await LlmPicker(provider: provider, timeoutMs: 100).choose(question)
                XCTFail("accepted")
            } catch let error as EngineError {
                XCTAssertEqual(error, expected)
            } catch {
                XCTFail("\(error)")
            }
        }
    }

    // MARK: building

    func testOnlyEnabledUsableEnginesAreBuiltInOrder() {
        var config = Config()
        for id in ["laya", "kev", "llm", "jev"] {
            config.decision.engines[id]?.enabled = true
        }
        let http = ProviderHttp()
        let keys = FakeKeys()
        let withLlm = DecisionEngines.build(config, keys: keys, http: http, llm: FakeProvider("a"))
        XCTAssertEqual(withLlm.map(\.id), ["laya", "llm", "jev"], "kev has no base URL")
        let without = DecisionEngines.build(config, keys: keys, http: http, llm: nil)
        XCTAssertEqual(without.map(\.id), ["laya", "jev"])
        XCTAssertTrue(DecisionEngines.build(Config(), keys: keys, http: http, llm: nil).isEmpty, "all off by default")
    }
}
