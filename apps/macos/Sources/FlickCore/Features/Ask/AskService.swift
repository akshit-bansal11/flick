import Foundation

/// What one ask sends: the `ask` effect's fields.
public struct AskQuestion: Equatable, Sendable {
    /// The ask's token; a cancel names it.
    public var token: Int
    /// The question.
    public var text: String
    /// Text captured by Explain this, sent after the question; `nil` when none.
    public var attachment: String?
    /// The effort level; `nil` is auto.
    public var effort: String?
    /// The chosen thinking mode id; `nil` uses the hub's order.
    public var thinkingMode: String?
    /// The snip image sent with the question (Ask about this snip); empty for none.
    public var images: [PngImage]

    /// A question with these values.
    public init(
        token: Int, text: String, attachment: String? = nil, effort: String? = nil, thinkingMode: String? = nil,
        images: [PngImage] = []
    ) {
        self.token = token
        self.text = text
        self.attachment = attachment
        self.effort = effort
        self.thinkingMode = thinkingMode
        self.images = images
    }
}

/// The Ask path (`commands/ask.rs` of the Windows app): refuses an ask while the mode is off, refuses secret-looking
/// text and an empty hub before any provider is contacted, builds the request (the question, then the attached
/// text), picks the chosen thinking mode and effort, and streams the hub's events. Each ask runs in its own task,
/// cancelled by its token; after a cancel nothing more is emitted. Only this sends user text, and only to the
/// user's own enabled providers.
public final class AskService: @unchecked Sendable {
    /// The question sent when the user sends attached text without typing one.
    public static let defaultQuestion = "Explain this"
    /// The error when the Ask mode is switched off.
    public static let modeOff = "Ask is off. Turn it on in Settings, Prefixes."

    private let config: @Sendable () -> Config
    private let hub: @Sendable (Providers) -> ProviderHub
    private let models: @Sendable () -> ModelIndex
    private let asks = Locked<[Int: Task<Void, Never>]>([:])

    /// A service reading the live `config` and model index, building the hub from its providers with `hub` once per
    /// ask, so a changed provider list applies at once.
    public init(
        config: @escaping @Sendable () -> Config, hub: @escaping @Sendable (Providers) -> ProviderHub,
        models: @escaping @Sendable () -> ModelIndex = { ModelIndex() }
    ) {
        self.config = config
        self.hub = hub
        self.models = models
    }

    /// The error that refuses an ask before any provider is contacted, if any.
    public static func refusal(_ text: String, attachment: String?, noProvider: Bool) -> HubEvent? {
        if SecretDetector.looksSecret(text) != nil || attachment.flatMap(SecretDetector.looksSecret) != nil {
            return .error(code: "secret_blocked", message: "the text looks like a secret")
        }
        return noProvider ? .error(code: "no_provider", message: "no provider is enabled") : nil
    }

    /// One user turn: the question, then a blank line and the attached text when there is any, and the snip image.
    public static func request(
        _ text: String, attachment: String?, effort: String?, maxTokens: Int, images: [PngImage] = []
    ) -> ChatRequest {
        let content = attachment.map { $0.isEmpty ? text : "\(text)\n\n\($0)" } ?? text
        let message = ChatMessage(role: .user, content: content, images: images)
        return ChatRequest(messages: [message], effort: effort, maxTokens: maxTokens)
    }

    /// The effort to send: `effort` as a level, only if the chosen mode (else the first) lists it; `nil` is auto.
    public static func effortToSend(_ modes: [ThinkingMode], thinkingMode: String?, effort: String?) -> String? {
        guard let effort, let level = ProviderRules.parseEffort(effort),
            let mode = Thinking.pick(modes, thinkingMode), mode.efforts.contains(level)
        else { return nil }
        return level
    }

    /// Starts the ask; its events reach `emit` from a background task until it ends, fails or is cancelled.
    public func start(_ question: AskQuestion, emit: @escaping @Sendable (HubEvent) -> Void) {
        asks.withLock { running in
            running[question.token]?.cancel()
            running[question.token] = Task { [weak self] in
                await self?.run(question) { event in
                    if !Task.isCancelled {
                        emit(event)
                    }
                }
                self?.asks.withLock { $0[question.token] = nil }
            }
        }
    }

    /// Cancels the ask with `token`; an unknown token does nothing.
    public func cancel(_ token: Int) {
        asks.withLock { $0[token]?.cancel() }
    }

    /// Cancels every ask in flight.
    public func cancelAll() {
        asks.withLock { running in
            for task in running.values {
                task.cancel()
            }
            running.removeAll()
        }
    }

    /// One ask, in the calling task: refused, or streamed from the hub.
    func run(_ question: AskQuestion, emit: @escaping @Sendable (HubEvent) -> Void) async {
        let current = config()
        guard current.modes.query.enabled else {
            emit(.error(code: "mode_disabled", message: AskService.modeOff))
            return
        }
        let pool = hub(current.providers)
        let refused = AskService.refusal(question.text, attachment: question.attachment, noProvider: pool.isEmpty)
        if let refused {
            emit(refused)
            return
        }
        let index = models()
        let modes = Thinking.modes(current, index)
        let route = ModelRoute.forRole(current, index, .ask, bar: question.thinkingMode)
        let effort = AskService.effortToSend(
            modes, thinkingMode: route.id ?? question.thinkingMode, effort: question.effort)
        let maxTokens = Int(current.modes.query.maxTokens)
        let request = AskService.request(
            question.text, attachment: question.attachment, effort: effort, maxTokens: maxTokens,
            images: question.images)
        if case .unrouted = route {
            // No index yet: the bar's mode leads, as before models were indexed.
            let chosen = modes.first { $0.id == question.thinkingMode }
            let first = chosen.flatMap { pool.withModel($0.providerId, $0.model) }
            await pool.ask(request, first: first, emit: emit)
        } else {
            await route.ask(pool, request, emit: emit)
        }
    }
}
