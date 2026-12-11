import Foundation

/// Chat role (`Role` in `crates/providers/src/types.rs`).
public enum ChatRole: Equatable, Sendable {
    /// System prompt.
    case system
    /// User turn.
    case user
    /// Assistant turn.
    case assistant
}

/// A base64-encoded PNG. Its description prints the length only, never the data.
public struct PngImage: Equatable, Sendable, CustomStringConvertible {
    /// The PNG, base64.
    public let base64: String

    /// An image from base64 text.
    public init(base64: String) {
        self.base64 = base64
    }

    public var description: String { "PngImage(\(base64.count) bytes b64)" }
}

/// One chat message.
public struct ChatMessage: Equatable, Sendable {
    /// Who said it.
    public var role: ChatRole
    /// Message text.
    public var content: String
    /// Screenshots attached to this turn.
    public var images: [PngImage]

    /// A message with these values.
    public init(role: ChatRole, content: String, images: [PngImage] = []) {
        self.role = role
        self.content = content
        self.images = images
    }
}

/// A completion request.
public struct ChatRequest: Equatable, Sendable {
    /// Conversation so far (no system prompt; the wire adds it).
    public var messages: [ChatMessage]
    /// Reasoning effort; `nil` is auto and the parameter is omitted.
    public var effort: String?
    /// Output token cap.
    public var maxTokens: Int
    /// System prompt; `nil` is the default prompt.
    public var system: String?

    /// A request with these values.
    public init(messages: [ChatMessage], effort: String? = nil, maxTokens: Int = 1024, system: String? = nil) {
        self.messages = messages
        self.effort = effort
        self.maxTokens = maxTokens
        self.system = system
    }
}

/// Wire protocol spoken by a provider.
public enum WireKind: Equatable, Sendable {
    /// OpenAI chat completions.
    case openAi
    /// Anthropic messages.
    case anthropic
}

/// What one provider client is built from (`ProviderConfig` in `types.rs`).
public struct ProviderSpec: Equatable, Sendable {
    /// Stable id.
    public var id: String
    /// Wire protocol.
    public var wire: WireKind
    /// API base, for example `https://api.openai.com/v1`.
    public var baseUrl: URL
    /// Model name.
    public var model: String
    /// Host the key was entered for; `nil` when the provider has no key.
    public var keyHost: String?
    /// Whether an effort level may be sent.
    public var supportsEffort: Bool

    /// A spec with these values.
    public init(id: String, wire: WireKind, baseUrl: URL, model: String, keyHost: String?, supportsEffort: Bool) {
        self.id = id
        self.wire = wire
        self.baseUrl = baseUrl
        self.model = model
        self.keyHost = keyHost
        self.supportsEffort = supportsEffort
    }
}

/// Token usage reported at the end of a stream.
public struct ProviderUsage: Equatable, Sendable {
    /// Prompt tokens.
    public var promptTokens: UInt32 = 0
    /// Completion tokens.
    public var completionTokens: UInt32 = 0
}

/// One streamed item (`Delta` in `types.rs`).
public enum ProviderDelta: Equatable, Sendable {
    /// Answer text.
    case text(String)
    /// The model is reasoning (a marker, no text).
    case thinking
    /// The stream finished.
    case done(ProviderUsage)
}

/// Effort levels and the vision heuristic of `types.rs`.
public enum ProviderRules {
    /// Effort levels a request may carry, low to max.
    public static let effortLevels = ["low", "medium", "high", "xhigh", "max"]

    /// Model-name fragments (lowercase) of OpenAI-compatible models known to accept images.
    private static let visionModels = [
        "gpt-4o", "gpt-4.1", "gpt-5", "o3", "o4", "vision", "-vl", "llava", "gemma3", "pixtral", "minicpm-v",
        "claude", "gemini",
    ]

    /// The level for a stored effort value: the old `think` is `high`; `fast`, `auto`, empty and unknown values are
    /// `nil` (the parameter is omitted).
    public static func parseEffort(_ raw: String) -> String? {
        let trimmed = raw.trimmingCharacters(in: .whitespaces)
        return trimmed == "think" ? "high" : effortLevels.first { $0 == trimmed }
    }

    /// Whether `model` on `wire` is expected to accept images (a name heuristic, as on Windows).
    public static func supportsVision(_ wire: WireKind, _ model: String) -> Bool {
        let lower = model.lowercased()
        return wire == .anthropic || visionModels.contains { lower.contains($0) }
    }
}
