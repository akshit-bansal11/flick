import Foundation

/// Translate (`?=`, `crates/features/src/translate.rs`): typed text goes to the user's AI providers on Enter and
/// comes back as a natural and a literal translation. The feature holds no rows; it only gates `TranslateText.run`,
/// which the bar calls only while the registry lists it as running. Nothing runs while it is on, so off holds
/// nothing either.
public final class TranslateFeature: Feature {
    /// The gate.
    public init() {}

    /// `translate`.
    public let id = "translate"
    /// Name on the Features page.
    public let title = "Translate"
    /// Version tag.
    public let versionTag = "v0.0.1"
    /// One line for the Features page.
    public let summary =
        "Type `?=` and some text, then press Enter to translate it with your AI provider. Nothing is sent while you "
        + "type."
    /// On by default, as on Windows: nothing is sent until the user adds a provider and presses Enter.
    public let defaultEnabled = true
    /// No rows.
    public let modes: [SearchMode] = []
    /// No options; the target language is Snip's.
    public let settingsSchema = SettingsSchema()

    public func start(_ ctx: FeatureCtx) throws {}

    public func stop() {}

    public func query(_ input: Input) -> [Item] { [] }

    public func execute(_ item: Item, _ action: Action) async throws -> Outcome {
        throw FeatureError.other("unsupported action")
    }
}

/// The `translate_text` command of the Windows shell: checks the typed text, then sends it through the provider
/// hub with Snip's prompt and parser. The text is never logged and secret-looking text never reaches the hub.
public enum TranslateText {
    /// Longest text sent, in characters.
    public static let maxChars = 4000
    /// Shown before the first Enter.
    public static let hint = "Press Enter to translate. Nothing is sent while you type."

    public static let empty = SnipError(code: "empty", message: "Type some text to translate.")
    public static let tooLong = SnipError(
        code: "too_long", message: "The text is longer than 4,000 characters. Translate a shorter part.")
    public static let secretBlocked = SnipError(
        code: "secret_blocked", message: "The text looks like a secret or API key, so it was not sent.")
    public static let modeDisabled = SnipError(
        code: "mode_disabled", message: "Translate is off. Turn it on in Settings, Prefixes.")
    public static let offline = SnipError(code: "offline", message: "You're offline. The text was not sent.")

    /// The trimmed text, or why it must not be sent. Runs before any provider is looked at.
    public static func checked(_ text: String) -> Result<String, SnipError> {
        let trimmed = text.trimmingCharacters(in: .whitespacesAndNewlines)
        if trimmed.isEmpty {
            return .failure(empty)
        }
        if trimmed.unicodeScalars.count > maxChars {
            return .failure(tooLong)
        }
        if SecretDetector.looksSecret(trimmed) != nil {
            return .failure(secretBlocked)
        }
        return .success(trimmed)
    }

    /// Translates `text` into `target`: the text check, then the gate, then the hub (`no_provider` when it has no
    /// provider). Snip's offline copy talks about the snip; this one is about typed text. Stopped when the calling
    /// task is cancelled (`cancelled`).
    public static func run(
        _ text: String, running: Bool, target: String, hub: ProviderHub, route: ModelRoute = .unrouted
    ) async -> Result<SnipTranslated, SnipError> {
        let sent: String
        switch checked(text) {
        case .success(let trimmed): sent = trimmed
        case .failure(let error): return .failure(error)
        }
        guard running else { return .failure(modeDisabled) }
        if hub.isEmpty {
            return .failure(.noProvider)
        }
        let events = Locked<[HubEvent]>([])
        await route.ask(hub, SnipTranslate.request(ocr: sent, image: nil, lang: target)) { event in
            events.withLock { $0.append(event) }
        }
        let result = SnipTranslate.finish(events.withLock { $0 }, source: sent, target: target, textOnly: false)
        return result.mapError { $0.code == "offline" ? offline : $0 }
    }
}
