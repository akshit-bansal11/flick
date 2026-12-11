import Foundation

/// One HTTP request of a capture target.
public struct CaptureRequest: Sendable {
    /// `GET` or `POST`.
    public var method: String
    /// Target URL.
    public var url: URL
    /// Header fields.
    public var headers: [String: String]
    /// Body, for `POST`.
    public var body: Data?

    /// A request with these values.
    public init(method: String, url: URL, headers: [String: String] = [:], body: Data? = nil) {
        self.method = method
        self.url = url
        self.headers = headers
        self.body = body
    }
}

/// A finished HTTP exchange.
public struct CaptureReply: Sendable {
    /// Status code.
    public var status: Int
    /// Body, capped by the transport.
    public var body: Data
    /// `Retry-After` in seconds, when sent.
    public var retryAfter: Int?

    /// A reply with these values.
    public init(status: Int, body: Data = Data(), retryAfter: Int? = nil) {
        self.status = status
        self.body = body
        self.retryAfter = retryAfter
    }
}

/// Sends requests. The app implements it with `URLSession` (10 s timeout, no redirects, body capped at 1 MiB);
/// tests pass a fake. It throws when the network fails.
public protocol CaptureTransport: Sendable {
    /// Sends `request` and returns the reply, whatever its status.
    func send(_ request: CaptureRequest) async throws -> CaptureReply
}

/// Reads the secrets of capture targets. The app implements it with the Keychain; the UI can only write them.
public protocol CaptureSecrets: Sendable {
    /// The secret stored as `integration.<id>@<host>`, or `nil`.
    func secret(id: String, host: String) async -> String?
}

/// When to send a request again.
enum CaptureRetry {
    /// Once on 429, after `Retry-After` (at most 5 s).
    case rateLimit
    /// After each delay (milliseconds) on network error or 5xx.
    case delays([UInt64])
}

/// Sends with the retry rules of `capture/mod.rs`. Never follows up on 4xx.
struct CaptureSender: Sendable {
    static let maxRetryAfter = 5
    static let webhookDelays: [UInt64] = [1000, 3000]

    let transport: CaptureTransport
    let sleep: @Sendable (UInt64) async -> Void

    func send(_ make: () -> CaptureRequest, retry: CaptureRetry) async throws -> CaptureReply {
        var attempt = 0
        while true {
            let result: Result<CaptureReply, Error>
            do {
                result = .success(try await transport.send(make()))
            } catch {
                result = .failure(error)
            }
            var wait: UInt64?
            switch (retry, result) {
            case (.rateLimit, .success(let reply)) where reply.status == 429 && attempt == 0:
                wait = UInt64(min(reply.retryAfter ?? 1, CaptureSender.maxRetryAfter)) * 1000
            case (.delays(let delays), .failure):
                wait = attempt < delays.count ? delays[attempt] : nil
            case (.delays(let delays), .success(let reply)) where reply.status >= 500:
                wait = attempt < delays.count ? delays[attempt] : nil
            default: break
            }
            guard let wait else {
                switch result {
                case .success(let reply): return reply
                case .failure: throw CaptureError.network
                }
            }
            await sleep(wait)
            attempt += 1
        }
    }
}

/// JSON helpers over `JSONValue` and Foundation.
enum CaptureJSON {
    static func foundation(_ value: JSONValue) -> Any {
        switch value {
        case .null: return NSNull()
        case .bool(let flag): return flag
        case .number(let number): return number
        case .string(let text): return text
        case .array(let items): return items.map(foundation)
        case .object(let fields): return fields.mapValues(foundation)
        }
    }

    static func encode(_ value: JSONValue) throws -> Data {
        // A top-level fragment is never sent; bodies are objects.
        try JSONSerialization.data(withJSONObject: foundation(value), options: [.sortedKeys])
    }

    static func object(_ data: Data) -> [String: Any]? {
        (try? JSONSerialization.jsonObject(with: data)) as? [String: Any]
    }
}

/// A webhook target: POST `{text, fields, time}` as JSON to a URL that is itself a secret. The URL's host must
/// equal the host the secret is bound to, and the scheme is https (http only for loopback).
enum WebhookPost {
    static func isLoopback(_ host: String) -> Bool {
        host == "localhost" || host == "127.0.0.1"
    }

    /// The URL when it is valid and allowed for `boundHost`.
    static func checked(_ text: String, boundHost: String) throws -> URL {
        guard let url = URL(string: text), let scheme = url.scheme?.lowercased(), let host = url.host else {
            throw CaptureError.notConfigured("The webhook URL is not a valid URL")
        }
        guard host.caseInsensitiveCompare(boundHost) == .orderedSame,
            scheme == "https" || (scheme == "http" && isLoopback(host.lowercased()))
        else { throw CaptureError.hostMismatch }
        return url
    }

    static func post(_ sender: CaptureSender, url text: String, boundHost: String, body: JSONValue) async throws {
        let url = try checked(text, boundHost: boundHost)
        guard let bytes = try? CaptureJSON.encode(body) else { throw CaptureError.other("bad body") }
        let reply = try await sender.send(
            { CaptureRequest(method: "POST", url: url, headers: ["Content-Type": "application/json"], body: bytes) },
            retry: .delays(CaptureSender.webhookDelays))
        if !(200...299).contains(reply.status) {
            throw CaptureError.status(reply.status)
        }
    }
}

/// Notion target: an internal integration token plus a database id. The database is read once per session to learn
/// property names and types; parsed fields are mapped to them. API version pinned as on Windows.
struct NotionSchema: Equatable, Sendable {
    static let host = "api.notion.com"
    static let base = "https://api.notion.com"
    static let version = "2026-03-11"

    var dataSourceId: String
    /// `(name, type)`, sorted by name as the Windows app's JSON map is.
    var props: [(name: String, kind: String)]

    static func == (left: NotionSchema, right: NotionSchema) -> Bool {
        left.dataSourceId == right.dataSourceId && left.props.map(\.name) == right.props.map(\.name)
            && left.props.map(\.kind) == right.props.map(\.kind)
    }

    private static func request(_ method: String, _ url: String, token: String, body: Data? = nil) -> CaptureRequest {
        var headers = ["Authorization": "Bearer \(token)", "Notion-Version": version]
        if body != nil {
            headers["Content-Type"] = "application/json"
        }
        let target = URL(string: url) ?? URL(fileURLWithPath: "/")
        return CaptureRequest(method: method, url: target, headers: headers, body: body)
    }

    static func statusError(_ status: Int) -> CaptureError {
        switch status {
        case 401, 403: return .other("Notion refused the token - share the database with your integration")
        case 404: return .other("Notion database not found - check the database ID")
        case 400: return .other("Notion rejected the entry - check the property types")
        default: return .status(status)
        }
    }

    /// Reads the database once: first data source, then its properties.
    static func load(_ sender: CaptureSender, base: String, token: String, databaseId: String) async throws
        -> NotionSchema
    {
        let safe = CharacterSet.alphanumerics.union(CharacterSet(charactersIn: "-"))
        if databaseId.isEmpty || databaseId.unicodeScalars.contains(where: { !safe.contains($0) }) {
            throw CaptureError.notConfigured("The Notion database ID is not valid")
        }
        let database = try await sender.send(
            { request("GET", "\(base)/v1/databases/\(databaseId)", token: token) }, retry: .rateLimit)
        // Not a database (or no data_sources field): treat the id as a data source id.
        var sourceId = databaseId
        if database.status == 200, let object = CaptureJSON.object(database.body),
            let sources = object["data_sources"] as? [[String: Any]], let first = sources.first?["id"] as? String
        {
            sourceId = first
        }
        let source = try await sender.send(
            { request("GET", "\(base)/v1/data_sources/\(sourceId)", token: token) }, retry: .rateLimit)
        if source.status != 200 {
            throw statusError(source.status)
        }
        guard let object = CaptureJSON.object(source.body) else {
            throw CaptureError.other("Notion sent an unreadable reply")
        }
        let properties = object["properties"] as? [String: Any] ?? [:]
        let props = properties.keys.sorted().compactMap { name -> (name: String, kind: String)? in
            guard let kind = (properties[name] as? [String: Any])?["type"] as? String else { return nil }
            return (name, kind)
        }
        return NotionSchema(dataSourceId: sourceId, props: props)
    }

    private func first(_ kind: String) -> String? {
        props.first { $0.kind == kind }?.name
    }

    /// The `POST /v1/pages` body: title <- text, number <- amount, date <- date (default today), multi_select <-
    /// tags. Properties the database lacks are skipped.
    func page(_ parsed: CaptureParsed, today: CivilDate) throws -> JSONValue {
        guard let title = first("title") else {
            throw CaptureError.notConfigured("The Notion database has no title property")
        }
        var fields: [String: JSONValue] = [
            title: .object(["title": .array([.object(["text": .object(["content": .string(parsed.text)])])])])
        ]
        if let amount = parsed.amount, let name = first("number") {
            fields[name] = .object(["number": .number(amount)])
        }
        if let name = first("date") {
            fields[name] = .object(["date": .object(["start": .string((parsed.date ?? today).iso)])])
        }
        if !parsed.tags.isEmpty, let name = first("multi_select") {
            let names: [JSONValue] = parsed.tags.map { JSONValue.object(["name": JSONValue.string($0)]) }
            fields[name] = .object(["multi_select": .array(names)])
        }
        return .object([
            "parent": .object(["type": .string("data_source_id"), "data_source_id": .string(dataSourceId)]),
            "properties": .object(fields),
        ])
    }

    /// Creates the page. One retry on 429, waiting `Retry-After` (at most 5 s).
    static func createPage(_ sender: CaptureSender, base: String, token: String, body: JSONValue) async throws {
        guard let bytes = try? CaptureJSON.encode(body) else { throw CaptureError.other("bad body") }
        let reply = try await sender.send(
            { request("POST", "\(base)/v1/pages", token: token, body: bytes) }, retry: .rateLimit)
        if !(200...299).contains(reply.status) {
            throw statusError(reply.status)
        }
    }
}
