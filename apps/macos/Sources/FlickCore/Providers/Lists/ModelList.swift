import Foundation

/// Model-list parsers, dispatched by preset id (`crates/providers/src/lists/mod.rs`). Pure: they read an already
/// fetched JSON value. `nil` fields mean the API said nothing.
public enum ModelLists {
    /// Most models kept from one fetch.
    public static let maxFetched = 2000

    /// Parses an OpenAI-wire `GET /models` body for the preset `preset`. OpenRouter, Gemini and llama.cpp have their
    /// own parsers; the rest report ids only.
    public static func parse(preset: String, _ root: Any) -> [ModelInfo] {
        switch preset {
        case "openrouter": return OpenRouterList.parse(root)
        case "gemini": return GeminiList.parse(root)
        case "llamacpp": return LlamaCppList.parse(root)
        default: return GenericList.parse(root)
        }
    }

    /// The JSON value of `data`, or `nil` when it is not JSON.
    static func json(_ data: Data) -> Any? {
        try? JSONSerialization.jsonObject(with: data, options: [.fragmentsAllowed])
    }

    /// The entries of the array under `key` of `root`; empty when there is none.
    static func array(_ root: Any, _ key: String) -> [Any] {
        ((root as? [String: Any])?[key] as? [Any]) ?? []
    }

    /// `value` as a JSON boolean; `nil` for anything else, including the numbers 0 and 1.
    static func bool(_ value: Any?) -> Bool? {
        guard let number = value as? NSNumber, CFGetTypeID(number) == CFBooleanGetTypeID() else { return nil }
        return number.boolValue
    }

    /// `value` as a JSON number; `nil` for anything else, including booleans.
    static func number(_ value: Any?) -> Double? {
        guard let number = value as? NSNumber, CFGetTypeID(number) != CFBooleanGetTypeID() else { return nil }
        return number.doubleValue
    }

    /// Whether the string array `value` (`input_modalities`) lists `what`; `nil` when it is not an array.
    static func modality(_ value: Any?, _ what: String) -> Bool? {
        (value as? [Any]).map { list in list.contains { ($0 as? String) == what } }
    }
}

/// Ids only, for OpenAI-wire servers that report nothing else.
enum GenericList {
    /// Model ids from `{"data":[{"id":..}]}` in API order; every other field is "said nothing".
    static func parse(_ root: Any) -> [ModelInfo] {
        let ids = ModelLists.array(root, "data").compactMap { ($0 as? [String: Any])?["id"] as? String }
        return ids.prefix(ModelLists.maxFetched).map { ModelInfo(id: $0) }
    }
}

/// Gemini's OpenAI-compatible list: ids come as `models/<id>`; nothing else is reported.
enum GeminiList {
    static func parse(_ root: Any) -> [ModelInfo] {
        GenericList.parse(root).map { info in
            var info = info
            if info.id.hasPrefix("models/") {
                info.id = String(info.id.dropFirst("models/".count))
            }
            return info
        }
    }
}

/// OpenRouter `GET /models`: prices (USD per token, as strings), input modalities and `supported_parameters`.
enum OpenRouterList {
    /// Effort levels offered for a model that lists `reasoning`. The docs name more values but not which model takes
    /// which, so only the common three.
    static let reasoningEfforts = ["low", "medium", "high"]

    /// USD per token (a string or a number) as USD per 1M tokens. Negative (a dynamic router) is unknown.
    static func perMillion(_ value: Any?) -> Double? {
        let price: Double
        if let text = value as? String, let parsed = Double(text.trimmingCharacters(in: .whitespacesAndNewlines)) {
            price = parsed
        } else if let number = ModelLists.number(value) {
            price = number
        } else {
            return nil
        }
        return price.isFinite && price >= 0 ? price * 1e6 : nil
    }

    static func parse(_ root: Any) -> [ModelInfo] {
        let models = ModelLists.array(root, "data").compactMap { entry -> ModelInfo? in
            guard let m = entry as? [String: Any], let id = m["id"] as? String else { return nil }
            let architecture = m["architecture"] as? [String: Any]
            let pricing = m["pricing"] as? [String: Any]
            let reasoning = ModelLists.modality(m["supported_parameters"], "reasoning")
            return ModelInfo(
                id: id, efforts: reasoning.map { $0 ? reasoningEfforts : [] },
                image: ModelLists.modality(architecture?["input_modalities"], "image"),
                video: ModelLists.modality(architecture?["input_modalities"], "video"),
                priceIn: perMillion(pricing?["prompt"]), priceOut: perMillion(pricing?["completion"]))
        }
        return Array(models.prefix(ModelLists.maxFetched))
    }
}

/// llama.cpp `GET /v1/models`: `architecture.input_modalities` says whether the loaded model reads images. The server
/// is free to run, so the price comes from the local rule.
enum LlamaCppList {
    static func parse(_ root: Any) -> [ModelInfo] {
        let models = ModelLists.array(root, "data").compactMap { entry -> ModelInfo? in
            guard let m = entry as? [String: Any], let id = m["id"] as? String else { return nil }
            let modalities = (m["architecture"] as? [String: Any])?["input_modalities"]
            let image = ModelLists.modality(modalities, "image")
            return ModelInfo(id: id, image: image, video: ModelLists.modality(modalities, "video"))
        }
        return Array(models.prefix(ModelLists.maxFetched))
    }
}

/// Anthropic `GET /v1/models`.
enum AnthropicList {
    /// Models from a body: active (or lifecycle-less) entries in API order, each with the effort levels its
    /// `capabilities.effort` marks supported and `capabilities.image_input` when reported. A missing or null
    /// `capabilities`, `effort` or level object means "not supported". First page only (`limit=1000`).
    static func parse(_ root: Any) -> [ModelInfo] {
        let models = ModelLists.array(root, "data").compactMap { entry -> ModelInfo? in
            guard let m = entry as? [String: Any] else { return nil }
            if let lifecycle = m["lifecycle"] as? String, lifecycle != "active" { return nil }
            guard let id = m["id"] as? String else { return nil }
            let capabilities = m["capabilities"] as? [String: Any]
            let effort = capabilities?["effort"] as? [String: Any]
            let supported = ModelLists.bool(effort?["supported"]) == true
            let levels = ProviderRules.effortLevels.filter { level in
                supported && ModelLists.bool((effort?[level] as? [String: Any])?["supported"]) == true
            }
            let image = (capabilities?["image_input"] as? [String: Any])?["supported"]
            return ModelInfo(id: id, efforts: levels, image: ModelLists.bool(image))
        }
        return Array(models.prefix(ModelLists.maxFetched))
    }
}

/// LM Studio `GET /api/v1/models`: `capabilities.vision` and `capabilities.reasoning.allowed_options`.
enum LmStudioList {
    static func parse(_ root: Any) -> [ModelInfo] {
        let models = ModelLists.array(root, "models").compactMap { entry -> ModelInfo? in
            guard let m = entry as? [String: Any] else { return nil }
            if let type = m["type"] as? String, type != "llm" { return nil }
            guard let key = m["key"] as? String else { return nil }
            let capabilities = m["capabilities"] as? [String: Any]
            let efforts = capabilities.map { caps -> [String] in
                let options = ((caps["reasoning"] as? [String: Any])?["allowed_options"] as? [Any]) ?? []
                let names = options.compactMap { $0 as? String }
                return ProviderRules.effortLevels.filter { names.contains($0) }
            }
            return ModelInfo(id: key, efforts: efforts, image: ModelLists.bool(capabilities?["vision"]))
        }
        return Array(models.prefix(ModelLists.maxFetched))
    }
}

extension LmStudioList {
    /// Reads the REST list at the server root; the `/v1` of the OpenAI base is not part of the path.
    static func fetch(_ http: ProviderHttp, _ base: URL) async throws -> [ModelInfo] {
        let url = try OllamaList.root(base, "/api/v1/models")
        let root = try await http.json(URLRequest(url: url, timeoutInterval: 10))
        return parse(root)
    }
}

/// Runs `body` and fails with a response timeout when it takes longer than `seconds`.
func withDeadline<T: Sendable>(seconds: Double, _ body: @escaping @Sendable () async throws -> T) async throws -> T {
    try await withThrowingTaskGroup(of: T.self) { group in
        group.addTask { try await body() }
        group.addTask {
            try await Task.sleep(nanoseconds: UInt64(seconds * 1_000_000_000))
            throw ProviderError.timeout("response")
        }
        defer { group.cancelAll() }
        guard let first = try await group.next() else { throw ProviderError.timeout("response") }
        return first
    }
}
