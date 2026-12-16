import Foundation

/// Where a preset runs.
public enum ProviderGroup: String, Equatable, Sendable {
    /// A server on this machine.
    case local = "Local"
    /// A free hosted gateway.
    case freeGateway = "FreeGateway"
    /// A vendor API the user brings a key for.
    case ownKey = "OwnKey"
}

/// One built-in provider preset (`Preset` in `crates/providers/src/presets.rs`). None is enabled by default
/// (ADR-006).
public struct ProviderPreset: Equatable, Sendable {
    /// Stable id, also the config table name.
    public let id: String
    /// Display title.
    public let title: String
    /// Group in the picker.
    public let group: ProviderGroup
    /// Wire protocol.
    public let wire: WireKind
    /// Default base URL; empty for custom.
    public let defaultBaseUrl: String
    /// Whether a key is required.
    public let keyRequired: Bool
    /// Whether an effort level may be sent.
    public let supportsEffort: Bool
}

/// The preset table, pinned by `vectors/presets.txt`.
public enum ProviderPresets {
    /// All presets, in display and default fallback order.
    public static let all: [ProviderPreset] = [
        ProviderPreset(
            id: "ollama", title: "Ollama", group: .local, wire: .openAi, defaultBaseUrl: "http://localhost:11434/v1",
            keyRequired: false, supportsEffort: false),
        ProviderPreset(
            id: "lmstudio", title: "LM Studio", group: .local, wire: .openAi,
            defaultBaseUrl: "http://localhost:1234/v1", keyRequired: false, supportsEffort: false),
        ProviderPreset(
            id: "llamacpp", title: "llama.cpp", group: .local, wire: .openAi,
            defaultBaseUrl: "http://localhost:8080/v1", keyRequired: false, supportsEffort: false),
        ProviderPreset(
            id: "omniroute", title: "OmniRoute", group: .freeGateway, wire: .openAi,
            defaultBaseUrl: "http://localhost:20128/v1", keyRequired: false, supportsEffort: false),
        ProviderPreset(
            id: "openrouter", title: "OpenRouter", group: .freeGateway, wire: .openAi,
            defaultBaseUrl: "https://openrouter.ai/api/v1", keyRequired: true, supportsEffort: false),
        ProviderPreset(
            id: "anthropic", title: "Anthropic", group: .ownKey, wire: .anthropic,
            defaultBaseUrl: "https://api.anthropic.com", keyRequired: true, supportsEffort: true),
        ProviderPreset(
            id: "openai", title: "OpenAI", group: .ownKey, wire: .openAi, defaultBaseUrl: "https://api.openai.com/v1",
            keyRequired: true, supportsEffort: true),
        ProviderPreset(
            id: "gemini", title: "Gemini", group: .ownKey, wire: .openAi,
            defaultBaseUrl: "https://generativelanguage.googleapis.com/v1beta/openai", keyRequired: true,
            supportsEffort: true),
        ProviderPreset(
            id: "groq", title: "Groq", group: .ownKey, wire: .openAi,
            defaultBaseUrl: "https://api.groq.com/openai/v1", keyRequired: true, supportsEffort: true),
        ProviderPreset(
            id: "custom", title: "Custom", group: .ownKey, wire: .openAi, defaultBaseUrl: "", keyRequired: false,
            supportsEffort: false),
    ]

    /// The preset `id`, or `nil`.
    public static func find(_ id: String) -> ProviderPreset? {
        all.first { $0.id == id }
    }
}
