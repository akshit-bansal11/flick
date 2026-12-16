import Foundation

/// Events of one ask (`HubEvent` in `crates/providers/src/hub.rs`). No message holds a secret or a response body.
public enum HubEvent: Equatable, Sendable {
    /// The first provider was selected.
    case started(provider: String, model: String)
    /// Moved on to the next provider before any text arrived.
    case fallback(from: String, to: String, reason: String)
    /// The request carried images but this provider's model has no vision, so they were dropped.
    case textOnly(provider: String)
    /// The model is reasoning.
    case thinking
    /// Answer text.
    case delta(String)
    /// Finished.
    case done(provider: String)
    /// Failed for good.
    case error(code: String, message: String)
}

/// The enabled providers in fallback order (`hub.rs`): the first gets the chosen effort and later ones auto; images
/// are dropped for a model without vision; a provider that fails before any text with a connect error, a timeout, 429
/// or 5xx hands over to the next; no first delta within `firstTokenMs` is a timeout; cancelling the asking task stops
/// everything and emits nothing more. Model output is only ever shown: no event triggers an action.
public final class ProviderHub: @unchecked Sendable {
    /// Longest wait for the first delta of a provider, in milliseconds.
    public static let firstTokenTimeoutMs: UInt64 = 10_000

    private let providers: [ChatProvider]
    private let firstTokenMs: UInt64
    private let rebuild: (@Sendable (String, String) -> ChatProvider?)?

    /// A hub over built providers, tried in the given order.
    public convenience init(_ providers: [ChatProvider], firstTokenMs: UInt64 = ProviderHub.firstTokenTimeoutMs) {
        self.init(providers, firstTokenMs: firstTokenMs, rebuild: nil)
    }

    private init(
        _ providers: [ChatProvider], firstTokenMs: UInt64, rebuild: (@Sendable (String, String) -> ChatProvider?)?
    ) {
        self.providers = providers
        self.firstTokenMs = firstTokenMs
        self.rebuild = rebuild
    }

    /// The enabled providers of `config` in its order; an entry with no valid base URL is skipped. The wire and
    /// effort support come from the preset of the same id (unknown ids use `custom`), as on Windows.
    public static func fromConfig(_ config: Providers, keys: SecretReader, http: ProviderHttp) -> ProviderHub {
        let build: @Sendable (String, String?) -> ChatProvider? = { id, model in
            guard let entry = config.entries[id], entry.enabled,
                let preset = ProviderPresets.find(id) ?? ProviderPresets.find("custom"),
                let baseUrl = URL(string: entry.baseUrl), baseUrl.scheme != nil, baseUrl.host != nil
            else { return nil }
            let spec = ProviderSpec(
                id: id, wire: preset.wire, baseUrl: baseUrl, model: model ?? entry.model, keyHost: entry.keyHost,
                supportsEffort: preset.supportsEffort)
            return HttpChatProvider(spec: spec, keys: keys, http: http)
        }
        return ProviderHub(
            config.order.compactMap { build($0, nil) }, firstTokenMs: firstTokenTimeoutMs,
            rebuild: { id, model in build(id, model) })
    }

    /// The first enabled provider, if any.
    public var first: ChatProvider? { providers.first }

    /// True when no provider is enabled.
    public var isEmpty: Bool { providers.isEmpty }

    /// The enabled provider `id` rebuilt with `model`; `nil` when it is off or cannot be built.
    public func withModel(_ id: String, _ model: String) -> ChatProvider? {
        rebuild?(id, model)
    }

    /// Asks with fallback, reporting through `emit`. `first`, when given, is tried before the rest (a hub provider
    /// with its id is dropped).
    public func ask(
        _ request: ChatRequest, first: ChatProvider? = nil, emit: @escaping @Sendable (HubEvent) -> Void
    ) async {
        let order = first.map { lead in [lead] + providers.filter { $0.spec.id != lead.spec.id } } ?? providers
        await drive(order, request, pinned: false, emit: emit)
    }

    /// Asks exactly `provider` with the request's effort: no fallback, images sent as given. Every failure, before or
    /// after text, ends with `provider_error` carrying the provider's own message, never `all_failed`.
    public func askPinned(
        _ request: ChatRequest, _ provider: ChatProvider, emit: @escaping @Sendable (HubEvent) -> Void
    ) async {
        await drive([provider], request, pinned: true, emit: emit)
    }

    private func drive(
        _ order: [ChatProvider], _ request: ChatRequest, pinned: Bool, emit: @escaping @Sendable (HubEvent) -> Void
    ) async {
        guard let lead = order.first else {
            emit(.error(code: "no_provider", message: "no provider is enabled"))
            return
        }
        emit(.started(provider: lead.spec.id, model: lead.spec.model))
        for (index, provider) in order.enumerated() {
            let id = provider.spec.id
            var attempt = request
            if index > 0 {
                attempt.effort = nil
            }
            if !pinned,
                attempt.messages.contains(where: { !$0.images.isEmpty })
                    && !ProviderRules.supportsVision(provider.spec.wire, provider.spec.model)
            {
                attempt.messages = attempt.messages.map { ChatMessage(role: $0.role, content: $0.content) }
                emit(.textOnly(provider: id))
            }
            let progress = Locked((first: false, text: false))
            let failure: ProviderError
            do {
                try await run(provider, attempt, progress: progress, emit: emit)
                if !Task.isCancelled {
                    emit(.done(provider: id))
                }
                return
            } catch let error as ProviderError {
                failure = error
            } catch {
                failure = .network("request failed")
            }
            if Task.isCancelled {
                return
            }
            if pinned {
                emit(.error(code: "provider_error", message: failure.description))
                return
            }
            if progress.withLock({ $0.text }) {
                emit(.error(code: "stream_failed", message: failure.description))
                return
            }
            guard failure.isFallbackWorthy else {
                emit(.error(code: "provider_error", message: failure.description))
                return
            }
            if index + 1 < order.count {
                emit(.fallback(from: id, to: order[index + 1].spec.id, reason: failure.description))
            } else {
                emit(.error(code: "all_failed", message: "every provider failed"))
            }
        }
    }

    /// One attempt, raced against the first-token timer.
    private func run(
        _ provider: ChatProvider, _ request: ChatRequest, progress: Locked<(first: Bool, text: Bool)>,
        emit: @escaping @Sendable (HubEvent) -> Void
    ) async throws {
        let limit = firstTokenMs
        try await withThrowingTaskGroup(of: Bool.self) { group in
            group.addTask {
                try await provider.stream(request) { delta in
                    guard !Task.isCancelled else { return }
                    progress.withLock { $0.first = true }
                    switch delta {
                    case .text(let text):
                        progress.withLock { $0.text = true }
                        emit(.delta(text))
                    case .thinking:
                        emit(.thinking)
                    case .done:
                        break
                    }
                }
                return true
            }
            group.addTask {
                try await Task.sleep(nanoseconds: limit * 1_000_000)
                if !progress.withLock({ $0.first }) {
                    throw ProviderError.timeout("first token")
                }
                return false
            }
            // The timer ending quietly means the first delta came: wait for the stream itself.
            if try await group.next() == false {
                _ = try await group.next()
            }
            group.cancelAll()
        }
    }
}

/// A local model server that answered `GET /models`.
public struct DetectedServer: Equatable, Sendable {
    /// Preset id.
    public let presetId: String
    /// Base URL that answered.
    public let baseUrl: String
    /// Model ids reported.
    public let models: [String]
}

/// Local model server detection (`detect.rs`): probes only the local presets' own localhost ports. Read-only: never
/// changes config.
public enum LocalDetect {
    /// Default probe timeout per server, in seconds.
    public static let probeTimeout: TimeInterval = 0.2

    private static let maxBody = 1 << 20

    /// Probes every local preset at once; the ones that did not answer are left out.
    public static func detect(_ http: ProviderHttp, timeout: TimeInterval = probeTimeout) async -> [DetectedServer] {
        await withTaskGroup(of: (Int, DetectedServer?).self) { group in
            let local = ProviderPresets.all.filter { $0.group == .local }
            for (index, preset) in local.enumerated() {
                group.addTask {
                    let server = await LocalDetect.probe(
                        http, id: preset.id, baseUrl: preset.defaultBaseUrl, timeout: timeout)
                    return (index, server)
                }
            }
            var found: [(Int, DetectedServer)] = []
            for await (index, server) in group {
                if let server {
                    found.append((index, server))
                }
            }
            return found.sorted { $0.0 < $1.0 }.map(\.1)
        }
    }

    /// One probe; `nil` when the server did not answer in time with a 2xx JSON body.
    public static func probe(
        _ http: ProviderHttp, id: String, baseUrl: String, timeout: TimeInterval
    ) async -> DetectedServer? {
        var base = baseUrl
        while base.hasSuffix("/") {
            base.removeLast()
        }
        guard let url = URL(string: "\(base)/models"),
            let body = await http.get(url, timeout: timeout, maxBody: maxBody),
            let root = CaptureJSON.object(body)
        else { return nil }
        let models = (root["data"] as? [Any] ?? []).compactMap { ($0 as? [String: Any])?["id"] as? String }
        return DetectedServer(presetId: id, baseUrl: baseUrl, models: models)
    }
}
