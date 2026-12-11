import Foundation

/// Text captured by Explain this, shown in Ask before anything is sent (`Captured` in
/// `crates/features/src/explain.rs`).
public struct ExplainCapture: Equatable, Sendable {
    /// The text the user sees, at most `ExplainFeature.previewChars` characters; empty when blocked. It is also what
    /// Enter sends.
    public let preview: String
    /// Length of the whole selection in characters.
    public let length: Int
    /// Name of the app the text came from; empty when unknown.
    public let sourceApp: String
    /// True when the text must not be sent.
    public let blocked: Bool
    /// Why it is blocked.
    public let reason: String?
}

/// Explain this (`explain.rs`): a second hotkey reads the selected text and opens Ask with it attached. The feature
/// holds no rows; it gates the hotkey (the shell acts on it only while this runs) and analyses the capture so it is
/// shown before anything is sent. Secret-looking text is blocked and never put in the preview.
public final class ExplainFeature: Feature {
    /// Characters of the captured text shown in the preview (and sent, if the user presses Enter).
    public static let previewChars = 2000
    /// The blocked text's reason, as on Windows.
    public static let secretReason = "The text looks like a secret or API key, so it was not captured."

    public let id = "explain"
    public let title = "Explain this"
    public let versionTag = "v0.0.1"
    public let summary = "A second hotkey sends the selected text to Ask (`?`). You see it before anything is sent."
    public let defaultEnabled = true
    public let modes: [SearchMode] = []
    public let settingsSchema = SettingsSchema(fields: [])

    /// The feature; it holds nothing.
    public init() {}

    /// The capture to show for `text` (`nil` when nothing was selected). The secret check runs on the whole
    /// selection. Lengths count Unicode scalars, as Rust counts `char`s.
    public static func analyze(_ text: String?, sourceApp: String) -> ExplainCapture {
        let scalars = (text ?? "").unicodeScalars
        let secret = SecretDetector.looksSecret(text ?? "") != nil
        let preview = secret ? "" : String(String.UnicodeScalarView(scalars.prefix(previewChars)))
        let reason = secret ? secretReason : nil
        return ExplainCapture(
            preview: preview, length: scalars.count, sourceApp: sourceApp, blocked: secret, reason: reason)
    }

    public func start(_ ctx: FeatureCtx) throws {}

    public func stop() {}

    public func query(_ input: Input) -> [Item] { [] }

    public func execute(_ item: Item, _ action: Action) async throws -> Outcome {
        throw FeatureError.other("unsupported action")
    }
}
