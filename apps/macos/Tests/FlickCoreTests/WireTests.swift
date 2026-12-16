import XCTest

@testable import FlickCore

final class WireTests: XCTestCase {
    private func json(_ text: String) throws -> Any {
        try JSONSerialization.jsonObject(with: Data(text.utf8), options: [.fragmentsAllowed])
    }

    private func messages(_ text: String) throws -> [ChatMessage] {
        let list = try XCTUnwrap(try json(text) as? [[String: Any]])
        return try list.map { node in
            let role: ChatRole
            switch node["role"] as? String {
            case "system": role = .system
            case "user": role = .user
            default: role = .assistant
            }
            let images = (node["images"] as? [String] ?? []).map { PngImage(base64: $0) }
            let videos = (node["videos"] as? [String] ?? []).map { VideoClip(base64: $0) }
            return ChatMessage(
                role: role, content: try XCTUnwrap(node["content"] as? String), images: images, videos: videos)
        }
    }

    func testRequestBodiesMatchRust() throws {
        let rows = try Vectors.rows("wire.txt")
        XCTAssertFalse(rows.isEmpty)
        for row in rows {
            XCTAssertEqual(row[0], "W")
            let wire: WireKind = row[1] == "anthropic" ? .anthropic : .openAi
            let spec = ProviderSpec(
                id: "vector", wire: wire, baseUrl: try XCTUnwrap(URL(string: "https://example.test/v1")),
                model: row[2], keyHost: nil, supportsEffort: row[3] == "true")
            let request = ChatRequest(
                messages: try messages(row[7]), effort: row[4] == "-" ? nil : row[4],
                maxTokens: try XCTUnwrap(Int(row[5])), system: row[6] == "-" ? nil : row[6])
            let body: JSONValue?
            do {
                body = try wire == .anthropic ? AnthropicWire.body(spec, request) : OpenAiWire.body(spec, request)
            } catch ProviderError.decode, ProviderError.mediaUnsupported {
                body = nil
            }
            guard row[8] != "-" else {
                XCTAssertNil(body, "wire.txt expects a refusal: \(row[7])")
                continue
            }
            let built = try CaptureJSON.encode(try XCTUnwrap(body))
            let expected = try XCTUnwrap(try json(row[8]) as? NSDictionary)
            let actual = try XCTUnwrap(try JSONSerialization.jsonObject(with: built) as? NSDictionary)
            XCTAssertEqual(actual, expected, "wire.txt: \(row[8])")
        }
    }

    func testPresetsEffortAndVisionMatchRust() throws {
        let rows = try Vectors.rows("presets.txt")
        let presets = rows.filter { $0[0] == "P" }
        XCTAssertEqual(presets.count, ProviderPresets.all.count)
        for (row, preset) in zip(presets, ProviderPresets.all) {
            XCTAssertEqual(row[1], preset.id)
            XCTAssertEqual(row[2], preset.title)
            XCTAssertEqual(row[3], preset.group.rawValue)
            XCTAssertEqual(row[4], preset.wire == .anthropic ? "anthropic" : "openai")
            XCTAssertEqual(row[5] == "-" ? "" : row[5], preset.defaultBaseUrl)
            XCTAssertEqual(row[6] == "true", preset.keyRequired)
            XCTAssertEqual(row[7] == "true", preset.supportsEffort)
        }
        let efforts = rows.filter { $0[0] == "E" }
        XCTAssertFalse(efforts.isEmpty)
        for row in efforts {
            XCTAssertEqual(ProviderRules.parseEffort(row[1]), row[2] == "-" ? nil : row[2], "effort: \(row[1])")
        }
    }

    func testVideoClipDescriptionHidesTheData() {
        XCTAssertEqual(VideoClip(base64: "AAAA").description, "VideoClip(4 bytes b64)")
        XCTAssertFalse("\(VideoClip(base64: "SECRETDATA"))".contains("SECRETDATA"))
    }

    func testAnthropicRefusesVideo() throws {
        let spec = ProviderSpec(
            id: "a", wire: .anthropic, baseUrl: try XCTUnwrap(URL(string: "https://example.test/v1")), model: "m",
            keyHost: nil, supportsEffort: false)
        let request = ChatRequest(
            messages: [ChatMessage(role: .user, content: "see", videos: [VideoClip(base64: "AAAA")])])
        XCTAssertThrowsError(try AnthropicWire.body(spec, request)) {
            XCTAssertEqual($0 as? ProviderError, .mediaUnsupported(media: "video", provider: "a"))
        }
    }

    func testAnthropicStreamGivesThinkingTextUsageAndDone() throws {
        let wire = AnthropicWire()
        let events = [
            #"{"type":"message_start","message":{"usage":{"input_tokens":12}}}"#,
            #"{"type":"content_block_start","content_block":{"type":"thinking"}}"#,
            #"{"type":"content_block_delta","delta":{"type":"thinking_delta","thinking":"hm"}}"#,
            #"{"type":"content_block_stop"}"#,
            #"{"type":"content_block_delta","delta":{"type":"text_delta","text":"Hi"}}"#,
            #"{"type":"message_delta","usage":{"output_tokens":3}}"#,
            #"{"type":"message_stop"}"#,
        ]
        let deltas = try events.flatMap { try wire.handle(SseEvent(event: nil, data: $0)) }
        XCTAssertEqual(deltas, [.thinking, .text("Hi"), .done(ProviderUsage(promptTokens: 12, completionTokens: 3))])
        XCTAssertThrowsError(
            try wire.handle(SseEvent(event: "error", data: #"{"type":"error","error":{"type":"overloaded_error"}}"#))
        ) { XCTAssertEqual($0 as? ProviderError, .status(529)) }
    }

    func testOpenAiStreamGivesThinkingTextUsageAndDone() throws {
        let wire = OpenAiWire()
        let events = [
            #"{"choices":[{"delta":{"reasoning_content":"hm"}}]}"#,
            #"{"choices":[{"delta":{"reasoning":"more"}}]}"#,
            #"{"choices":[{"delta":{"content":"Hi"}}]}"#,
            #"{"choices":[],"usage":{"prompt_tokens":5,"completion_tokens":2}}"#,
            "[DONE]",
        ]
        let deltas = try events.flatMap { try wire.handle(SseEvent(event: nil, data: $0)) }
        XCTAssertEqual(deltas, [.thinking, .text("Hi"), .done(ProviderUsage(promptTokens: 5, completionTokens: 2))])
        XCTAssertThrowsError(try wire.handle(SseEvent(event: nil, data: "not json")))
    }
}
