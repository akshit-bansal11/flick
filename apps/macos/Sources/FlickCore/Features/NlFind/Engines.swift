import Foundation

/// A decision engine failure (`EngineError` in `crates/decision/src/types.rs`). Messages never carry the phrase, a
/// file name, a key or a response body.
public enum EngineError: Error, Equatable, CustomStringConvertible {
    /// Could not be reached, or refused before sending (no key, insecure URL, wrong host).
    case unreachable(String)
    /// Answered, but not with a valid pick.
    case badResponse(String)
    /// No answer within the engine's timeout.
    case timeout

    public var description: String {
        switch self {
        case .unreachable(let why): return "engine unreachable: \(why)"
        case .badResponse(let why): return "bad engine response: \(why)"
        case .timeout: return "engine timed out"
        }
    }
}

/// `work`, or `EngineError.timeout` when it takes longer than `ms` milliseconds (the loser is cancelled).
func withinEngineTimeout<T: Sendable>(
    _ ms: UInt64, _ work: @escaping @Sendable () async throws -> T
) async throws -> T {
    try await withThrowingTaskGroup(of: T?.self) { group in
        group.addTask { try await work() }
        group.addTask {
            try await Task.sleep(nanoseconds: ms * 1_000_000)
            return nil
        }
        defer { group.cancelAll() }
        guard let first = try await group.next(), let value = first else { throw EngineError.timeout }
        return value
    }
}

/// Client for one `/v1/systemone` engine: Laya, Kev, Jev or Custom (`systemone.rs`). It POSTs `{state, model,
/// questions}` and reads `answers.pick`: `choice` (the candidate index as text) and its probability. The body holds
/// the phrase and each candidate's name and parent folder, nothing else. The phrase and names go only over https
/// (http only to this machine) and only to the bound host; the key is read just before sending and goes only there.
public struct SystemOneEngine: DecisionEngine {
    /// Largest reply body read.
    static let maxBody = 64 * 1024
    /// The question id.
    static let qid = "pick"
    /// The instruction sent with every question.
    static let instructions = "Pick the file the user's phrase most likely describes."

    public let id: String
    private let baseUrl: URL
    private let keyHost: String
    private let keys: SecretReader
    private let keyRequired: Bool
    private let timeoutMs: UInt64
    private let http: ProviderHttp

    /// An engine `id` at `baseUrl`. Its key (`engine.<id>@<host>`) is bound to `keyHost`, else the base URL's host;
    /// with `keyRequired` (Jev) it refuses to ask without one.
    public init(
        id: String, baseUrl: URL, keyHost: String?, keys: SecretReader, keyRequired: Bool, timeoutMs: UInt64,
        http: ProviderHttp
    ) {
        self.id = id
        self.baseUrl = baseUrl
        self.keyHost = keyHost ?? HostBinding.hostName(of: baseUrl)
        self.keys = keys
        self.keyRequired = keyRequired
        self.timeoutMs = timeoutMs
        self.http = http
    }

    /// The request body: only the phrase, the model name and the candidates as `name in parent`.
    static func body(_ id: String, _ question: ChoiceQuestion) -> JSONValue {
        var criteria: [String: JSONValue] = [:]
        for (index, candidate) in question.candidates.enumerated() {
            criteria[String(index)] = .string("\(candidate.name) in \(candidate.parent)")
        }
        let pick: JSONValue = .object([
            "type": .string("choice"), "instructions": .string(instructions), "criteria": .object(criteria),
        ])
        return .object([
            "state": .object(["phrase": .string(question.phrase)]), "model": .string("\(id)-latest"),
            "questions": .object([qid: pick]),
        ])
    }

    /// The pick in a reply to a question with `count` candidates; throws `badResponse` for anything else.
    static func parse(_ id: String, count: Int, body: Data) throws -> ChoiceAnswer {
        guard let root = CaptureJSON.object(body) else { throw EngineError.badResponse("malformed json") }
        guard let answer = (root["answers"] as? [String: Any])?[qid] as? [String: Any],
            let choice = answer["choice"] as? String
        else { throw EngineError.badResponse("missing answer") }
        guard let index = Int(choice) else { throw EngineError.badResponse("choice not an index") }
        guard index >= 0, index < count else { throw EngineError.badResponse("index out of range") }
        let listed = (answer["probabilities"] as? [String: Any])?[choice] as? NSNumber
        guard let p = (listed ?? answer["confidence"] as? NSNumber)?.doubleValue else {
            throw EngineError.badResponse("no probability")
        }
        guard (0...1).contains(p) else { throw EngineError.badResponse("p out of range") }
        return ChoiceAnswer(index: index, probability: p, engine: id)
    }

    public func choose(_ question: ChoiceQuestion) async throws -> ChoiceAnswer {
        // An absolute path, as Rust's `Url::join("/v1/systemone")`: the base URL's own path is replaced.
        guard let url = URL(string: "/v1/systemone", relativeTo: baseUrl)?.absoluteURL else {
            throw EngineError.unreachable("bad base url")
        }
        do {
            // The phrase and file names must not go over plain http to a remote either.
            try HostBinding.check(url, boundHost: keyHost)
        } catch {
            throw EngineError.unreachable(String(describing: error))
        }
        var key: SecretString?
        if let name = SecretName.parse("engine.\(id)@\(keyHost.lowercased())") {
            key = await keys.read(name)
        }
        defer { key?.zero() }
        if keyRequired && key == nil {
            throw EngineError.unreachable("no key")
        }
        var request = URLRequest(url: url, timeoutInterval: Double(timeoutMs) / 1000)
        request.httpMethod = "POST"
        request.setValue("application/json", forHTTPHeaderField: "Content-Type")
        if let key {
            request.setValue("Bearer \(key.reveal())", forHTTPHeaderField: "Authorization")
        }
        do {
            request.httpBody = try CaptureJSON.encode(SystemOneEngine.body(id, question))
        } catch {
            throw EngineError.unreachable("request not encodable")
        }
        let (sent, http) = (request, self.http)
        let body = try await withinEngineTimeout(timeoutMs) { try await SystemOneEngine.read(http, sent) }
        return try SystemOneEngine.parse(id, count: question.candidates.count, body: body)
    }

    /// The 2xx reply body, at most `maxBody` bytes.
    private static func read(_ http: ProviderHttp, _ request: URLRequest) async throws -> Data {
        let bytes: URLSession.AsyncBytes
        do {
            bytes = try await http.open(request)
        } catch ProviderError.status(let code) {
            throw EngineError.badResponse("status \(code)")
        } catch ProviderError.timeout(_) {
            throw EngineError.timeout
        } catch {
            throw EngineError.unreachable(String(describing: error))
        }
        var body = Data()
        do {
            for try await byte in bytes {
                body.append(byte)
                if body.count > maxBody {
                    throw EngineError.badResponse("response too large")
                }
            }
        } catch let error as EngineError {
            throw error
        } catch {
            throw EngineError.unreachable("request failed")
        }
        return body
    }
}

/// The engines the config turned on, in `[decision].order` (`build_engines` in `crates/features/src/nlfind`): each
/// service engine with a base URL, and the LLM picker over the first enabled provider. Jev needs a key; without one
/// it refuses and the finder asks the next engine.
public enum DecisionEngines {
    /// Timeout when the engine table sets none, in milliseconds.
    public static let defaultTimeoutMs: UInt64 = 3000
    private static let service = ["laya", "kev", "jev", "custom"]

    /// The enabled engines of `config`, reading keys from `keys`, sending through `http`; `llm` is the provider the
    /// LLM picker asks (the hub's first), `nil` when none is enabled.
    public static func build(
        _ config: Config, keys: SecretReader, http: ProviderHttp, llm: ChatProvider?
    ) -> [DecisionEngine] {
        config.decision.order.compactMap { id -> DecisionEngine? in
            guard let entry = config.decision.engines[id], entry.enabled else { return nil }
            let timeoutMs = entry.timeoutMs ?? defaultTimeoutMs
            if id == "llm" {
                return llm.map { LlmPicker(provider: $0, timeoutMs: timeoutMs) }
            }
            guard service.contains(id), let raw = entry.baseUrl, !raw.isEmpty, let baseUrl = URL(string: raw),
                baseUrl.host != nil
            else { return nil }
            return SystemOneEngine(
                id: id, baseUrl: baseUrl, keyHost: entry.keyHost, keys: keys, keyRequired: id == "jev",
                timeoutMs: timeoutMs, http: http)
        }
    }
}
