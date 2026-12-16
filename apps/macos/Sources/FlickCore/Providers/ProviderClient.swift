import Foundation

/// A streaming chat backend (the `Provider` trait of `crates/providers/src/lib.rs`).
public protocol ChatProvider: Sendable {
    /// What this provider was built from.
    var spec: ProviderSpec { get }
    /// Streams a completion into `onDelta` and returns after `.done`. Failures throw `ProviderError`; cancelling the
    /// task drops the connection.
    func stream(_ request: ChatRequest, onDelta: (ProviderDelta) -> Void) async throws
    /// Reads the server's model list, at most `ModelLists.maxFetched` models. The default says it is not supported.
    func fetchModels() async throws -> [ModelInfo]
}

extension ChatProvider {
    public func fetchModels() async throws -> [ModelInfo] {
        throw ProviderError.decode("model list not supported")
    }
}

/// The `URLSession` provider calls go through (ADR-011 rule 6): ephemeral, no cookies or cache, and redirects never
/// followed, so a key cannot be carried on to another host. Tests pass a configuration with a `URLProtocol` stub.
public final class ProviderHttp: @unchecked Sendable {
    /// Longest silence while a reply streams.
    public static let idleTimeout: TimeInterval = 60

    private let session: URLSession

    /// A client over `configuration` (ephemeral unless given).
    public init(configuration: URLSessionConfiguration = .ephemeral) {
        configuration.httpShouldSetCookies = false
        configuration.httpCookieStorage = nil
        configuration.urlCache = nil
        configuration.timeoutIntervalForRequest = ProviderHttp.idleTimeout
        session = URLSession(configuration: configuration)
    }

    /// Sends `request` and requires a 2xx status (any other answer's body is discarded); the reply body streams.
    func open(_ request: URLRequest) async throws -> URLSession.AsyncBytes {
        let (bytes, response) = try await ProviderHttp.mapped {
            try await self.session.bytes(for: request, delegate: NoRedirectDelegate())
        }
        guard let http = response as? HTTPURLResponse else { throw ProviderError.decode("not http") }
        guard (200..<300).contains(http.statusCode) else { throw ProviderError.status(http.statusCode) }
        return bytes
    }

    /// The body of a 2xx answer to a GET of `url` within `timeout` seconds, at most `maxBody` bytes; `nil` otherwise.
    func get(_ url: URL, timeout: TimeInterval, maxBody: Int) async -> Data? {
        guard let bytes = try? await open(URLRequest(url: url, timeoutInterval: timeout)) else { return nil }
        var body = Data()
        do {
            for try await byte in bytes {
                body.append(byte)
                if body.count > maxBody {
                    return nil
                }
            }
        } catch {
            return nil
        }
        return body
    }

    /// Largest model list read, in bytes.
    static let maxListBody = 8 << 20

    /// The JSON value of a 2xx answer to `request`, at most `maxBody` bytes. A failure names its kind only: never the
    /// URL, the key or the body.
    func json(_ request: URLRequest, maxBody: Int = ProviderHttp.maxListBody) async throws -> Any {
        let bytes = try await open(request)
        var body = Data()
        try await ProviderHttp.mapped {
            for try await byte in bytes {
                body.append(byte)
                if body.count > maxBody {
                    throw ProviderError.decode("models json")
                }
            }
        }
        guard let value = ModelLists.json(body) else { throw ProviderError.decode("models json") }
        return value
    }

    /// Runs one transport step, naming a failure by kind only (never the URL or the body).
    static func mapped<T>(_ step: () async throws -> T) async throws -> T {
        do {
            return try await step()
        } catch let error as URLError {
            switch error.code {
            case .cancelled: throw ProviderError.cancelled
            case .timedOut: throw ProviderError.timeout("response")
            case .cannotConnectToHost, .cannotFindHost, .dnsLookupFailed, .notConnectedToInternet:
                throw ProviderError.network("connect failed")
            default: throw ProviderError.network("request failed")
            }
        }
    }
}

/// One provider over HTTP, either wire: the body from `AnthropicWire` or `OpenAiWire`, the key read from `keys` only
/// now and only for the bound host over https (http only to this machine), the reply read as it streams through
/// `SseParser`.
public final class HttpChatProvider: ChatProvider, @unchecked Sendable {
    /// Bytes of an unfinished line handed to the parser at once; its cap (`SseParser.maxLineBytes`) does the rest.
    static let flushBytes = 1 << 16
    public let spec: ProviderSpec
    private let keys: SecretReader
    private let http: ProviderHttp

    /// A provider built from `spec`, reading its key from `keys`, sending through `http`.
    public init(spec: ProviderSpec, keys: SecretReader, http: ProviderHttp) {
        self.spec = spec
        self.keys = keys
        self.http = http
    }

    public func stream(_ request: ChatRequest, onDelta: (ProviderDelta) -> Void) async throws {
        let anthropic = spec.wire == .anthropic
        let body = try anthropic ? AnthropicWire.body(spec, request) : OpenAiWire.body(spec, request)
        let url = try WireCommon.join(spec.baseUrl, anthropic ? "v1/messages" : "chat/completions")
        var message = URLRequest(url: url, timeoutInterval: ProviderHttp.idleTimeout)
        message.httpMethod = "POST"
        message.httpBody = try CaptureJSON.encode(body)
        message.setValue("application/json", forHTTPHeaderField: "Content-Type")
        if anthropic {
            message.setValue(AnthropicWire.version, forHTTPHeaderField: "anthropic-version")
        }
        try await authorize(&message)
        let bytes = try await http.open(message)
        let wire: WireStream = anthropic ? AnthropicWire() : OpenAiWire()
        let parser = SseParser()
        var line: [UInt8] = []
        try await ProviderHttp.mapped {
            for try await byte in bytes {
                line.append(byte)
                // Hand the parser each finished line, so a delta shows as soon as its event ends, and every 64 KB
                // of an unfinished one, so the parser's line cap applies to a stream that never sends a newline.
                guard byte == 0x0A || byte == 0x0D || line.count >= HttpChatProvider.flushBytes else { continue }
                let chunk = line
                line.removeAll(keepingCapacity: true)
                for sse in try parser.push(chunk) {
                    for delta in try wire.handle(sse) {
                        onDelta(delta)
                        if case .done = delta {
                            return
                        }
                    }
                }
            }
            throw ProviderError.decode(wire.endedEarly)
        }
    }

    public func fetchModels() async throws -> [ModelInfo] {
        try await withDeadline(seconds: 10) { try await self.readModelList() }
    }

    /// One model-list fetch: the local servers' own endpoints, else `GET <base>/models` (Anthropic: `v1/models`, key
    /// required), parsed per preset.
    private func readModelList() async throws -> [ModelInfo] {
        switch spec.id {
        case "ollama": return try await OllamaList.fetch(http, spec.baseUrl)
        case "lmstudio": return try await LmStudioList.fetch(http, spec.baseUrl)
        default: break
        }
        let anthropic = spec.wire == .anthropic
        let url = try WireCommon.join(spec.baseUrl, anthropic ? "v1/models?limit=1000" : "models")
        var message = URLRequest(url: url, timeoutInterval: ProviderHttp.idleTimeout)
        if anthropic {
            message.setValue(AnthropicWire.version, forHTTPHeaderField: "anthropic-version")
        }
        try await authorize(&message, requireKey: anthropic)
        let root = try await http.json(message)
        return anthropic ? AnthropicList.parse(root) : ModelLists.parse(preset: spec.id, root)
    }

    /// Sets the key header when the provider has a key: bound to `spec.keyHost`, which must be the base URL's host,
    /// sent only over https (http only to this machine). Mirrors `VaultKeys::key_for` and `http::authorize`.
    private func authorize(_ message: inout URLRequest, requireKey: Bool = false) async throws {
        guard let bound = spec.keyHost, !bound.isEmpty else {
            if requireKey {
                throw ProviderError.noKey(host: HostBinding.hostName(of: spec.baseUrl))
            }
            return
        }
        let actual = HostBinding.hostName(of: spec.baseUrl)
        guard bound.lowercased() == actual.lowercased() else {
            throw ProviderError.hostMismatch(bound: bound, actual: actual)
        }
        guard let name = SecretName.provider(spec.id, host: bound) else {
            throw ProviderError.decode("secret store unavailable")
        }
        try HostBinding.check(spec.baseUrl, boundHost: bound)
        guard let key = await keys.read(name) else { throw ProviderError.noKey(host: bound) }
        defer { key.zero() }
        if spec.wire == .anthropic {
            message.setValue(key.reveal(), forHTTPHeaderField: "x-api-key")
        } else {
            message.setValue("Bearer \(key.reveal())", forHTTPHeaderField: "Authorization")
        }
    }
}

/// A task delegate that refuses every redirect, so a key, token or webhook URL is never carried to another host.
public final class NoRedirectDelegate: NSObject, URLSessionTaskDelegate, @unchecked Sendable {
    public func urlSession(
        _ session: URLSession, task: URLSessionTask, willPerformHTTPRedirection response: HTTPURLResponse,
        newRequest request: URLRequest, completionHandler: @escaping (URLRequest?) -> Void
    ) {
        completionHandler(nil)
    }
}
