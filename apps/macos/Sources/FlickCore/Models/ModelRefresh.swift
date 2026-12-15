import Foundation

/// The pure rules of a model refresh. Failures are codes the Settings page words: `no_key`, `host_mismatch`, `network`
/// and `no_models`.
public enum ModelRefresh {
    /// A model list older than this is fetched again at startup.
    public static let staleAfter: TimeInterval = 7 * 24 * 60 * 60
    /// Most extra models kept in a provider's shortlist, and the longest model name.
    static let maxShortlist = 20
    static let maxModelLength = 100

    /// Whether a list fetched at `fetched` (RFC 3339) is missing, unreadable or older than a week.
    public static func needsRefresh(_ fetched: String?, now: Date) -> Bool {
        guard let fetched, let time = ModelStore.parse(fetched) else { return true }
        return now.timeIntervalSince(time) > staleAfter
    }

    /// The UI code for a failed fetch; the text never holds a key or a body.
    public static func code(_ error: Error) -> String {
        guard let failure = error as? ProviderError else { return "network" }
        switch failure {
        case .noKey: return "no_key"
        case .hostMismatch: return "host_mismatch"
        default: return "network"
        }
    }

    /// Whether provider `row` can be asked for models now: enabled, and holding its key when it needs one.
    public static func ready(_ row: ProviderRow) -> Bool {
        row.enabled && (!row.keyRequired || row.key != nil)
    }

    /// Records from a fetched list: ids trimmed and capped, empty and repeated ids dropped, API data merged over the
    /// catalog (`local` fills a price of 0).
    public static func records(from fetched: [ModelInfo], local: Bool) -> [ModelRecord] {
        var seen = Set<String>()
        var out: [ModelRecord] = []
        for var info in fetched {
            let id = String(info.id.trimmingCharacters(in: .whitespacesAndNewlines).prefix(maxModelLength))
            guard !id.isEmpty, seen.insert(id).inserted else { continue }
            info.id = id
            out.append(ModelRecord(id: id, caps: ModelCatalog.merge(info, local: local)))
        }
        return out
    }

    /// Writes the Cmd+T shortlist of provider `id`: the first listed id becomes `model` when none is set, and `models`
    /// holds the cheapest others (unknown prices last, at most 20). `enabled` is unchanged. False, with `config`
    /// untouched, when the list is empty or the provider unknown.
    @discardableResult
    public static func applyShortlist(_ config: inout Config, _ id: String, _ records: [ModelRecord]) -> Bool {
        guard let first = records.first, var entry = ProviderSettings.entry(config, id) else { return false }
        if entry.model.trimmingCharacters(in: .whitespaces).isEmpty {
            entry.model = first.id
        }
        let chosen = entry.model.trimmingCharacters(in: .whitespaces)
        let cheapest = records.filter { $0.id != chosen }.sorted { left, right in
            let (a, b) = (left.caps.rank ?? .infinity, right.caps.rank ?? .infinity)
            return a != b ? a < b : Array(left.id.utf8).lexicographicallyPrecedes(Array(right.id.utf8))
        }
        entry.models = cheapest.prefix(maxShortlist).map(\.id)
        config.providers.entries[id] = entry
        if !config.providers.order.contains(id) {
            config.providers.order.append(id)
        }
        return true
    }
}
