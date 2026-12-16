import Foundation

/// Turns the server-sent events of one wire into deltas. One instance per stream.
protocol WireStream: AnyObject {
    /// The decode error when the body ends before the wire's final event.
    var endedEarly: String { get }
    /// The deltas of `sse`. A `.done` ends the stream; an error event throws `ProviderError`.
    func handle(_ sse: SseEvent) throws -> [ProviderDelta]
}

/// Shared pieces of the two wires.
enum WireCommon {
    /// The default system prompt of both wires.
    static let systemPrompt = "Answer directly and briefly. Markdown is allowed."

    /// `baseUrl` without its trailing slashes, then `/` and `path`.
    static func join(_ baseUrl: URL, _ path: String) throws -> URL {
        var base = baseUrl.absoluteString
        while base.hasSuffix("/") {
            base.removeLast()
        }
        guard let url = URL(string: "\(base)/\(path)") else { throw ProviderError.decode("invalid base url") }
        return url
    }

    /// The JSON object of an event's data; throws a decode error when it is not one.
    static func object(_ data: String) throws -> [String: Any] {
        guard let root = CaptureJSON.object(Data(data.utf8)) else { throw ProviderError.decode("event json") }
        return root
    }

    /// The token count `value` clamped to `UInt32`; `nil` when it is not a whole non-negative number.
    static func count(_ value: Any?) -> UInt32? {
        guard let number = value as? NSNumber, CFGetTypeID(number) != CFBooleanGetTypeID(),
            !CFNumberIsFloatType(number as CFNumber), number.int64Value >= 0
        else { return nil }
        return UInt32(clamping: number.int64Value)
    }

    /// The non-empty string `value`, or `nil`.
    static func text(_ value: Any?) -> String? {
        (value as? String).flatMap { $0.isEmpty ? nil : $0 }
    }
}

/// The Anthropic Messages wire (`crates/providers/src/anthropic.rs`): never `temperature`, `top_p`, `top_k` or an
/// assistant prefill; effort only as `output_config.effort`; `thinking` never sent.
final class AnthropicWire: WireStream {
    /// The `anthropic-version` header value.
    static let version = "2023-06-01"

    private var usage = ProviderUsage()
    private var thinking = false

    let endedEarly = "stream ended without message_stop"

    /// The streamed `/v1/messages` body, pinned by `vectors/wire.txt`. Throws a decode error when the last message
    /// is not the user's.
    static func body(_ spec: ProviderSpec, _ request: ChatRequest) throws -> JSONValue {
        guard let last = request.messages.last, last.role == .user else {
            throw ProviderError.decode("last message must be from the user")
        }
        if request.messages.contains(where: { !$0.videos.isEmpty }) {
            throw ProviderError.mediaUnsupported(media: "video", provider: spec.id)
        }
        let messages: [JSONValue] = request.messages.compactMap { message in
            switch message.role {
            case .system: return nil
            case .user: return .object(["role": .string("user"), "content": userContent(message)])
            case .assistant: return .object(["role": .string("assistant"), "content": .string(message.content)])
            }
        }
        var body: [String: JSONValue] = [
            "model": .string(spec.model),
            "max_tokens": .number(Double(request.maxTokens)),
            "system": .string(request.system ?? WireCommon.systemPrompt),
            "messages": .array(messages),
            "stream": .bool(true),
        ]
        if spec.supportsEffort, let level = request.effort {
            body["output_config"] = .object(["effort": .string(level)])
        }
        return .object(body)
    }

    /// A user turn: the plain string, or image blocks then the text block.
    private static func userContent(_ message: ChatMessage) -> JSONValue {
        guard !message.images.isEmpty else { return .string(message.content) }
        let images: [JSONValue] = message.images.map { image in
            .object([
                "type": .string("image"),
                "source": .object([
                    "type": .string("base64"), "media_type": .string("image/png"), "data": .string(image.base64),
                ]),
            ])
        }
        return .array(images + [.object(["type": .string("text"), "text": .string(message.content)])])
    }

    func handle(_ sse: SseEvent) throws -> [ProviderDelta] {
        let root = try WireCommon.object(sse.data)
        var output: [ProviderDelta] = []
        switch root["type"] as? String {
        case "message_start":
            readUsage((root["message"] as? [String: Any])?["usage"])
        case "content_block_start":
            if ((root["content_block"] as? [String: Any])?["type"] as? String) == "thinking" {
                markThinking(&output)
            }
        case "content_block_delta":
            let delta = root["delta"] as? [String: Any]
            switch delta?["type"] as? String {
            case "text_delta":
                if let text = WireCommon.text(delta?["text"]) {
                    output.append(.text(text))
                }
            case "thinking_delta":
                markThinking(&output)
            default:
                break
            }
        case "content_block_stop":
            thinking = false
        case "message_delta":
            readUsage(root["usage"])
        case "message_stop":
            output.append(.done(usage))
        case "error":
            // The HTTP status the same condition would carry; the message is never kept.
            switch (root["error"] as? [String: Any])?["type"] as? String {
            case "overloaded_error": throw ProviderError.status(529)
            case "api_error": throw ProviderError.status(500)
            case "rate_limit_error": throw ProviderError.status(429)
            default: throw ProviderError.decode("stream error event")
            }
        default:
            break
        }
        return output
    }

    private func readUsage(_ node: Any?) {
        let fields = node as? [String: Any]
        usage.promptTokens = WireCommon.count(fields?["input_tokens"]) ?? usage.promptTokens
        usage.completionTokens = WireCommon.count(fields?["output_tokens"]) ?? usage.completionTokens
    }

    private func markThinking(_ output: inout [ProviderDelta]) {
        if !thinking {
            thinking = true
            output.append(.thinking)
        }
    }
}

/// The OpenAI-compatible chat completions wire (`crates/providers/src/openai_compat.rs`).
final class OpenAiWire: WireStream {
    private var usage = ProviderUsage()
    private var thinking = false

    let endedEarly = "stream ended without [DONE]"

    /// The streamed `/chat/completions` body, pinned by `vectors/wire.txt`.
    static func body(_ spec: ProviderSpec, _ request: ChatRequest) -> JSONValue {
        let system = JSONValue.object([
            "role": .string("system"), "content": .string(request.system ?? WireCommon.systemPrompt),
        ])
        let turns: [JSONValue] = request.messages.map { message in
            .object(["role": .string(roleName(message.role)), "content": content(message)])
        }
        var body: [String: JSONValue] = [
            "model": .string(spec.model),
            "messages": .array([system] + turns),
            "stream": .bool(true),
            "max_tokens": .number(Double(request.maxTokens)),
        ]
        if spec.supportsEffort, let level = request.effort {
            body["reasoning_effort"] = .string(level)
        }
        return .object(body)
    }

    private static func roleName(_ role: ChatRole) -> String {
        switch role {
        case .system: return "system"
        case .user: return "user"
        case .assistant: return "assistant"
        }
    }

    /// A turn: the plain string, or the text part, then one `image_url` part per image, then one `video_url` part per
    /// clip.
    private static func content(_ message: ChatMessage) -> JSONValue {
        guard !message.images.isEmpty || !message.videos.isEmpty else { return .string(message.content) }
        let images: [JSONValue] = message.images.map { image in
            .object([
                "type": .string("image_url"),
                "image_url": .object(["url": .string("data:image/png;base64,\(image.base64)")]),
            ])
        }
        let videos: [JSONValue] = message.videos.map { clip in
            .object([
                "type": .string("video_url"),
                "video_url": .object(["url": .string("data:video/mp4;base64,\(clip.base64)")]),
            ])
        }
        return .array([.object(["type": .string("text"), "text": .string(message.content)])] + images + videos)
    }

    func handle(_ sse: SseEvent) throws -> [ProviderDelta] {
        if sse.data.trimmingCharacters(in: .whitespacesAndNewlines) == "[DONE]" {
            return [.done(usage)]
        }
        let root = try WireCommon.object(sse.data)
        var output: [ProviderDelta] = []
        if let reported = root["usage"] as? [String: Any] {
            // As serde's Usage: a missing count is 0, and a count that is not a number drops the whole object.
            let prompt = reported["prompt_tokens"]
            let completion = reported["completion_tokens"]
            if (prompt == nil || WireCommon.count(prompt) != nil)
                && (completion == nil || WireCommon.count(completion) != nil)
            {
                usage = ProviderUsage(
                    promptTokens: WireCommon.count(prompt) ?? 0, completionTokens: WireCommon.count(completion) ?? 0)
            }
        }
        let delta = ((root["choices"] as? [Any])?.first as? [String: Any])?["delta"] as? [String: Any]
        let reasoning = ["reasoning_content", "reasoning"].contains { WireCommon.text(delta?[$0]) != nil }
        if reasoning && !thinking {
            thinking = true
            output.append(.thinking)
        }
        if let text = WireCommon.text(delta?["content"]) {
            thinking = false
            output.append(.text(text))
        }
        return output
    }
}
