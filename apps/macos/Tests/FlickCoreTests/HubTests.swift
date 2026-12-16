import XCTest

@testable import FlickCore

/// A provider that records what it was asked, waits `delayMs`, streams `deltas`, then throws `failure` if set.
struct FakeProvider: ChatProvider {
    let spec: ProviderSpec
    var deltas: [ProviderDelta] = [.text("answer"), .done(ProviderUsage())]
    var failure: ProviderError?
    var delayMs: UInt64 = 0
    let seen = Locked<[ChatRequest]>([])

    init(_ id: String, wire: WireKind = .anthropic, model: String = "model") {
        // The host is built from a plain id, so the URL always parses.
        let url = URL(string: "https://\(id).example.com/v1") ?? URL(fileURLWithPath: "/")
        spec = ProviderSpec(id: id, wire: wire, baseUrl: url, model: model, keyHost: nil, supportsEffort: true)
    }

    func stream(_ request: ChatRequest, onDelta: (ProviderDelta) -> Void) async throws {
        seen.withLock { $0.append(request) }
        if delayMs > 0 {
            try await Task.sleep(nanoseconds: delayMs * 1_000_000)
        }
        for delta in deltas {
            onDelta(delta)
        }
        if let failure {
            throw failure
        }
    }
}

/// Keys by secret name.
struct FakeKeys: SecretReader {
    var values: [String: String] = [:]

    func read(_ name: SecretName) async -> SecretString? {
        values[name.full].map { SecretString($0) }
    }
}

/// Answers every request from `handler` and records it; no request leaves the process.
final class StubProtocol: URLProtocol {
    static let handler = Locked<(@Sendable (URLRequest) -> (status: Int, body: Data))?>(nil)
    static let seen = Locked<[URLRequest]>([])

    override class func canInit(with request: URLRequest) -> Bool { true }

    override class func canonicalRequest(for request: URLRequest) -> URLRequest { request }

    override func startLoading() {
        StubProtocol.seen.withLock { $0.append(request) }
        guard let reply = StubProtocol.handler.withLock({ $0 })?(request), let url = request.url,
            let response = HTTPURLResponse(
                url: url, statusCode: reply.status, httpVersion: "HTTP/1.1", headerFields: nil)
        else {
            client?.urlProtocol(self, didFailWithError: URLError(.cannotConnectToHost))
            return
        }
        client?.urlProtocol(self, didReceive: response, cacheStoragePolicy: .notAllowed)
        client?.urlProtocol(self, didLoad: reply.body)
        client?.urlProtocolDidFinishLoading(self)
    }

    override func stopLoading() {}
}

final class HubTests: XCTestCase {
    // Split so a scanner never sees one whole key.
    private let key = "sk-ant" + "-api03-" + "hubtest" + "abcdefgh"

    private func collect(
        _ hub: ProviderHub, _ request: ChatRequest = ChatRequest(messages: [ChatMessage(role: .user, content: "q")])
    ) async -> [HubEvent] {
        let events = Locked<[HubEvent]>([])
        await hub.ask(request) { event in events.withLock { $0.append(event) } }
        return events.withLock { $0 }
    }

    private func stubbedHttp(
        _ handler: @escaping @Sendable (URLRequest) -> (status: Int, body: Data)
    ) -> ProviderHttp {
        StubProtocol.handler.withLock { $0 = handler }
        StubProtocol.seen.withLock { $0 = [] }
        let configuration = URLSessionConfiguration.ephemeral
        configuration.protocolClasses = [StubProtocol.self]
        return ProviderHttp(configuration: configuration)
    }

    func testNoProviderSaysSo() async {
        let events = await collect(ProviderHub([]))
        XCTAssertEqual(events, [.error(code: "no_provider", message: "no provider is enabled")])
    }

    func testFallsBackOn5xxAndLaterProvidersGetAutoEffort() async {
        var down = FakeProvider("a")
        down.deltas = []
        down.failure = .status(503)
        let up = FakeProvider("b")
        let request = ChatRequest(messages: [ChatMessage(role: .user, content: "q")], effort: "high")
        let events = await collect(ProviderHub([down, up]), request)
        XCTAssertEqual(
            events,
            [
                .started(provider: "a", model: "model"),
                .fallback(from: "a", to: "b", reason: "server returned HTTP 503"),
                .delta("answer"), .done(provider: "b"),
            ])
        XCTAssertEqual(down.seen.withLock { $0.first?.effort }, "high")
        XCTAssertEqual(up.seen.withLock { $0.count }, 1)
        XCTAssertNil(up.seen.withLock { $0.first?.effort })
    }

    func testClientErrorsAndFailuresAfterTextDoNotFallBack() async {
        var refused = FakeProvider("a")
        refused.deltas = []
        refused.failure = .status(401)
        let next = FakeProvider("b")
        var events = await collect(ProviderHub([refused, next]))
        XCTAssertEqual(events.last, .error(code: "provider_error", message: "server returned HTTP 401"))
        XCTAssertTrue(next.seen.withLock { $0.isEmpty })

        var broken = FakeProvider("a")
        broken.deltas = [.text("half")]
        broken.failure = .network("request failed")
        events = await collect(ProviderHub([broken, next]))
        XCTAssertEqual(events.last, .error(code: "stream_failed", message: "network error: request failed"))
        XCTAssertTrue(next.seen.withLock { $0.isEmpty })

        var last = FakeProvider("a")
        last.deltas = []
        last.failure = .timeout("response")
        events = await collect(ProviderHub([last]))
        XCTAssertEqual(events.last, .error(code: "all_failed", message: "every provider failed"))
    }

    func testNoFirstTokenInTimeFallsBack() async {
        var slow = FakeProvider("a")
        slow.delayMs = 5_000
        let events = await collect(ProviderHub([slow, FakeProvider("b")], firstTokenMs: 50))
        XCTAssertEqual(events[1], .fallback(from: "a", to: "b", reason: "timed out waiting for first token"))
        XCTAssertEqual(events.last, .done(provider: "b"))
    }

    func testMediaGoesToEveryProviderAsGiven() async {
        let image = PngImage(base64: "iVBORw0KGgo=")
        let clip = VideoClip(base64: "AAAAIGZ0eXBpc29t")
        let request = ChatRequest(
            messages: [ChatMessage(role: .user, content: "what is this", images: [image], videos: [clip])])
        for model in ["llama3.1", "gpt-4o"] {
            let provider = FakeProvider("p", wire: .openAi, model: model)
            let events = await collect(ProviderHub([provider]), request)
            XCTAssertEqual(events.last, .done(provider: "p"))
            XCTAssertEqual(provider.seen.withLock { $0.first?.messages.first?.images }, [image])
            XCTAssertEqual(provider.seen.withLock { $0.first?.messages.first?.videos }, [clip])
        }
    }

    func testCancellingStopsWithoutMoreEvents() async {
        var slow = FakeProvider("a")
        slow.delayMs = 5_000
        let hub = ProviderHub([slow, FakeProvider("b")])
        let events = Locked<[HubEvent]>([])
        let task = Task {
            await hub.ask(ChatRequest(messages: [ChatMessage(role: .user, content: "q")])) { event in
                events.withLock { $0.append(event) }
            }
        }
        try? await Task.sleep(nanoseconds: 50_000_000)
        task.cancel()
        await task.value
        XCTAssertEqual(events.withLock { $0 }, [.started(provider: "a", model: "model")])
    }

    func testAnthropicOverHttpsSendsTheKeyHeaderAndStreams() async throws {
        let sse = """
            event: message_start
            data: {"type":"message_start","message":{"usage":{"input_tokens":3}}}

            data: {"type":"content_block_delta","delta":{"type":"text_delta","text":"Hi"}}

            data: {"type":"message_stop"}


            """
        let http = stubbedHttp { _ in (200, Data(sse.utf8)) }
        let spec = ProviderSpec(
            id: "anthropic", wire: .anthropic, baseUrl: try XCTUnwrap(URL(string: "https://api.anthropic.com")),
            model: "claude-haiku-5-5", keyHost: "api.anthropic.com", supportsEffort: true)
        let keys = FakeKeys(values: ["provider.anthropic@api.anthropic.com": key])
        let events = await collect(ProviderHub([HttpChatProvider(spec: spec, keys: keys, http: http)]))
        XCTAssertEqual(
            events,
            [.started(provider: "anthropic", model: "claude-haiku-5-5"), .delta("Hi"), .done(provider: "anthropic")])
        let sent = try XCTUnwrap(StubProtocol.seen.withLock { $0.first })
        XCTAssertEqual(sent.url?.absoluteString, "https://api.anthropic.com/v1/messages")
        XCTAssertEqual(sent.value(forHTTPHeaderField: "x-api-key"), key)
        XCTAssertEqual(sent.value(forHTTPHeaderField: "anthropic-version"), "2023-06-01")
        XCTAssertNil(sent.value(forHTTPHeaderField: "Authorization"))
    }

    func testNoKeyGoesOverPlainHttpToARemoteHost() async throws {
        let http = stubbedHttp { _ in (200, Data("data: [DONE]\n\n".utf8)) }
        let spec = ProviderSpec(
            id: "custom", wire: .openAi, baseUrl: try XCTUnwrap(URL(string: "http://models.example.com/v1")),
            model: "m", keyHost: "models.example.com", supportsEffort: false)
        let keys = FakeKeys(values: ["provider.custom@models.example.com": key])
        let events = await collect(ProviderHub([HttpChatProvider(spec: spec, keys: keys, http: http)]))
        XCTAssertEqual(
            events.last,
            .error(
                code: "provider_error", message: "refusing to send a key over insecure http to models.example.com"))
        XCTAssertTrue(StubProtocol.seen.withLock { $0.isEmpty })
    }

    func testKeylessLocalServerOverHttpAndServerErrors() async throws {
        let http = stubbedHttp { request in
            guard request.url?.port == 11434 else { return (500, Data()) }
            return (200, Data("data: {\"choices\":[{\"delta\":{\"content\":\"ok\"}}]}\n\ndata: [DONE]\n\n".utf8))
        }
        func local(_ id: String, _ port: Int) throws -> HttpChatProvider {
            let spec = ProviderSpec(
                id: id, wire: .openAi, baseUrl: try XCTUnwrap(URL(string: "http://localhost:\(port)/v1")), model: "m",
                keyHost: nil, supportsEffort: false)
            return HttpChatProvider(spec: spec, keys: FakeKeys(), http: http)
        }
        let down = try local("llamacpp", 8080)
        let up = try local("ollama", 11434)
        let events = await collect(ProviderHub([down, up]))
        XCTAssertEqual(events[1], .fallback(from: "llamacpp", to: "ollama", reason: "server returned HTTP 500"))
        XCTAssertEqual(Array(events.suffix(2)), [.delta("ok"), .done(provider: "ollama")])
        let sent = StubProtocol.seen.withLock { $0 }
        XCTAssertTrue(sent.allSatisfy { $0.value(forHTTPHeaderField: "Authorization") == nil })
    }

    func testConfigBuildsOnlyEnabledProvidersInOrder() {
        var config = Providers()
        config.entries["openai"]?.enabled = true
        config.entries["ollama"]?.enabled = true
        config.entries["custom"]?.enabled = true
        let hub = ProviderHub.fromConfig(config, keys: FakeKeys(), http: ProviderHttp())
        XCTAssertEqual(hub.first?.spec.id, "ollama")
        XCTAssertEqual(hub.withModel("openai", "gpt-5")?.spec.model, "gpt-5")
        XCTAssertNil(hub.withModel("anthropic", "x"))
        XCTAssertFalse(hub.isEmpty)
    }

    func testDetectionProbesOnlyLocalPresetPorts() async {
        let http = stubbedHttp { request in
            guard request.url?.port == 11434 else { return (404, Data()) }
            return (200, Data(#"{"data":[{"id":"llama3.2"},{"id":"qwen3"}]}"#.utf8))
        }
        let found = await LocalDetect.detect(http)
        XCTAssertEqual(
            found,
            [DetectedServer(presetId: "ollama", baseUrl: "http://localhost:11434/v1", models: ["llama3.2", "qwen3"])])
        let probed = StubProtocol.seen.withLock { $0 }.compactMap { $0.url?.absoluteString }.sorted()
        XCTAssertEqual(
            probed,
            [
                "http://localhost:11434/v1/models", "http://localhost:1234/v1/models",
                "http://localhost:8080/v1/models",
            ])
    }
}
