import Foundation

/// One built-in catalog entry (`crates/providers/src/catalog.json`).
public struct CatalogEntry: Decodable, Equatable, Sendable {
    /// How `pattern` is compared with a model id.
    public enum Kind: String, Decodable, Sendable {
        /// The id starts with the text and ends there or continues as a dated snapshot (`-2024-...`).
        case prefix
        /// The id contains the text.
        case contains
    }

    /// Lower-case id text.
    public let pattern: String
    /// Comparison kind.
    public let kind: Kind
    /// Effort levels, low to max.
    public let efforts: [String]?
    /// Accepts image input.
    public let image: Bool?
    /// Accepts video input.
    public let video: Bool?
    /// USD per 1M input tokens.
    public let priceIn: Double?
    /// USD per 1M output tokens.
    public let priceOut: Double?
    /// Docs URLs (space separated) the values came from.
    public let source: String?
    /// Date the docs were read.
    public let checked: String?

    private enum CodingKeys: String, CodingKey {
        case pattern = "match"
        case kind, efforts, image, video, source, checked
        case priceIn = "price_in"
        case priceOut = "price_out"
    }
}

/// Built-in model facts for what a provider's list does not report (`catalog.rs`). Merge order per field: API,
/// catalog, default; a fact that is not in the catalog stays unknown.
public enum ModelCatalog {
    /// The bytes of the bundled `catalog.json`.
    static func bundledData() -> Data? {
        Bundle.module.url(forResource: "catalog", withExtension: "json").flatMap { try? Data(contentsOf: $0) }
    }

    /// The entries of the bundled `catalog.json`; empty when it cannot be read.
    public static let entries: [CatalogEntry] = {
        guard let data = bundledData(), let list = try? JSONDecoder().decode([CatalogEntry].self, from: data) else {
            return []
        }
        return list
    }()

    /// The id in lower case, without a vendor prefix (`openai/gpt-4o`) or a `:free`-style suffix.
    static func normalize(_ id: String) -> String {
        let last = id.split(separator: "/", omittingEmptySubsequences: false).last.map(String.init) ?? id
        let head = last.split(separator: ":", omittingEmptySubsequences: false).first.map(String.init) ?? last
        return head.lowercased()
    }

    private static func matches(_ entry: CatalogEntry, _ id: String) -> Bool {
        switch entry.kind {
        case .contains:
            return id.contains(entry.pattern)
        case .prefix:
            guard id.hasPrefix(entry.pattern) else { return false }
            let rest = id.dropFirst(entry.pattern.count)
            if rest.isEmpty { return true }
            guard rest.first == "-", let digit = rest.dropFirst().first else { return false }
            return digit.isASCII && digit.isNumber
        }
    }

    /// The longest-matching entry for `id`.
    public static func lookup(_ id: String, in list: [CatalogEntry] = entries) -> CatalogEntry? {
        let name = normalize(id)
        var best: CatalogEntry?
        for entry in list where matches(entry, name) {
            // The last of equally long patterns wins, as in the Rust `max_by_key`.
            if best == nil || entry.pattern.count >= best?.pattern.count ?? 0 {
                best = entry
            }
        }
        return best
    }

    /// Combines API data, catalog and defaults for one model. `local` fills a price of 0 only when neither the API
    /// nor the catalog gives one for that side.
    public static func merge(_ api: ModelInfo, local: Bool, in list: [CatalogEntry] = entries) -> ModelCaps {
        let entry = lookup(api.id, in: list)
        func price(_ fromApi: Double?, _ fromCatalog: Double?) -> Double? {
            fromApi ?? fromCatalog ?? (local ? 0 : nil)
        }
        return ModelCaps(
            efforts: api.efforts ?? entry?.efforts ?? [], image: api.image ?? entry?.image ?? false,
            video: api.video ?? entry?.video ?? false, priceIn: price(api.priceIn, entry?.priceIn),
            priceOut: price(api.priceOut, entry?.priceOut))
    }
}
