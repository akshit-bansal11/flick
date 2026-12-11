import Foundation

/// What a snip does once the area is chosen (`SnipMode` of `crates/features/src/snip.rs`), in tab order.
public enum SnipMode: String, CaseIterable, Equatable, Sendable {
    /// Read the text and copy it.
    case copy
    /// Translate the text with a provider.
    case translate
    /// Attach the snip to an Ask question.
    case ask
    /// Pick a pixel's colour.
    case colour
    /// Copy the image only.
    case image

    /// Name of the mode's hotkey in Settings and in clash messages.
    public var label: String {
        switch self {
        case .copy: return "Copy text"
        case .translate: return "Translate"
        case .ask: return "Ask about this snip"
        case .colour: return "Pick colour"
        case .image: return "Snip an image"
        }
    }

    /// Name of the mode on the overlay (`MODE_LABEL` of `apps/desktop/src/snip/types.ts`).
    public var overlayLabel: String {
        switch self {
        case .ask: return "Ask about this"
        case .image: return "Copy image"
        default: return label
        }
    }

    /// The mode after this one in tab order, or before it with `back`, wrapping.
    public func cycled(back: Bool) -> SnipMode {
        let all = SnipMode.allCases
        let at = all.firstIndex(of: self) ?? 0
        return all[(at + (back ? all.count - 1 : 1)) % all.count]
    }
}

/// `[features.snip]` with defaults filled in (`SnipOptions` of snip.rs). Hotkey strings are canonical, as on Windows:
/// Ctrl is Control and Alt is Option.
public struct SnipOptions: Sendable {
    /// Target languages offered for Translate.
    public static let languages = [
        "Arabic", "Bengali", "Bulgarian", "Catalan", "Chinese (Simplified)", "Chinese (Traditional)", "Croatian",
        "Czech", "Danish", "Dutch", "English", "Filipino", "Finnish", "French", "German", "Greek", "Gujarati",
        "Hebrew", "Hindi", "Hungarian", "Indonesian", "Italian", "Japanese", "Kannada", "Korean", "Malay",
        "Malayalam", "Marathi", "Norwegian", "Persian", "Polish", "Portuguese (Brazil)", "Portuguese (Portugal)",
        "Punjabi", "Romanian", "Russian", "Serbian", "Slovak", "Spanish", "Swahili", "Swedish", "Tamil", "Telugu",
        "Thai", "Turkish", "Ukrainian", "Urdu", "Vietnamese",
    ]
    /// (key, mode, default) of the four hotkey fields.
    static let hotkeyFields: [(String, SnipMode, String)] = [
        ("copy_hotkey", .copy, "Ctrl+Alt+C"), ("translate_hotkey", .translate, "Ctrl+Alt+T"),
        ("ask_hotkey", .ask, "Ctrl+Alt+A"), ("colour_hotkey", .colour, ""),
    ]
    static let defaultLanguage = "English"

    /// Each hotkey with its mode, empty ones included, in field order.
    public var hotkeys: [(mode: SnipMode, accelerator: String)]
    /// One of `languages`.
    public var targetLanguage: String
    /// Send OCR text instead of the image.
    public var textOnly: Bool

    /// The options in a `[features.snip]` table; missing or mistyped keys get defaults.
    public init(_ table: TomlTable = TomlTable()) {
        hotkeys = SnipOptions.hotkeyFields.map { key, mode, fallback in
            (mode: mode, accelerator: table[key]?.string ?? fallback)
        }
        targetLanguage = table["target_language"]?.string ?? SnipOptions.defaultLanguage
        textOnly = table["text_only"]?.bool ?? false
    }
}

/// What a card's fix button does (`FixKind` of `apps/desktop/src/snip/copy.ts`).
public enum SnipFix: String, Equatable, Sendable {
    /// Send again without the protected-video and secret-unchecked stops.
    case force
    /// Send again.
    case retry
    /// Back to selecting.
    case again
    /// Open Settings at Providers.
    case provider

    /// The button's label.
    public var label: String {
        switch self {
        case .force: return "Send anyway"
        case .retry: return "Try again"
        case .again: return "Snip again"
        case .provider: return "Set up a provider"
        }
    }
}

/// Why a snip did not finish: a code and the copy the card shows (what happened, then what to do). Messages never
/// carry screen content.
public struct SnipError: Error, Equatable, Sendable, CustomStringConvertible {
    /// Stable code, such as `no_text`.
    public let code: String
    /// The card's text.
    public let message: String

    /// An error with this code and text.
    public init(code: String, message: String) {
        self.code = code
        self.message = message
    }

    public var description: String { message }

    /// The card's button for this error, if any.
    public var fix: SnipFix? {
        switch code {
        case "no_text", "secret_blocked": return .again
        case "protected", "unchecked": return .force
        case "no_provider": return .provider
        case "offline": return .retry
        default: return nil
        }
    }

    /// Screen Recording is off. Mac wording: the Windows text names Windows settings.
    public static let permission = SnipError(
        code: "permission",
        message: "Screen Recording is off for \(Brand.displayName), so the screen was not captured. Turn it on in "
            + "System Settings > Privacy & Security > Screen Recording, then snip again.")
    public static let noText = SnipError(
        code: "no_text", message: "No text found in this area. Try a larger area or higher zoom.")
    public static let protectedVideo = SnipError(
        code: "protected",
        message: "This area captured as black, which protected video does. Pause it or use a screenshot.")
    public static let noProvider = SnipError(
        code: "no_provider",
        message: "Translate needs an AI provider. \(Brand.displayName) sends nothing until you add one.")
    public static let offline = SnipError(
        code: "offline", message: "You're offline. The snip was not sent. Copy text still works offline.")
    public static let secretBlocked = SnipError(
        code: "secret_blocked", message: "This text looks like a secret, so it was not sent. Snip a different area.")
    public static let unchecked = SnipError(
        code: "unchecked",
        message: "The text in this area could not be read, so it was not checked for secrets. Send it only if it "
            + "holds none.")
    public static let modeDisabled = SnipError(
        code: "mode_disabled",
        message: "Ask is off, so the snip was not attached. Turn on Ask in Settings, Prefixes, then snip again.")
    public static let ocrFailed = SnipError(
        code: "ocr", message: "Text recognition failed on this area. Try a larger area or higher zoom.")
    public static let noSelection = SnipError(code: "no_selection", message: "Select a larger area, then try again.")
    public static let cancelled = SnipError(code: "cancelled", message: "The translation was stopped.")
    public static let noCapture = SnipError(code: "no_capture", message: "The snip was closed. Snip again.")

    /// The screen could not be captured for a reason other than permission.
    public static func capture(_ why: String) -> SnipError {
        SnipError(code: "capture", message: "Could not capture the screen: \(why)")
    }

    /// The PNG could not be written.
    public static func save(_ why: String) -> SnipError {
        SnipError(code: "save", message: "Could not save the PNG: \(why)")
    }

    /// A hub failure as `no_provider`, `offline` or `provider` (`hub_error`): `all_failed` reports the last
    /// provider's reason instead of the generic "every provider failed".
    public static func hub(code: String, message: String, lastReason: String?) -> SnipError {
        if code == "no_provider" {
            return .noProvider
        }
        let why = code == "all_failed" ? lastReason ?? message : message
        return why.hasPrefix("network error") ? .offline : SnipError(code: "provider", message: why)
    }
}

/// Starts a snip in the shell: captures the display under the pointer and opens the overlay.
public protocol SnipStarter: Sendable {
    /// Starts a snip in `mode`.
    func start(_ mode: SnipMode) async
}

/// Snip (`crates/features/src/snip.rs`): hotkeys that copy text from the screen, translate it, ask about it or pick
/// a colour, and the matching Commands rows. The feature gates the hotkeys (the shell acts on them only while it
/// runs); capture, the overlay and the pasteboard live in the shell. Copy text is offline; Translate and Ask send
/// nothing without a provider.
public final class SnipFeature: Feature {
    /// Every mode with its row title and lowercase keywords, in row order.
    static let rows: [(SnipMode, String, [String])] = [
        (.copy, "Copy text from the screen", ["copy text", "snip", "ocr", "text", "screenshot"]),
        (.translate, "Translate the screen", ["translate", "snip", "ocr"]),
        (.ask, "Ask about the screen", ["ask about", "snip", "screenshot"]),
        (.colour, "Pick a colour", ["pick a color", "colour", "color", "eyedropper"]),
        (.image, "Snip an image", ["snip", "screenshot", "image"]),
    ]

    private let starter: SnipStarter

    public let id = "snip"
    public let title = "Snip"
    public let versionTag = "v0.0.1"
    public let summary = """
        Hotkeys that copy text from the screen, translate it, ask about it or pick a colour. Copy text works \
        offline.
        """
    public let defaultEnabled = true
    public let modes: [SearchMode] = [.command]

    /// The feature, starting snips through `starter`.
    public init(starter: SnipStarter) {
        self.starter = starter
    }

    public var settingsSchema: SettingsSchema {
        var fields = SnipOptions.hotkeyFields.map { key, mode, fallback in
            Field(
                key: key, label: mode.label, help: "Empty means no hotkey; the Commands row still works.",
                kind: .text(placeholder: "Ctrl+Alt+Key"), defaultValue: .string(fallback))
        }
        fields.append(
            Field(
                key: "target_language", label: "Translate into", kind: .select(options: SnipOptions.languages),
                defaultValue: .string(SnipOptions.defaultLanguage)))
        fields.append(
            Field(
                key: "text_only", label: "Send as text only",
                help: "OCR text is sent instead of the image. Faster, cheaper, loses layout.", kind: .bool,
                defaultValue: .bool(false)))
        return SettingsSchema(fields: fields)
    }

    public func start(_ ctx: FeatureCtx) throws {}

    public func stop() {}

    public func query(_ input: Input) -> [Item] {
        guard !input.text.trimmingCharacters(in: .whitespaces).isEmpty else { return [] }
        return SnipFeature.rows.compactMap { mode, title, keywords in
            let score = ([title] + keywords).compactMap { KeywordMatch.score(input.text, $0) }.max() ?? 0
            guard score > 0 else { return nil }
            return Item(
                id: "snip:\(mode.rawValue)", kind: .command, title: title, subtitle: "Snip", score: score,
                source: id, actions: [.primary], payload: .object(["mode": .string(mode.rawValue)]))
        }
    }

    public func execute(_ item: Item, _ action: Action) async throws -> Outcome {
        guard action.kind == .primary, let mode = item.payload.string("mode").flatMap(SnipMode.init(rawValue:))
        else { throw FeatureError.other("unsupported action") }
        await starter.start(mode)
        return .hideLauncher
    }
}
