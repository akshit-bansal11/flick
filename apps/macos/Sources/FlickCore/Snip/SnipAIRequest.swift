import Foundation

/// What a Snip AI function returns: the original next to the model's answer (`AiResult` of `snip_ai.rs`).
public struct SnipAiResult: Equatable, Sendable {
    /// The text read from the area (Text to AI); empty otherwise.
    public var original: String
    /// A PNG data URL of the area, at most `SnipAIRequest.thumbEdge` px long (Screenshot to AI); empty otherwise.
    public var thumbnail: String
    /// The model's answer, untrusted text.
    public var result: String
    /// The provider that answered.
    public var provider: String
    /// The model that answered; empty after a fallback.
    public var model: String
    /// True when the model was the cheapest capable one, false for the user's pick.
    public var auto: Bool

    /// A result with these values.
    public init(
        original: String = "", thumbnail: String = "", result: String = "", provider: String = "", model: String = "",
        auto: Bool = false
    ) {
        self.original = original
        self.thumbnail = thumbnail
        self.result = result
        self.provider = provider
        self.model = model
        self.auto = auto
    }

    /// The disclosure under the answer (UX-09): AI generated, the provider and the model.
    public var disclosure: String {
        (["AI generated", provider] + (model.isEmpty ? [] : [model])).joined(separator: " \u{00B7} ")
    }
}

/// The pure parts of Text to AI, Screenshot to AI and Recording to AI (`snip_ai.rs`): request building, local safety
/// checks, video size cap, model routing, thumbnail data URL helpers and hub event collection.
public enum SnipAIRequest {
    /// System line of every Snip AI request.
    public static let system = "Follow the instruction. Markdown is allowed."
    /// Output cap of a Snip AI answer.
    public static let maxTokens = 4096
    /// Long edge of the thumbnail the result card shows next to the answer.
    public static let thumbEdge = 480
    /// Prefix of a thumbnail PNG data URL.
    public static let thumbnailPrefix = "data:image/png;base64,"
    /// Largest request the OpenAI-compatible video input takes inline, in bytes. Gemini keeps inline video "under
    /// 20MB total request size" (https://ai.google.dev/gemini-api/docs/video-understanding, read 2026-12-15);
    /// OpenRouter's video guide names no number. Anthropic takes no video at all.
    public static let maxVideoRequest: Int64 = 20_000_000
    /// Room in the request for the prompt and the JSON around the video.
    public static let requestHeadroom: Int64 = 64 * 1024
    /// The largest recording that fits a request once base64-encoded (`max_video_bytes` of `snip_ai.rs`).
    public static let maxVideoBytes: Int64 = (maxVideoRequest - requestHeadroom) / 4 * 3
    /// Error returned when a request is cancelled or stopped before sending.
    public static let stopped = SnipError(code: SnipError.cancelled.code, message: "The request was stopped.")

    /// Whether `fn` may send now: Snip runs and the function is enabled.
    public static func allowed(running: Bool, options: SnipOptions, fn: SnipFn) -> Bool {
        running && options.enabled(fn)
    }

    /// `nil` when `bytes` fits a video request, else the `too_large` error naming the cap and `path`.
    public static func checkVideoSize(_ bytes: Int64, path: String, maxBytes: Int64 = maxVideoBytes) -> SnipError? {
        bytes > maxBytes ? .tooLarge(path) : nil
    }

    /// Reads the recording at `path` and base64-encodes it after checking `maxBytes`. Blocking; call off the main
    /// thread. Never deletes the file.
    public static func readVideo(at path: String, maxBytes: Int64 = maxVideoBytes) -> Result<String, SnipError> {
        let url = URL(fileURLWithPath: path)
        let size: Int64
        do {
            let attributes = try FileManager.default.attributesOfItem(atPath: url.path)
            guard let number = attributes[.size] as? NSNumber else {
                return .failure(.read("file size unavailable"))
            }
            size = number.int64Value
        } catch {
            return .failure(.read(error.localizedDescription))
        }
        if let refused = checkVideoSize(size, path: path, maxBytes: maxBytes) {
            return .failure(refused)
        }
        do {
            let data = try Data(contentsOf: url)
            if let refused = checkVideoSize(Int64(data.count), path: path, maxBytes: maxBytes) {
                return .failure(refused)
            }
            return .success(data.base64EncodedString())
        } catch {
            return .failure(.read(error.localizedDescription))
        }
    }

    /// What the Recording to AI card says about a saved recording, such as `2.4 MB · 1:05`.
    public static func videoFacts(_ file: RecordedFile) -> String {
        let mb = String(
            format: "%.1f", locale: Locale(identifier: "en_US_POSIX"), Double(file.bytes) / 1_000_000.0)
        let seconds = max(0, Int64((Double(file.durationMs) / 1000.0).rounded()))
        let remainder = seconds % 60
        let secText = remainder < 10 ? "0\(remainder)" : "\(remainder)"
        return "\(mb) MB \u{00B7} \(seconds / 60):\(secText)"
    }

    /// One user turn: the rendered prompt, the read text in a `<snip>` block (never for image or video), and the
    /// media as given.
    public static func request(
        prompt: String, text: String?, image: PngImage? = nil, video: VideoClip? = nil
    ) -> ChatRequest {
        let content = text.map { "\(prompt)\n\n<snip>\n\($0)\n</snip>" } ?? prompt
        let message = ChatMessage(
            role: .user, content: content, images: image.map { [$0] } ?? [], videos: video.map { [$0] } ?? [])
        return ChatRequest(messages: [message], maxTokens: maxTokens, system: system)
    }

    /// Why no request goes out on `route` (`usable` of `snip_ai.rs`): a role that sends an image or video needs a
    /// model that reads it, so `.unrouted` is `no_model`. Text goes to the providers in order. `nil` when usable.
    public static func usable(_ route: ModelRoute, role: ModelRole) -> SnipError? {
        if case .unrouted = route {
            switch role {
            case .snipImage: return .noModel("images")
            case .snipVideo: return .noModel("video")
            default: break
            }
        }
        return nil
    }

    /// The model label shown in the working card before the provider responds: the resolved route id when known, else
    /// the first enabled provider's model when the role is usable, else `nil`.
    public static func modelLabel(
        config: Config, index: ModelIndex, role: ModelRole, hub: ProviderHub
    ) -> String? {
        let route = ModelRoute.forRole(config, index, role)
        if let id = route.id {
            return id
        }
        guard usable(route, role: role) == nil else { return nil }
        return hub.first.map { "\($0.spec.id)/\($0.spec.model)" }
    }

    /// The trimmed text read from the area, or why it must not be sent (`checked_text`).
    public static func checkText(_ text: String) -> Result<String, SnipError> {
        let trimmed = text.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty else { return .failure(.noText) }
        if ExplainFeature.analyze(trimmed, sourceApp: "snip").blocked {
            return .failure(.secretBlocked)
        }
        return .success(trimmed)
    }

    /// Whether an image may be sent (`image_gate`). `black` = it captured as black (protected video); `read` reads
    /// its text, `nil` when OCR failed. A secret is never sent, even with `force`; the other two pass with `force`.
    public static func imageGate(black: Bool, force: Bool, read: () -> String?) -> Result<Void, SnipError> {
        if black && !force {
            return .failure(.protectedVideo)
        }
        switch read() {
        case .some(let text) where ExplainFeature.analyze(text, sourceApp: "snip").blocked:
            return .failure(.secretBlocked)
        case .some:
            return .success(())
        case .none where force:
            return .success(())
        case .none:
            return .failure(.unchecked)
        }
    }

    /// Wraps PNG bytes in a base64 data URL.
    public static func thumbnailDataUrl(_ png: Data) -> String {
        thumbnailPrefix + png.base64EncodedString()
    }

    /// Decodes PNG bytes from a data URL created by `thumbnailDataUrl`; `nil` otherwise.
    public static func decodeThumbnail(_ dataUrl: String) -> Data? {
        guard dataUrl.hasPrefix(thumbnailPrefix) else { return nil }
        return Data(base64Encoded: String(dataUrl.dropFirst(thumbnailPrefix.count)))
    }

    /// Drives the collected hub events into `seed` (`collect` of `snip_ai.rs`). A stream with no `.done` was stopped.
    public static func collect(_ events: [HubEvent], seed: SnipAiResult) -> Result<SnipAiResult, SnipError> {
        var out = seed
        var lastReason: String?
        var done = false
        for event in events {
            switch event {
            case .started(let provider, let model):
                (out.provider, out.model) = (provider, model)
            case .fallback(_, let to, let reason):
                (out.provider, out.model) = (to, "")
                lastReason = reason
            case .thinking:
                break
            case .delta(let text):
                out.result += text
            case .done(let provider):
                out.provider = provider
                done = true
            case .error(let code, let message):
                return .failure(SnipError.hub(code: code, message: message, lastReason: lastReason))
            }
        }
        return done ? .success(out) : .failure(stopped)
    }

    /// Re-checks that Snip and `fn` are still enabled, resolves `role`, and sends `request` on `hub` (pinned when
    /// explicitly picked, auto with fallback otherwise). Nothing is logged here.
    public static func send(
        fn: SnipFn, role: ModelRole, request: ChatRequest, seed: SnipAiResult,
        running: @Sendable () -> Bool, config: Config, index: ModelIndex, hub: ProviderHub
    ) async -> Result<SnipAiResult, SnipError> {
        guard !Task.isCancelled, allowed(running: running(), options: SnipOptions(config), fn: fn) else {
            return .failure(stopped)
        }
        guard !hub.isEmpty else { return .failure(.noProvider) }
        let route = ModelRoute.forRole(config, index, role)
        if let refused = usable(route, role: role) {
            return .failure(refused)
        }
        var seeded = seed
        if case .pinned = route {
            seeded.auto = false
        } else {
            seeded.auto = true
        }
        let events = Locked<[HubEvent]>([])
        await route.ask(hub, request) { event in
            events.withLock { $0.append(event) }
        }
        return collect(events.withLock { $0 }, seed: seeded)
    }
}
