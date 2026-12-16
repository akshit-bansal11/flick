import Foundation

/// A Snip function: what happens once the area is chosen (`SnipFn` of `crates/features/src/snip.rs`), in row order.
public enum SnipFn: String, CaseIterable, Equatable, Sendable {
    /// Read the text and copy it.
    case text
    /// Copy the image and save it to the capture folder.
    case shot
    /// Copy a pixel's colour.
    case colour
    /// Record an area, a window or the screen as fragmented MP4.
    case record
    /// Read the text and send it with a prompt to the Snip text model.
    case aiText = "ai_text"
    /// Send the image with a prompt to the Snip image model.
    case aiShot = "ai_shot"
    /// Record as mp4 and send the finished recording with a prompt to the Snip video model.
    case aiVideo = "ai_video"

    /// Name of the function in Settings and in clash messages.
    public var label: String {
        switch self {
        case .text: return "Copy text"
        case .shot: return "Screenshot"
        case .colour: return "Copy colour"
        case .record: return "Record"
        case .aiText: return "Text to AI"
        case .aiShot: return "Screenshot to AI"
        case .aiVideo: return "Recording to AI"
        }
    }

    /// True for the functions that send to an AI provider; they are off until switched on.
    public var isAi: Bool {
        self == .aiText || self == .aiShot || self == .aiVideo
    }

    /// Its switch key, `<id>_enabled`.
    public var enabledKey: String { "\(rawValue)_enabled" }
    /// Its hotkey key, `<id>_hotkey`.
    public var hotkeyKey: String { "\(rawValue)_hotkey" }
    /// Its prompt key, `<id>_prompt`.
    public var promptKey: String { "\(rawValue)_prompt" }

    /// The default hotkey; Alt is Option on the Mac.
    public var defaultHotkey: String {
        switch self {
        case .text: return "Alt+Shift+T"
        case .shot: return "Alt+Shift+S"
        case .colour: return "Alt+Shift+C"
        case .record: return "Alt+Shift+R"
        case .aiText: return ""
        case .aiShot: return "Alt+Shift+A"
        case .aiVideo: return ""
        }
    }

    /// The prompt an AI function sends when its own is empty; `{language}` is the target language.
    public var defaultPrompt: String {
        switch self {
        case .aiText: return SnipOptions.defaultTextPrompt
        case .aiShot: return SnipOptions.defaultShotPrompt
        case .aiVideo: return SnipOptions.defaultVideoPrompt
        default: return ""
        }
    }
}

/// Which part of the screen a screenshot starts with (`Area` of snip.rs).
public enum SnipArea: String, CaseIterable, Equatable, Sendable {
    /// A dragged rectangle.
    case rectangle
    /// The window under the pointer.
    case window
    /// The whole display under the pointer, at once and without the overlay.
    case screen
}

/// `[features.snip]` with defaults filled in (`SnipOptions` of snip.rs). Hotkey strings are canonical, as on Windows:
/// Ctrl is Control and Alt is Option. Keys of functions this app does not have yet are left in the table untouched.
public struct SnipOptions: Equatable, Sendable {
    /// Target languages offered for Translate (`?=`) and the AI prompts' `{language}`.
    public static let languages = [
        "Arabic", "Bengali", "Bulgarian", "Catalan", "Chinese (Simplified)", "Chinese (Traditional)", "Croatian",
        "Czech", "Danish", "Dutch", "English", "Filipino", "Finnish", "French", "German", "Greek", "Gujarati",
        "Hebrew", "Hindi", "Hungarian", "Indonesian", "Italian", "Japanese", "Kannada", "Korean", "Malay",
        "Malayalam", "Marathi", "Norwegian", "Persian", "Polish", "Portuguese (Brazil)", "Portuguese (Portugal)",
        "Punjabi", "Romanian", "Russian", "Serbian", "Slovak", "Spanish", "Swahili", "Swedish", "Tamil", "Telugu",
        "Thai", "Turkish", "Ukrainian", "Urdu", "Vietnamese",
    ]
    /// Area option values, in Settings order.
    public static let areas = SnipArea.allCases.map(\.rawValue)
    /// Image formats a screenshot can be saved in; the first is the default. This Mac offers those ImageIO writes.
    public static let shotFormats = ["png", "jpg", "webp", "bmp"]
    /// Text formats Copy colour writes; the first is the default.
    public static let colourFormats = ["hex", "rgb", "oklch"]
    /// Sound choices a recording offers; the first is the default.
    public static let recordSounds = RecordSound.allCases.map(\.rawValue)
    /// Video formats this Mac can offer; the first is the default. `wmv` is never offered here.
    public static let recordFormats = RecordFormat.allCases.map(\.rawValue)
    /// Keys of the first Snip, ignored on load and dropped when Settings saves the table.
    public static let oldKeys = ["copy_hotkey", "translate_hotkey", "ask_hotkey", "text_only"]
    /// Text to AI's default prompt.
    public static let defaultTextPrompt =
        "Translate the following text into {language}. Reply with only the translation."
    /// Screenshot to AI's default prompt.
    public static let defaultShotPrompt =
        "Translate the text in this image into {language}. Reply with only the translation."
    /// Recording to AI's default prompt.
    public static let defaultVideoPrompt = "Describe this video."
    static let defaultLanguage = "English"
    static let defaultQuality = 90

    /// Copy text is on.
    public var textEnabled: Bool
    /// Copy text hotkey; empty = unbound.
    public var textHotkey: String
    /// Screenshot is on.
    public var shotEnabled: Bool
    /// Screenshot hotkey; empty = unbound.
    public var shotHotkey: String
    /// The area a screenshot starts with.
    public var shotArea: SnipArea
    /// One of `shotFormats`.
    public var shotFormat: String
    /// JPEG quality, 1 to 100.
    public var shotQuality: Int
    /// Copy colour is on.
    public var colourEnabled: Bool
    /// Copy colour hotkey; empty = unbound.
    public var colourHotkey: String
    /// One of `colourFormats`.
    public var colourFormat: String
    /// Record is on.
    public var recordEnabled: Bool
    /// Record hotkey; empty = unbound.
    public var recordHotkey: String
    /// The area a recording starts with.
    public var recordArea: SnipArea
    /// Which sound goes into a recording.
    public var recordSound: RecordSound
    /// One of `recordFormats`.
    public var recordFormat: String
    /// Text to AI is on.
    public var aiTextEnabled: Bool
    /// Text to AI hotkey; empty = unbound.
    public var aiTextHotkey: String
    /// Text to AI prompt; empty = the default.
    public var aiTextPrompt: String
    /// Screenshot to AI is on.
    public var aiShotEnabled: Bool
    /// Screenshot to AI hotkey; empty = unbound.
    public var aiShotHotkey: String
    /// Screenshot to AI prompt; empty = the default.
    public var aiShotPrompt: String
    /// The area Screenshot to AI starts with.
    public var aiShotArea: SnipArea
    /// Recording to AI is on.
    public var aiVideoEnabled: Bool
    /// Recording to AI hotkey; empty = unbound.
    public var aiVideoHotkey: String
    /// Recording to AI prompt; empty = the default.
    public var aiVideoPrompt: String
    /// The area Recording to AI starts with.
    public var aiVideoArea: SnipArea
    /// Capture folder; empty = `~/Pictures/<App>`.
    public var folder: String
    /// One of `languages` (any text is kept).
    public var targetLanguage: String

    /// The options in a `[features.snip]` table; missing, mistyped or unknown values get defaults.
    public init(_ table: TomlTable = TomlTable()) {
        let text = { (key: String, fallback: String) in table[key]?.string ?? fallback }
        let pick = { (key: String, allowed: [String]) in
            table[key]?.string.flatMap { allowed.contains($0) ? $0 : nil } ?? allowed[0]
        }
        let on = { (f: SnipFn) in table[f.enabledKey]?.bool ?? !f.isAi }
        let quality: Double?
        switch table["shot_quality"] {
        case .integer(let whole): quality = Double(whole)
        case .float(let real) where real.isFinite: quality = real
        default: quality = nil
        }
        textEnabled = on(.text)
        textHotkey = text(SnipFn.text.hotkeyKey, SnipFn.text.defaultHotkey)
        shotEnabled = on(.shot)
        shotHotkey = text(SnipFn.shot.hotkeyKey, SnipFn.shot.defaultHotkey)
        shotArea = table["shot_area"]?.string.flatMap(SnipArea.init(rawValue:)) ?? .rectangle
        shotFormat = pick("shot_format", SnipOptions.shotFormats)
        shotQuality = quality.map { Int(min(max($0.rounded(), 1), 100)) } ?? SnipOptions.defaultQuality
        colourEnabled = on(.colour)
        colourHotkey = text(SnipFn.colour.hotkeyKey, SnipFn.colour.defaultHotkey)
        colourFormat = pick("colour_format", SnipOptions.colourFormats)
        recordEnabled = on(.record)
        recordHotkey = text(SnipFn.record.hotkeyKey, SnipFn.record.defaultHotkey)
        recordArea = table["record_area"]?.string.flatMap(SnipArea.init(rawValue:)) ?? .rectangle
        recordSound = table["record_sound"]?.string.flatMap(RecordSound.init(rawValue:)) ?? .none
        recordFormat = pick("record_format", SnipOptions.recordFormats)
        aiTextEnabled = on(.aiText)
        aiTextHotkey = text(SnipFn.aiText.hotkeyKey, SnipFn.aiText.defaultHotkey)
        aiTextPrompt = text(SnipFn.aiText.promptKey, "")
        aiShotEnabled = on(.aiShot)
        aiShotHotkey = text(SnipFn.aiShot.hotkeyKey, SnipFn.aiShot.defaultHotkey)
        aiShotPrompt = text(SnipFn.aiShot.promptKey, "")
        aiShotArea = table["ai_shot_area"]?.string.flatMap(SnipArea.init(rawValue:)) ?? .rectangle
        aiVideoEnabled = on(.aiVideo)
        aiVideoHotkey = text(SnipFn.aiVideo.hotkeyKey, SnipFn.aiVideo.defaultHotkey)
        aiVideoPrompt = text(SnipFn.aiVideo.promptKey, "")
        aiVideoArea = table["ai_video_area"]?.string.flatMap(SnipArea.init(rawValue:)) ?? .rectangle
        folder = text("folder", "")
        targetLanguage = text("target_language", SnipOptions.defaultLanguage)
    }

    /// The options in `config`.
    public init(_ config: Config) {
        self.init(config.features["snip"] ?? TomlTable())
    }

    /// Whether `f` is switched on.
    public func enabled(_ f: SnipFn) -> Bool {
        switch f {
        case .text: return textEnabled
        case .shot: return shotEnabled
        case .colour: return colourEnabled
        case .record: return recordEnabled
        case .aiText: return aiTextEnabled
        case .aiShot: return aiShotEnabled
        case .aiVideo: return aiVideoEnabled
        }
    }

    /// `f`'s hotkey; empty = unbound.
    public func hotkey(_ f: SnipFn) -> String {
        switch f {
        case .text: return textHotkey
        case .shot: return shotHotkey
        case .colour: return colourHotkey
        case .record: return recordHotkey
        case .aiText: return aiTextHotkey
        case .aiShot: return aiShotHotkey
        case .aiVideo: return aiVideoHotkey
        }
    }

    /// The area `f` starts with.
    public func area(_ f: SnipFn) -> SnipArea {
        switch f {
        case .shot: return shotArea
        case .record: return recordArea
        case .aiShot: return aiShotArea
        case .aiVideo: return aiVideoArea
        default: return .rectangle
        }
    }

    /// The prompt `f` sends (`render_prompt`): `prompt`, or `f`'s default when it is empty or blank, with every
    /// `{language}` replaced by `language`. Pinned by the P rows of `vectors/snip.txt`.
    public static func renderPrompt(_ f: SnipFn, prompt: String, language: String) -> String {
        let trimmed = prompt.trimmingCharacters(in: .whitespacesAndNewlines)
        let template = trimmed.isEmpty ? f.defaultPrompt : trimmed
        return template.replacingOccurrences(of: "{language}", with: language)
    }

    /// The prompt AI function `f` sends, rendered with the target language.
    public func prompt(_ f: SnipFn) -> String {
        let raw: String
        switch f {
        case .aiText: raw = aiTextPrompt
        case .aiShot: raw = aiShotPrompt
        case .aiVideo: raw = aiVideoPrompt
        default: raw = ""
        }
        return SnipOptions.renderPrompt(f, prompt: raw, language: targetLanguage)
    }

    /// The hotkeys to bind, in row order: each function that is on and has one. A function that is off binds nothing.
    public var hotkeys: [(fn: SnipFn, accelerator: String)] {
        SnipFn.allCases.filter { enabled($0) && !hotkey($0).isEmpty }.map { (fn: $0, accelerator: hotkey($0)) }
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
    /// Open Settings at Providers to add one.
    case provider
    /// Open Settings at Providers, where the failing provider is.
    case providers
    /// Open Settings at Models.
    case models

    /// The button's label.
    public var label: String {
        switch self {
        case .force: return "Send anyway"
        case .retry: return "Try again"
        case .again: return "Snip again"
        case .provider: return "Set up a provider"
        case .providers: return "Open Providers"
        case .models: return "Open Models"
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
        case "provider": return .providers
        case "no_model": return .models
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
        message: "This needs an AI provider. \(Brand.displayName) sends nothing until you add one.")
    public static let offline = SnipError(
        code: "offline", message: "You're offline. The snip was not sent. Copy text still works offline.")
    public static let secretBlocked = SnipError(
        code: "secret_blocked", message: "This text looks like a secret, so it was not sent. Snip a different area.")
    public static let unchecked = SnipError(
        code: "unchecked",
        message: "The text in this area could not be read, so it was not checked for secrets. Send it only if it "
            + "holds none.")
    public static let ocrFailed = SnipError(
        code: "ocr", message: "Text recognition failed on this area. Try a larger area or higher zoom.")
    public static let noSelection = SnipError(code: "no_selection", message: "Select a larger area, then try again.")
    public static let cancelled = SnipError(code: "cancelled", message: "The translation was stopped.")
    public static let noCapture = SnipError(code: "no_capture", message: "The snip was closed. Snip again.")
    public static let copyFailed = SnipError(
        code: "copy_failed", message: "Could not copy the screenshot to the clipboard. Try again.")

    /// The screen could not be captured for a reason other than permission.
    public static func capture(_ why: String) -> SnipError {
        SnipError(code: "capture", message: "Could not capture the screen: \(why)")
    }

    /// The screenshot could not be written to the capture folder; it was already copied.
    public static func save(_ why: String) -> SnipError {
        SnipError(code: "save", message: "Could not save the screenshot: \(why). It is on the clipboard.")
    }

    /// The recording file could not be created in the capture folder.
    public static func saveRecording(_ why: String) -> SnipError {
        SnipError(code: "save", message: "Could not create the recording file: \(why)")
    }

    /// No model reads `what` (`images` or `video`) and none is picked, so an AI function sent nothing.
    public static func noModel(_ what: String) -> SnipError {
        SnipError(
            code: "no_model",
            message: "None of your models reads \(what). Add one in Settings > Providers or pick a model in "
                + "Settings > Models.")
    }

    /// The area could not be encoded as PNG before sending.
    public static func encode(_ why: String) -> SnipError {
        SnipError(code: "encode", message: "Could not encode the image: \(why)")
    }

    /// The recording exceeds the inline video request cap; the file stays saved at `path`.
    public static func tooLarge(_ path: String) -> SnipError {
        SnipError(
            code: "too_large",
            message: "The recording is larger than the \(SnipAIRequest.maxVideoBytes / 1_000_000) MB a video request "
                + "can carry, so it was not sent. It is saved at \(path).")
    }

    /// The saved recording could not be read from disk before sending.
    public static func read(_ why: String) -> SnipError {
        SnipError(code: "read", message: "Could not read the recording: \(why)")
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
    /// Starts function `fn`.
    func start(_ fn: SnipFn) async
}

/// Snip (`crates/features/src/snip.rs`): Copy text, Screenshot and Copy colour, each with its own switch and hotkey,
/// and a Commands row for each function that is on. The feature gates the hotkeys (the shell binds them only while
/// it runs); capture, the overlay, the pasteboard and the capture folder live in the shell. Everything here works
/// offline.
public final class SnipFeature: Feature {
    /// Every function with its row title and lowercase keywords, in row order.
    static let rows: [(SnipFn, String, [String])] = [
        (.text, "Copy text from the screen", ["copy text", "snip", "ocr", "text"]),
        (.shot, "Take a screenshot", ["screenshot", "snip", "image", "capture"]),
        (.colour, "Copy a colour", ["pick a color", "colour", "color", "eyedropper"]),
        (.record, "Record the screen", ["record", "screen recording", "video", "snip"]),
        (.aiText, "Text to AI", ["text to ai", "translate", "ai", "ocr"]),
        (.aiShot, "Screenshot to AI", ["screenshot to ai", "translate", "ai", "image"]),
        (.aiVideo, "Recording to AI", ["recording to ai", "video", "ai", "record"]),
    ]
    static let hotkeyHelp = "Empty means no hotkey; the Commands row still works."

    private let starter: SnipStarter
    private let config = Locked<ConfigBox?>(nil)

    public let id = "snip"
    public let title = "Snip"
    public let versionTag = "v0.0.1"
    public let summary =
        "Hotkeys that copy text, take a screenshot, copy a colour or record the screen, all offline. "
        + "Optional AI functions send text, images or video to your model."
    public let defaultEnabled = true
    public let modes: [SearchMode] = [.command]

    /// The feature, starting snips through `starter`.
    public init(starter: SnipStarter) {
        self.starter = starter
    }

    public var settingsSchema: SettingsSchema {
        let hotkey = { (f: SnipFn) in
            Field(
                key: f.hotkeyKey, label: "Hotkey", help: SnipFeature.hotkeyHelp,
                kind: .text(placeholder: "Alt+Shift+Key"), defaultValue: .string(f.defaultHotkey))
        }
        let toggle = { (f: SnipFn, help: String) in
            Field(key: f.enabledKey, label: f.label, help: help, kind: .bool, defaultValue: .bool(!f.isAi))
        }
        let prompt = { (f: SnipFn) in
            Field(
                key: f.promptKey, label: "Prompt",
                help: "What the model is asked. {language} becomes the Translate into language. "
                    + "Empty means the default.",
                kind: .longText(placeholder: f.defaultPrompt), defaultValue: .string(""))
        }
        return SettingsSchema(fields: [
            toggle(.text, "Reads the text in the area and copies it."),
            hotkey(.text),
            toggle(.shot, "Copies the area as an image and saves it to the capture folder."),
            hotkey(.shot),
            Field(
                key: "shot_area", label: "Area",
                help: "Rectangle and window open the overlay (Tab switches between them). Screen takes the whole "
                    + "display at once. A window shot shows whatever covers the window.",
                kind: .select(options: SnipOptions.areas), defaultValue: .string(SnipOptions.areas[0])),
            Field(
                key: "shot_format", label: "Image format",
                help: "Only the formats this Mac can write are offered. The clipboard always gets the image itself.",
                kind: .select(options: SnipOptions.shotFormats), defaultValue: .string(SnipOptions.shotFormats[0])),
            Field(
                key: "shot_quality", label: "JPEG quality", help: "1 to 100. Used only for JPEG.",
                kind: .number(min: 1, max: 100, step: 1), defaultValue: .number(Double(SnipOptions.defaultQuality))),
            toggle(.colour, "Copies the colour of the pixel you click."),
            hotkey(.colour),
            Field(
                key: "colour_format", label: "Colour format", help: "hex #1E90FF, rgb rgb(30, 144, 255) or oklch.",
                kind: .select(options: SnipOptions.colourFormats),
                defaultValue: .string(SnipOptions.colourFormats[0])),
            toggle(.record, "Records an area, a window or the screen to the capture folder."),
            hotkey(.record),
            Field(
                key: "record_area", label: "Area",
                help: "Rectangle and window open the overlay (Tab switches between them). Screen starts at once. "
                    + "A window recording follows the window even when covered.",
                kind: .select(options: SnipOptions.areas), defaultValue: .string(SnipOptions.areas[0])),
            Field(
                key: "record_sound", label: "Sound",
                help: "Microphone asks for permission only when used. If access is off, recording stops instead of "
                    + "recording silently.",
                kind: .select(options: SnipOptions.recordSounds), defaultValue: .string(SnipOptions.recordSounds[0])),
            Field(
                key: "record_format", label: "Video format",
                help: "Fragmented MP4, safe to cut off. HEVC is offered only when this Mac can encode it.",
                kind: .select(options: SnipOptions.recordFormats), defaultValue: .string(SnipOptions.recordFormats[0])),
            toggle(
                .aiText,
                "Reads the text in the area on this Mac, then sends that text and the prompt to the Text to AI model "
                    + "(Settings > Models). Nothing is sent until you run it; text that looks like a secret is "
                    + "never sent."),
            hotkey(.aiText),
            prompt(.aiText),
            toggle(
                .aiShot,
                "Sends the image of the area, at full size, and the prompt to the Screenshot to AI model "
                    + "(Settings > Models). Nothing is sent until you run it; an image whose text looks like a "
                    + "secret is never sent."),
            hotkey(.aiShot),
            prompt(.aiShot),
            Field(
                key: "ai_shot_area", label: "Area",
                help: "Rectangle and window open the overlay (Tab switches between them). "
                    + "Screen sends the whole display at once.",
                kind: .select(options: SnipOptions.areas), defaultValue: .string(SnipOptions.areas[0])),
            toggle(
                .aiVideo,
                "Records like Record as mp4, then sends the whole recording and the prompt to the Video model "
                    + "(Settings > Models) when you stop. The whole recording goes to the provider: video cannot be "
                    + "checked for secrets. Off until you turn it on."),
            hotkey(.aiVideo),
            prompt(.aiVideo),
            Field(
                key: "ai_video_area", label: "Area",
                help: "Rectangle and window open the overlay (Tab switches between them). Screen starts at once.",
                kind: .select(options: SnipOptions.areas), defaultValue: .string(SnipOptions.areas[0])),
            Field(
                key: "folder", label: "Capture folder",
                help: "Where screenshots and recordings are saved. Empty means your Pictures folder.", kind: .path,
                defaultValue: .string("")),
            Field(
                key: "target_language", label: "Translate into",
                help: "Used by Translate (?=) and as {language} in the AI prompts.",
                kind: .select(options: SnipOptions.languages), defaultValue: .string(SnipOptions.defaultLanguage)),
        ])
    }

    public func start(_ ctx: FeatureCtx) throws {
        config.withLock { $0 = ctx.config }
    }

    public func stop() {
        config.withLock { $0 = nil }
    }

    public func query(_ input: Input) -> [Item] {
        guard !input.text.trimmingCharacters(in: .whitespaces).isEmpty else { return [] }
        let options = config.withLock { $0 }.map { SnipOptions($0.current) } ?? SnipOptions()
        return SnipFeature.rows.compactMap { f, title, keywords in
            guard options.enabled(f) else { return nil }
            let score = ([title] + keywords).compactMap { KeywordMatch.score(input.text, $0) }.max() ?? 0
            guard score > 0 else { return nil }
            return Item(
                id: "snip:\(f.rawValue)", kind: .command, title: title, subtitle: "Snip", score: score,
                source: id, actions: [.primary],
                payload: .object(["fn": .string(f.rawValue), "hotkey": .string(options.hotkey(f))]))
        }
    }

    public func execute(_ item: Item, _ action: Action) async throws -> Outcome {
        guard action.kind == .primary, let f = item.payload.string("fn").flatMap(SnipFn.init(rawValue:))
        else { throw FeatureError.other("unsupported action") }
        await starter.start(f)
        return .hideLauncher
    }
}
