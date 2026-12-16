import Foundation

/// Ollama: `GET /api/tags` for names, then `POST /api/show` per model for `capabilities`.
enum OllamaList {
    /// `/api/show` calls in flight at once.
    static let inFlight = 8
    /// Longest wait for one `/api/show` call, in seconds.
    static let showTimeout: TimeInterval = 2
    /// Longest wait for all `/api/show` calls together; a model not answered by then stays "said nothing".
    static let showBudget: TimeInterval = 6

    /// What a `/api/show` answer says: its `capabilities`, when it lists them.
    struct Show: Equatable, Sendable {
        let capabilities: [String]?

        init(_ root: Any) {
            capabilities = ((root as? [String: Any])?["capabilities"] as? [Any])?.compactMap { $0 as? String }
        }
    }

    /// Model names from a `/api/tags` body.
    static func parseTags(_ root: Any) -> [String] {
        let names = ModelLists.array(root, "models").compactMap { ($0 as? [String: Any])?["name"] as? String }
        return Array(names.prefix(ModelLists.maxFetched))
    }

    /// Facts for one model from its `/api/show` answer, or `nil` to drop a model that cannot complete text (an
    /// embedding model must never win "cheapest"). `show` is `nil` when the call failed: the model is kept with
    /// nothing known.
    static func info(_ name: String, _ show: Show?) -> ModelInfo? {
        var info = ModelInfo(id: name)
        if let capabilities = show?.capabilities {
            guard capabilities.contains("completion") else { return nil }
            info.image = capabilities.contains("vision")
        }
        return info
    }

    /// `path` on the server root; the `/v1` of the OpenAI base is not part of it.
    static func root(_ base: URL, _ path: String) throws -> URL {
        guard let url = URL(string: path, relativeTo: base)?.absoluteURL else {
            throw ProviderError.decode("invalid base url")
        }
        return url
    }

    /// Lists the local models: one tags call plus one show call per model.
    static func fetch(_ http: ProviderHttp, _ base: URL) async throws -> [ModelInfo] {
        let tags = try await http.json(URLRequest(url: root(base, "/api/tags"), timeoutInterval: 10))
        let names = parseTags(tags)
        let showUrl = try root(base, "/api/show")
        let deadline = Date().addingTimeInterval(showBudget)
        var shown: [Int: Show] = [:]
        await withTaskGroup(of: (Int, Show?).self) { group in
            for (index, name) in names.enumerated() {
                if index >= inFlight, let (done, answer) = await group.next() {
                    shown[done] = answer
                }
                group.addTask { (index, await ask(http, showUrl, name, deadline)) }
            }
            for await (done, answer) in group {
                shown[done] = answer
            }
        }
        return names.enumerated().compactMap { info($1, shown[$0]) }
    }

    private static func ask(_ http: ProviderHttp, _ url: URL, _ name: String, _ deadline: Date) async -> Show? {
        let left = min(showTimeout, deadline.timeIntervalSinceNow)
        guard left > 0 else { return nil }
        var request = URLRequest(url: url, timeoutInterval: left)
        request.httpMethod = "POST"
        request.setValue("application/json", forHTTPHeaderField: "Content-Type")
        request.httpBody = try? JSONSerialization.data(withJSONObject: ["model": name])
        guard let root = try? await http.json(request) else { return nil }
        return Show(root)
    }
}
