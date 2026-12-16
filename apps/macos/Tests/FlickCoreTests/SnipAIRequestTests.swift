import XCTest

@testable import FlickCore

/// Isolated URL protocol stub for `SnipAIRequestTests`.
private final class SnipAIStubProtocol: URLProtocol {
    static let handler = Locked<(@Sendable (URLRequest) -> (status: Int, body: Data))?>(nil)
    static let seen = Locked<[URLRequest]>([])

    override class func canInit(with request: URLRequest) -> Bool { true }

    override class func canonicalRequest(for request: URLRequest) -> URLRequest { request }

    override func startLoading() {
        SnipAIStubProtocol.seen.withLock { $0.append(request) }
        guard let reply = SnipAIStubProtocol.handler.withLock({ $0 })?(request), let url = request.url,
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

/// Tests for `SnipAIRequest` (MA22): request shape, secret gating, force retries, routing and thumbnails.
final class SnipAIRequestTests: XCTestCase {
    private func stubbedHttp(
        _ handler: @escaping @Sendable (URLRequest) -> (status: Int, body: Data)
    ) -> ProviderHttp {
        SnipAIStubProtocol.handler.withLock { $0 = handler }
        SnipAIStubProtocol.seen.withLock { $0 = [] }
        let configuration = URLSessionConfiguration.ephemeral
        configuration.protocolClasses = [SnipAIStubProtocol.self]
        return ProviderHttp(configuration: configuration)
    }

    func testTextRequestWrapsReadTextInSnipBlock() {
        let request = SnipAIRequest.request(prompt: "Translate into French.", text: "hola")
        let message = request.messages.first
        XCTAssertEqual(message?.content, "Translate into French.\n\n<snip>\nhola\n</snip>")
        XCTAssertEqual(message?.images, [])
        XCTAssertEqual(message?.videos, [])
        XCTAssertEqual(request.system, SnipAIRequest.system)
        XCTAssertEqual(request.maxTokens, SnipAIRequest.maxTokens)
    }

    func testShotRequestCarriesImageAndNoOcrText() {
        let image = PngImage(base64: "QUJD")
        let request = SnipAIRequest.request(prompt: "Describe.", text: nil, image: image)
        let message = request.messages.first
        XCTAssertEqual(message?.content, "Describe.")
        XCTAssertEqual(message?.images, [image])
        XCTAssertEqual(message?.videos, [])
        XCTAssertFalse(message?.content.contains("<snip>") ?? true)
    }

    func testNoModelForTextOnlyOrEmptyIndex() {
        let imageError = SnipAIRequest.usable(.unrouted, role: .snipImage)
        XCTAssertEqual(imageError?.code, "no_model")
        XCTAssertEqual(
            imageError?.message,
            "None of your models reads images. Add one in Settings > Providers or pick a model in Settings > Models.")
        XCTAssertNil(SnipAIRequest.usable(.unrouted, role: .snipText))
        XCTAssertNil(SnipAIRequest.usable(.pinned(provider: "ollama", model: "text-only"), role: .snipImage))

        var index = ModelIndex()
        index.replace(
            "ollama", [ModelRecord(id: "llama3", caps: ModelCaps(image: false, priceIn: 0, priceOut: 0))], fetched: "t")
        var config = Config()
        config.providers.entries["ollama"]?.enabled = true
        let route = ModelRoute.forRole(config, index, .snipImage)
        XCTAssertEqual(route, .unrouted)
        XCTAssertEqual(SnipAIRequest.usable(route, role: .snipImage)?.code, "no_model")
    }

    func testSecretTextIsBlockedBeforeAnyProviderIsContacted() {
        let key = "sk-" + String(repeating: "aB3xK9mQ", count: 5)
        switch SnipAIRequest.checkText("my key \(key)") {
        case .failure(let error):
            XCTAssertEqual(error.code, "secret_blocked")
            XCTAssertFalse(error.message.contains(key))
        case .success:
            XCTFail("expected secret_blocked")
        }
        XCTAssertEqual(try? SnipAIRequest.checkText("  \n").get(), nil)
        if case .failure(let empty) = SnipAIRequest.checkText("  \n") {
            XCTAssertEqual(empty.code, "no_text")
        }
        XCTAssertEqual(try? SnipAIRequest.checkText(" hola ").get(), "hola")
    }

    func testImageGateRetriesProtectedAndUncheckedWithForceButBlocksSecrets() {
        let key = "sk-" + String(repeating: "aB3xK9mQ", count: 5)
        let fine: () -> String? = { "hello" }
        let empty: () -> String? = { "" }
        let failed: () -> String? = { nil }
        let secret: () -> String? = { key }

        if case .failure(let error) = SnipAIRequest.imageGate(black: true, force: false, read: fine) {
            XCTAssertEqual(error.code, "protected")
        } else {
            XCTFail("expected protected")
        }
        XCTAssertNoThrow(try SnipAIRequest.imageGate(black: true, force: true, read: fine).get())

        if case .failure(let error) = SnipAIRequest.imageGate(black: false, force: false, read: failed) {
            XCTAssertEqual(error.code, "unchecked")
        } else {
            XCTFail("expected unchecked")
        }
        XCTAssertNoThrow(try SnipAIRequest.imageGate(black: false, force: true, read: failed).get())
        XCTAssertNoThrow(try SnipAIRequest.imageGate(black: false, force: false, read: empty).get())

        if case .failure(let error) = SnipAIRequest.imageGate(black: false, force: true, read: secret) {
            XCTAssertEqual(error.code, "secret_blocked")
        } else {
            XCTFail("expected secret_blocked even with force")
        }
    }

    func testSendRechecksSnipAndFunctionEnabledBeforeContactingProvider() async {
        let provider = FakeProvider("ollama", wire: .openAi, model: "llama3")
        let hub = ProviderHub([provider])
        let request = SnipAIRequest.request(prompt: "Translate.", text: "hi")
        var config = Config()
        config.features["snip"] = TomlTable(["ai_text_enabled": .bool(true)])

        let snipOff = await SnipAIRequest.send(
            fn: .aiText, role: .snipText, request: request, seed: SnipAiResult(original: "hi"),
            running: { false }, config: config, index: ModelIndex(), hub: hub)
        XCTAssertEqual(snipOff, .failure(SnipAIRequest.stopped))
        XCTAssertTrue(provider.seen.withLock { $0.isEmpty })

        let fnOff = await SnipAIRequest.send(
            fn: .aiText, role: .snipText, request: request, seed: SnipAiResult(original: "hi"),
            running: { true }, config: Config(), index: ModelIndex(), hub: hub)
        XCTAssertEqual(fnOff, .failure(SnipAIRequest.stopped))
        XCTAssertTrue(provider.seen.withLock { $0.isEmpty })
    }

    func testSendPinnedDoesNotFallbackAndAutoFallsBack() async {
        let http = stubbedHttp { request in
            if request.url?.port == 8080 {
                return (500, Data())
            }
            return (200, Data("data: {\"choices\":[{\"delta\":{\"content\":\"ok\"}}]}\n\ndata: [DONE]\n\n".utf8))
        }
        var config = Config()
        config.features["snip"] = TomlTable(["ai_text_enabled": .bool(true)])
        config.providers.entries["llamacpp"]?.enabled = true
        config.providers.entries["ollama"]?.enabled = true
        config.providers.order = ["llamacpp", "ollama"]
        config.models.snipText = "llamacpp/m1"
        var index = ModelIndex()
        index.replace("llamacpp", [ModelRecord(id: "m1", caps: ModelCaps(priceIn: 0, priceOut: 0))], fetched: "t")
        index.replace("ollama", [ModelRecord(id: "m2", caps: ModelCaps(priceIn: 0, priceOut: 0))], fetched: "t")
        let hub = ProviderHub.fromConfig(config.providers, keys: FakeKeys(), http: http)
        let request = SnipAIRequest.request(prompt: "Translate.", text: "hi")

        let pinned = await SnipAIRequest.send(
            fn: .aiText, role: .snipText, request: request, seed: SnipAiResult(original: "hi"),
            running: { true }, config: config, index: index, hub: hub)
        if case .failure(let error) = pinned {
            XCTAssertEqual(error.code, "provider")
        } else {
            XCTFail("expected pinned provider error without fallback")
        }
        XCTAssertEqual(SnipAIStubProtocol.seen.withLock { $0.count }, 1)

        SnipAIStubProtocol.seen.withLock { $0 = [] }
        config.models.snipText = nil
        let auto = await SnipAIRequest.send(
            fn: .aiText, role: .snipText, request: request, seed: SnipAiResult(original: "hi"),
            running: { true }, config: config, index: index, hub: hub)
        switch auto {
        case .success(let result):
            XCTAssertTrue(result.auto)
            XCTAssertEqual(result.result, "ok")
            XCTAssertEqual(result.provider, "ollama")
            XCTAssertEqual(result.original, "hi")
        case .failure(let error):
            XCTFail("expected auto fallback to succeed, got \(error.code)")
        }
    }

    func testSendWithEmptyHubReturnsNoProvider() async {
        var config = Config()
        config.features["snip"] = TomlTable(["ai_text_enabled": .bool(true)])
        let request = SnipAIRequest.request(prompt: "Translate.", text: "hi")
        let outcome = await SnipAIRequest.send(
            fn: .aiText, role: .snipText, request: request, seed: SnipAiResult(),
            running: { true }, config: config, index: ModelIndex(), hub: ProviderHub([]))
        XCTAssertEqual(outcome, .failure(.noProvider))
    }

    func testCollectKeepsProviderMessageAndHandlesStop() {
        let failed = SnipAIRequest.collect(
            [
                .started(provider: "p", model: "m"),
                .error(code: "provider_error", message: "HTTP 400: this model does not take images"),
            ], seed: SnipAiResult())
        XCTAssertEqual(
            failed, .failure(SnipError(code: "provider", message: "HTTP 400: this model does not take images")))

        let stopped = SnipAIRequest.collect([.delta("partial")], seed: SnipAiResult())
        XCTAssertEqual(stopped, .failure(SnipAIRequest.stopped))

        let done = SnipAIRequest.collect(
            [.started(provider: "p", model: "m"), .delta("Bon"), .delta("jour"), .done(provider: "p")],
            seed: SnipAiResult(original: "hello", auto: true))
        XCTAssertEqual(
            done,
            .success(SnipAiResult(original: "hello", result: "Bonjour", provider: "p", model: "m", auto: true)))
    }

    func testThumbnailDataUrlAndLongEdgeBound() {
        let raw = Data([137, 80, 78, 71])
        let url = SnipAIRequest.thumbnailDataUrl(raw)
        XCTAssertTrue(url.hasPrefix("data:image/png;base64,"))
        XCTAssertEqual(SnipAIRequest.decodeThumbnail(url), raw)
        XCTAssertNil(SnipAIRequest.decodeThumbnail("not-a-data-url"))

        let wide = SnipPixels.fitLongEdge(width: 1920, height: 600, maxEdge: SnipAIRequest.thumbEdge)
        XCTAssertEqual(wide.width, 480)
        XCTAssertEqual(wide.height, 150)
        let small = SnipPixels.fitLongEdge(width: 40, height: 30, maxEdge: SnipAIRequest.thumbEdge)
        XCTAssertEqual(small.width, 40)
        XCTAssertEqual(small.height, 30)
    }

    func testModelLabelFollowsRoute() {
        var config = Config()
        config.providers.entries["ollama"]?.enabled = true
        config.providers.order = ["ollama"]
        var index = ModelIndex()
        index.replace(
            "ollama",
            [ModelRecord(id: "text-only", caps: ModelCaps(image: false, priceIn: 0, priceOut: 0))],
            fetched: "t")
        let hub = ProviderHub.fromConfig(config.providers, keys: FakeKeys(), http: ProviderHttp())
        XCTAssertNil(SnipAIRequest.modelLabel(config: config, index: index, role: .snipImage, hub: hub))
        XCTAssertEqual(
            SnipAIRequest.modelLabel(config: config, index: index, role: .snipText, hub: hub), "ollama/text-only")
    }

    // MARK: Recording to AI

    func testVideoSizeCapLeavesRoomForBase64AndNamesCapAndPath() {
        let max = SnipAIRequest.maxVideoBytes
        XCTAssertLessThanOrEqual((max + 2) / 3 * 4 + SnipAIRequest.requestHeadroom, SnipAIRequest.maxVideoRequest)
        XCTAssertGreaterThan(max, 14_000_000)
        XCTAssertNil(SnipAIRequest.checkVideoSize(max, path: "/tmp/rec-1.mp4"))
        let over = SnipAIRequest.checkVideoSize(max + 1, path: "/tmp/rec-1.mp4")
        XCTAssertEqual(over?.code, "too_large")
        XCTAssertTrue(over?.message.contains("14 MB") ?? false)
        XCTAssertTrue(over?.message.contains("/tmp/rec-1.mp4") ?? false)
    }

    func testReadVideoEncodesSmallFileKeepsOverCapFileAndReportsMissing() throws {
        let missing = SnipAIRequest.readVideo(at: "/tmp/no-such-flick-recording.mp4")
        if case .failure(let error) = missing {
            XCTAssertEqual(error.code, "read")
        } else {
            XCTFail("expected read error for missing file")
        }
        let dir = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        try FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
        defer { try? FileManager.default.removeItem(at: dir) }
        let file = dir.appendingPathComponent("rec-1.mp4")
        let bytes = Data("hello video".utf8)
        try bytes.write(to: file)

        XCTAssertEqual(try SnipAIRequest.readVideo(at: file.path).get(), bytes.base64EncodedString())
        if case .failure(let error) = SnipAIRequest.readVideo(at: file.path, maxBytes: 4) {
            XCTAssertEqual(error.code, "too_large")
            XCTAssertTrue(error.message.contains("14 MB"))
            XCTAssertTrue(error.message.contains(file.path))
        } else {
            XCTFail("expected too_large for file over cap")
        }
        XCTAssertTrue(FileManager.default.fileExists(atPath: file.path))
    }

    func testVideoRequestCarriesOneClipAndRenderedPrompt() {
        let clip = VideoClip(base64: "AAAA")
        let prompt = SnipOptions.renderPrompt(.aiVideo, prompt: "", language: "French")
        let request = SnipAIRequest.request(prompt: prompt, text: nil, video: clip)
        let message = request.messages.first
        XCTAssertEqual(message?.content, "Describe this video.")
        XCTAssertEqual(message?.videos, [clip])
        XCTAssertEqual(message?.images, [])
        XCTAssertFalse(message?.content.contains("<snip>") ?? true)
    }

    func testNoModelForIndexWithoutVideoAndSendRechecksVideoEnabled() async {
        var index = ModelIndex()
        index.replace(
            "ollama",
            [ModelRecord(id: "vision", caps: ModelCaps(image: true, video: false, priceIn: 0, priceOut: 0))],
            fetched: "t")
        var config = Config()
        config.providers.entries["ollama"]?.enabled = true
        config.providers.order = ["ollama"]
        let route = ModelRoute.forRole(config, index, .snipVideo)
        XCTAssertEqual(route, .unrouted)
        let error = SnipAIRequest.usable(route, role: .snipVideo)
        XCTAssertEqual(error?.code, "no_model")
        XCTAssertEqual(
            error?.message,
            "None of your models reads video. Add one in Settings > Providers or pick a model in Settings > Models.")

        let provider = FakeProvider("ollama", wire: .openAi, model: "vision")
        let hub = ProviderHub([provider])
        XCTAssertNil(SnipAIRequest.modelLabel(config: config, index: index, role: .snipVideo, hub: hub))

        let request = SnipAIRequest.request(prompt: "Describe this video.", text: nil, video: VideoClip(base64: "AAAA"))
        let videoOff = await SnipAIRequest.send(
            fn: .aiVideo, role: .snipVideo, request: request, seed: SnipAiResult(),
            running: { true }, config: config, index: index, hub: hub)
        XCTAssertEqual(videoOff, .failure(SnipAIRequest.stopped))
        XCTAssertTrue(provider.seen.withLock { $0.isEmpty })

        config.features["snip"] = TomlTable(["ai_video_enabled": .bool(true)])
        let snipOff = await SnipAIRequest.send(
            fn: .aiVideo, role: .snipVideo, request: request, seed: SnipAiResult(),
            running: { false }, config: config, index: index, hub: hub)
        XCTAssertEqual(snipOff, .failure(SnipAIRequest.stopped))
        XCTAssertTrue(provider.seen.withLock { $0.isEmpty })

        let noVideo = await SnipAIRequest.send(
            fn: .aiVideo, role: .snipVideo, request: request, seed: SnipAiResult(),
            running: { true }, config: config, index: index, hub: hub)
        XCTAssertEqual(noVideo, .failure(.noModel("video")))
        XCTAssertTrue(provider.seen.withLock { $0.isEmpty })
    }

    func testVideoFactsFormatsSizeAndDuration() {
        let zero = RecordedFile(path: "/tmp/rec-0.mp4", durationMs: 0, bytes: 0)
        XCTAssertEqual(SnipAIRequest.videoFacts(zero), "0.0 MB \u{00B7} 0:00")
        let sample = RecordedFile(path: "/tmp/rec-1.mp4", durationMs: 65_000, bytes: 2_400_000)
        XCTAssertEqual(sample.name, "rec-1.mp4")
        XCTAssertEqual(SnipAIRequest.videoFacts(sample), "2.4 MB \u{00B7} 1:05")
    }
}
