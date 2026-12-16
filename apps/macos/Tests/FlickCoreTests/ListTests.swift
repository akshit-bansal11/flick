import XCTest

@testable import FlickCore

final class ListTests: XCTestCase {
    private func json(_ text: String) throws -> Any {
        try XCTUnwrap(ModelLists.json(Data(text.utf8)))
    }

    private func ids(_ models: [ModelInfo]) -> [String] {
        models.map(\.id)
    }

    func testOpenRouterReadsPriceModalitiesAndReasoning() throws {
        let root = try json(
            """
            {"data":[
              {"id":"v/a","pricing":{"prompt":"0.0000025","completion":"0.00001"},
               "architecture":{"input_modalities":["text","image","video"]},
               "supported_parameters":["tools","reasoning"]},
              {"id":"v/b:free","pricing":{"prompt":"0","completion":"0"},
               "architecture":{"input_modalities":["text"]},"supported_parameters":["tools"]},
              {"id":"router","pricing":{"prompt":"-1","completion":"-1"}},
              {"nope":1}
            ]}
            """)
        let got = ModelLists.parse(preset: "openrouter", root)
        XCTAssertEqual(got.count, 3)
        XCTAssertEqual(got[0].priceIn, 2.5)
        XCTAssertEqual(got[0].priceOut, 10)
        XCTAssertEqual(got[0].image, true)
        XCTAssertEqual(got[0].video, true)
        XCTAssertEqual(got[0].efforts, ["low", "medium", "high"])
        XCTAssertEqual(got[1].priceIn, 0)
        XCTAssertEqual(got[1].image, false)
        XCTAssertEqual(got[1].efforts, [])
        XCTAssertNil(got[2].priceIn)
        XCTAssertNil(got[2].image)
        XCTAssertNil(got[2].efforts)
        XCTAssertTrue(ModelLists.parse(preset: "openrouter", try json("\"x\"")).isEmpty)
    }

    func testGeminiStripsTheModelsPrefix() throws {
        let root = try json("{\"data\":[{\"id\":\"models/gemini-4-carbon\"},{\"id\":\"plain\"}]}")
        let got = ModelLists.parse(preset: "gemini", root)
        XCTAssertEqual(ids(got), ["gemini-4-carbon", "plain"])
        XCTAssertNil(got[0].priceIn)
    }

    func testGenericListsIdsOnlyAndCaps() throws {
        let root = try json("{\"data\":[{\"id\":\"a\"},{\"object\":\"x\"},{\"id\":\"b\"}]}")
        let got = ModelLists.parse(preset: "custom", root)
        XCTAssertEqual(got, [ModelInfo(id: "a"), ModelInfo(id: "b")])
        let many = (0..<2100).map { "{\"id\":\"m\($0)\"}" }.joined(separator: ",")
        XCTAssertEqual(ModelLists.parse(preset: "custom", try json("{\"data\":[\(many)]}")).count, 2000)
        XCTAssertTrue(ModelLists.parse(preset: "custom", try json("{}")).isEmpty)
    }

    func testLlamaCppReadsModalitiesAndToleratesOldServers() throws {
        let root = try json(
            """
            {"data":[{"id":"a.gguf","architecture":{"input_modalities":["text","image"]}},{"id":"b.gguf"}]}
            """)
        let got = ModelLists.parse(preset: "llamacpp", root)
        XCTAssertEqual(got[0].image, true)
        XCTAssertEqual(got[0].video, false)
        XCTAssertNil(got[1].image)
    }

    func testLmStudioReadsVisionAndReasoningAndSkipsEmbeddings() throws {
        let root = try json(
            """
            {"models":[
              {"type":"llm","key":"a","capabilities":{"vision":true,
               "reasoning":{"allowed_options":["off","low","high"],"default":"low"}}},
              {"type":"llm","key":"b","capabilities":{"vision":false}},
              {"type":"embedding","key":"e"},
              {"type":"llm","key":"c"}
            ]}
            """)
        let got = LmStudioList.parse(root)
        XCTAssertEqual(ids(got), ["a", "b", "c"])
        XCTAssertEqual(got[0].image, true)
        XCTAssertEqual(got[0].efforts, ["low", "high"])
        XCTAssertEqual(got[1].image, false)
        XCTAssertEqual(got[1].efforts, [])
        XCTAssertNil(got[2].image)
        XCTAssertNil(got[2].efforts)
    }

    func testAnthropicKeepsActiveAndReadsEfforts() throws {
        let level = { (on: Bool) in "{\"supported\":\(on)}" }
        let root = try json(
            """
            {"data":[
              {"id":"a","lifecycle":"active","capabilities":{"image_input":{"supported":true},"effort":{
                "supported":true,"low":\(level(true)),"medium":\(level(false)),"high":\(level(true)),
                "xhigh":\(level(true)),"max":\(level(true))}}},
              {"id":"old","lifecycle":"retired","capabilities":null},
              {"id":"dep","lifecycle":"deprecated","capabilities":null},
              {"id":"b"},
              {"id":"x","lifecycle":"active","capabilities":{"effort":{"supported":true,"low":\(level(true)),
                "medium":\(level(true)),"high":\(level(true)),"xhigh":null,"max":\(level(true))}}},
              {"id":"u","capabilities":{"effort":{"supported":false,"low":\(level(true)),"high":\(level(true))}}}
            ]}
            """)
        let got = AnthropicList.parse(root)
        XCTAssertEqual(ids(got), ["a", "b", "x", "u"])
        XCTAssertEqual(got[0].efforts, ["low", "high", "xhigh", "max"])
        XCTAssertEqual(got[0].image, true)
        XCTAssertEqual(got[1].efforts, [])
        XCTAssertNil(got[1].image)
        XCTAssertEqual(got[2].efforts, ["low", "medium", "high", "max"])
        XCTAssertEqual(got[3].efforts, [])
    }

    func testOllamaTagsAndShow() throws {
        let tags = try json("{\"models\":[{\"name\":\"llava:7b\"},{\"x\":1},{\"name\":\"nomic\"}]}")
        XCTAssertEqual(OllamaList.parseTags(tags), ["llava:7b", "nomic"])
        let show = { (text: String) in OllamaList.Show(try XCTUnwrap(ModelLists.json(Data(text.utf8)))) }
        XCTAssertEqual(OllamaList.info("a", try show("{\"capabilities\":[\"completion\",\"vision\"]}"))?.image, true)
        XCTAssertEqual(OllamaList.info("a", try show("{\"capabilities\":[\"completion\"]}"))?.image, false)
        XCTAssertNil(OllamaList.info("a", try show("{\"capabilities\":[\"embedding\"]}")))
        XCTAssertNil(OllamaList.info("a", nil)?.image)
        XCTAssertNotNil(OllamaList.info("a", nil))
        XCTAssertNil(OllamaList.info("a", try show("{}"))?.image)
    }

    private func stubbed(_ handler: @escaping @Sendable (URLRequest) -> (status: Int, body: Data)) -> ProviderHttp {
        StubProtocol.handler.withLock { $0 = handler }
        StubProtocol.seen.withLock { $0 = [] }
        let configuration = URLSessionConfiguration.ephemeral
        configuration.protocolClasses = [StubProtocol.self]
        return ProviderHttp(configuration: configuration)
    }

    func testOllamaFetchKeepsModelsWhenShowFails() async throws {
        let http = stubbed { request in
            let path = request.url?.path ?? ""
            if path == "/api/tags" {
                return (200, Data("{\"models\":[{\"name\":\"a\"},{\"name\":\"b\"}]}".utf8))
            }
            return (500, Data("boom".utf8))
        }
        let base = try XCTUnwrap(URL(string: "http://localhost:11434/v1"))
        let got = try await OllamaList.fetch(http, base)
        XCTAssertEqual(got, [ModelInfo(id: "a"), ModelInfo(id: "b")])
        // One tags call plus one show call per model, all against the server root.
        let seen = StubProtocol.seen.withLock { $0.compactMap { $0.url?.path } }
        XCTAssertEqual(seen.filter { $0 == "/api/tags" }.count, 1)
        XCTAssertEqual(seen.filter { $0 == "/api/show" }.count, 2)
    }

    func testOllamaFetchReadsCapabilities() async throws {
        let http = stubbed { request in
            let path = request.url?.path ?? ""
            let body =
                path == "/api/tags"
                ? "{\"models\":[{\"name\":\"a\"}]}" : "{\"capabilities\":[\"completion\",\"vision\"]}"
            return (200, Data(body.utf8))
        }
        let base = try XCTUnwrap(URL(string: "http://localhost:11434/v1"))
        let got = try await OllamaList.fetch(http, base)
        XCTAssertEqual(got, [ModelInfo(id: "a", image: true)])
    }

    func testOpenAiListSendsTheBoundKeyAndAnthropicNeedsOne() async throws {
        let http = stubbed { _ in (200, Data("{\"data\":[{\"id\":\"m1\"}]}".utf8)) }
        let key = "sk-" + "test" + "listkey" + "abcdefgh"
        let name = try XCTUnwrap(SecretName.provider("openai", host: "api.openai.com"))
        let base = try XCTUnwrap(URL(string: "https://api.openai.com/v1"))
        let spec = ProviderSpec(
            id: "openai", wire: .openAi, baseUrl: base, model: "m", keyHost: "api.openai.com", supportsEffort: true)
        let provider = HttpChatProvider(spec: spec, keys: FakeKeys(values: [name.full: key]), http: http)
        let got = try await provider.fetchModels()
        XCTAssertEqual(got, [ModelInfo(id: "m1")])
        let sent = StubProtocol.seen.withLock { $0.first }
        XCTAssertEqual(sent?.url?.absoluteString, "https://api.openai.com/v1/models")
        XCTAssertEqual(sent?.value(forHTTPHeaderField: "Authorization"), "Bearer \(key)")

        let anthropic = ProviderSpec(
            id: "anthropic", wire: .anthropic, baseUrl: try XCTUnwrap(URL(string: "https://api.anthropic.com")),
            model: "m", keyHost: nil, supportsEffort: true)
        let keyless = HttpChatProvider(spec: anthropic, keys: FakeKeys(), http: http)
        do {
            _ = try await keyless.fetchModels()
            XCTFail("a keyless Anthropic list must fail")
        } catch let error as ProviderError {
            XCTAssertEqual(error, .noKey(host: "api.anthropic.com"))
        }
    }

    func testAProviderWithoutAListSaysSo() async {
        do {
            _ = try await FakeProvider("a").fetchModels()
            XCTFail("the default has no list")
        } catch {
            XCTAssertEqual(error as? ProviderError, .decode("model list not supported"))
        }
    }
}
